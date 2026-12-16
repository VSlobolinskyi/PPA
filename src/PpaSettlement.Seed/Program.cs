using Microsoft.EntityFrameworkCore;
using PpaSettlement.Data;
using PpaSettlement.Data.Resilience;

namespace PpaSettlement.Seed;

/// <summary>
/// The seed job's console entry point: writes the reference data once, through <see cref="ReferenceDataSeed"/>, to
/// the migrated database the environment names. Exit codes: 0 written or a tenant already there, 1 a failure, 2 no
/// connection string.
/// </summary>
public static class Program
{
    /// <summary>
    /// The environment variable holding the connection string: configuration's <c>ConnectionStrings:Settlement</c>,
    /// the name the API reads.
    /// </summary>
    public const string ConnectionVariable = "ConnectionStrings__Settlement";

    public static async Task<int> Main()
    {
        var connection = Environment.GetEnvironmentVariable(ConnectionVariable);
        if (string.IsNullOrWhiteSpace(connection))
        {
            await Console.Error.WriteLineAsync($"seed: {ConnectionVariable} is not set; it names the database to seed");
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
            // Retried while the database wakes, for about two minutes (RetryPolicy.Seed).
            await using var context = new SettlementDbContext(new DbContextOptionsBuilder<SettlementDbContext>()
                .UseSettlementSqlServer(connection, RetryPolicy.Seed, TimeProvider.System).Options);
            var result = await ReferenceDataSeed.RunAsync(context, cancel.Token);
            Console.WriteLine(result == SeedResult.Written
                ? "seed: reference data written"
                : "seed: the database already holds a tenant; nothing written");
            return 0;
        }
        catch (Exception e)
        {
            // The message names the cause; the connection string, which holds the password, is never printed.
            await Console.Error.WriteLineAsync($"seed: nothing written: {e.GetType().Name}: {e.Message}");
            return 1;
        }
    }
}
