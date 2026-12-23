using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PpaSettlement.Data;
using PpaSettlement.Data.Commands;
using PpaSettlement.Data.Resilience;
using PpaSettlement.Data.Seeding;

namespace PpaSettlement.Seed;

/// <summary>
/// The seed job's console entry point: runs <see cref="SeedChain"/> on the migrated database the environment names,
/// which writes the reference data once and then each tenant's chain through the four commands, and prints one line
/// per step. With <c>--month-file &lt;path&gt;</c> it seeds nothing: it reads a seeded database and writes the demo
/// month's file (<see cref="DemoMonth"/>). Exit codes: 0 written or a tenant already there, 1 a failure, 2 no
/// connection string or arguments it does not take.
/// </summary>
public static class Program
{
    /// <summary>
    /// The environment variable holding the connection string: configuration's <c>ConnectionStrings:Settlement</c>,
    /// the name the API reads.
    /// </summary>
    public const string ConnectionVariable = "ConnectionStrings__Settlement";

    private const string MonthFileOption = "--month-file";

    public static async Task<int> Main(string[] args)
    {
        string? monthFile = null;
        if (args.Length > 0)
        {
            // Any other argument is refused, so a mistyped option never seeds the database it was meant to read.
            if (args is not [MonthFileOption, var path] || string.IsNullOrWhiteSpace(path))
            {
                await Console.Error.WriteLineAsync("seed: usage: no argument to seed the database, or "
                    + $"{MonthFileOption} <path> to write the demo month's file from a seeded one");
                return 2;
            }
            monthFile = path;
        }

        var connection = Environment.GetEnvironmentVariable(ConnectionVariable);
        if (string.IsNullOrWhiteSpace(connection))
        {
            await Console.Error.WriteLineAsync($"seed: {ConnectionVariable} is not set; it names the database to {(monthFile is null ? "seed" : "read")}");
            return 2;
        }

        using var cancel = new CancellationTokenSource();
        Console.CancelKeyPress += (_, e) =>
        {
            e.Cancel = true;
            cancel.Cancel();
        };

        try
        {
            if (monthFile is not null)
            {
                await WriteMonthFileAsync(connection, monthFile, cancel.Token);
                return 0;
            }

            // Each command in a scope of its own, on a context retried while the database wakes, for about two
            // minutes (RetryPolicy.Seed), so a deadlock's victim is run again by the command's own frame.
            var services = new ServiceCollection();
            services.AddDbContext<SettlementDbContext>(options =>
                options.UseSettlementSqlServer(connection, RetryPolicy.Seed, TimeProvider.System));
            services.AddSettlementCommands();
            // Validated on build, so a registration that cannot be resolved fails here, before the reference data
            // commits, never at the chain's first command with a tenant written and no chain.
            await using var provider = services.BuildServiceProvider(
                new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });

            await SeedChain.RunAsync(provider.GetRequiredService<IServiceScopeFactory>(), Print, cancel.Token);
            return 0;
        }
        catch (SeedStepFailedException e)
        {
            await Console.Error.WriteLineAsync(
                $"seed: {e.TenantKey} {e.Step} failed: {e.Error}; the steps before it are written");
            return 1;
        }
        catch (DemoMonthUnavailableException e)
        {
            // Its message names a tenant and what is wrong with its month, and holds no secret.
            await Console.Error.WriteLineAsync($"seed: {e.Message}; no file written");
            return 1;
        }
        catch (Exception e) when (e is SeedLockTimeoutException or SeedLockNotGrantedException)
        {
            // The seed's own lock errors: their message names the lock and its answer, and holds no secret.
            await Console.Error.WriteLineAsync($"seed: failed: {e.GetType().Name}: {e.Message}");
            return 1;
        }
        catch (Exception e)
        {
            // Any other exception: its type, and a SQL error's number, only, never its message. On Azure SQL a message can name
            // the server, the database or the client's address, and the deployment's log is public.
            await Console.Error.WriteLineAsync(SqlErrorIn(e) is { } sql
                ? $"seed: failed: {e.GetType().Name} (SQL error {sql.Number})"
                : $"seed: failed: {e.GetType().Name}");
            return 1;
        }
    }

    /// <summary>Reads the whole month first, then writes the file, so a failed read leaves an earlier file as it was.</summary>
    private static async Task WriteMonthFileAsync(string connection, string path, CancellationToken cancellationToken)
    {
        var options = new DbContextOptionsBuilder<SettlementDbContext>();
        options.UseSettlementSqlServer(connection, RetryPolicy.Seed, TimeProvider.System);
        await using var context = new SettlementDbContext(options.Options);
        var month = await DemoMonth.ReadAsync(context, cancellationToken);

        var file = new FileInfo(path);
        file.Directory?.Create();
        await File.WriteAllTextAsync(file.FullName, month, cancellationToken);
        file.Refresh();
        Console.WriteLine($"seed: demo month: {file.Length} bytes written to {path}");
    }

    /// <summary>The first <see cref="SqlException"/> in <paramref name="exception"/>'s chain of inner exceptions, if any.</summary>
    private static SqlException? SqlErrorIn(Exception exception)
    {
        for (Exception? e = exception; e is not null; e = e.InnerException)
        {
            if (e is SqlException sql)
            {
                return sql;
            }
        }
        return null;
    }

    private static void Print(SeedStep step) => Console.WriteLine(step.TenantKey is { } tenant
        ? $"seed: {tenant} {step.Step}: {step.Result}"
        : $"seed: {step.Step}: {step.Result}");
}
