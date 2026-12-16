using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using PpaSettlement.Data;
using PpaSettlement.Data.Resilience;

namespace PpaSettlement.Move;

/// <summary>
/// The database move's copy job: copies every table of the model from the source database to an empty target migrated
/// to the same last migration, in one transaction on the target, and compares each table's row count and SHA-256 on
/// both sides. Both databases are named by the environment; neither connection string is ever printed.
/// </summary>
public static class Program
{
    /// <summary>The environment variable naming the database copied from: the one the app uses.</summary>
    public const string SourceVariable = "ConnectionStrings__Source";

    /// <summary>The environment variable naming the database copied to: new, migrated and empty.</summary>
    public const string TargetVariable = "ConnectionStrings__Target";

    /// <summary>Every table equal on both sides, the copy committed.</summary>
    public const int Equal = 0;

    /// <summary>A table differs before the commit; each one is named, and nothing is committed.</summary>
    public const int Different = 1;

    /// <summary>Refused before anything was written: a variable unset, one database named twice, the migrations not
    /// the job's own on both sides, or a target that holds a row.</summary>
    public const int Refused = 2;

    /// <summary>Anything else failed before the commit (a database that does not answer, a lost connection): nothing
    /// committed.</summary>
    public const int Failed = 3;

    /// <summary>
    /// The copy is committed, or its commit's outcome is unknown, and its check after the commit failed or found a
    /// difference: do not switch to it; retire it.
    /// </summary>
    public const int CommittedUnverified = 4;

    private const string Usage =
        $"usage: set {SourceVariable} and {TargetVariable}, then run with no argument. Exit codes: 0 every table equal and " +
        "the copy committed; 1 a table differs, named, nothing committed; 2 refused, nothing written; 3 failed, nothing " +
        "committed; 4 the copy is committed (or its commit's outcome is unknown) and its check after the commit failed or " +
        "found a difference: do not switch to it; retire it.";

    public static async Task<int> Main(string[] args)
    {
        if (args.Length > 0)
        {
            await Console.Error.WriteLineAsync(Usage);
            return Refused;
        }

        using var cancel = new CancellationTokenSource();
        Console.CancelKeyPress += (_, e) =>
        {
            e.Cancel = true;
            cancel.Cancel();
        };
        return await RunAsync(Environment.GetEnvironmentVariable, Console.Out, Console.Error, MoveOptions.None, cancel.Token);
    }

    /// <summary>
    /// The job, with its environment, its output and its options passed in, so a test runs it as the console does.
    /// </summary>
    internal static async Task<int> RunAsync(
        Func<string, string?> environment,
        TextWriter output,
        TextWriter error,
        MoveOptions options,
        CancellationToken cancel)
    {
        var source = Parse(environment, SourceVariable, "the database to copy from", out var sourceProblem);
        var target = Parse(environment, TargetVariable, "the empty database to copy to", out var targetProblem);
        var problem = sourceProblem ?? targetProblem;
        if (problem is not null)
        {
            await error.WriteLineAsync($"move: refused: {problem}; nothing written");
            await error.WriteLineAsync(Usage);
            return Refused;
        }
        if (SameDatabase(source!, target!))
        {
            await error.WriteLineAsync($"move: refused: {SourceVariable} and {TargetVariable} name the same database; nothing written");
            return Refused;
        }

        await output.WriteLineAsync($"move: from database {source!.InitialCatalog} to database {target!.InitialCatalog}");
        var progress = new MoveProgress();
        try
        {
            // Retried while either database wakes, for about two minutes each (RetryPolicy.Seed).
            await using var sourceContext = NewContext(source.ConnectionString, []);
            await using var targetContext = NewContext(target.ConnectionString, options.TargetInterceptors);
            var result = await DatabaseMove.RunAsync(sourceContext, targetContext, options, progress, cancel);
            switch (result)
            {
                case MoveResult.Refused refused:
                    await error.WriteLineAsync($"move: refused: {refused.Reason}; nothing written");
                    return Refused;
                case MoveResult.Different different:
                    await WriteTablesAsync(output, different.Tables);
                    var names = string.Join(", ", different.Tables.Where(t => !t.Equal).Select(t => t.Table));
                    if (different.Committed)
                    {
                        await error.WriteLineAsync(
                            $"move: the copy is committed, and its check after the commit found {names} different: " +
                            "do not switch to it; retire it");
                        return CommittedUnverified;
                    }
                    await error.WriteLineAsync($"move: {names} differ; nothing committed, the target is left empty");
                    return Different;
                case MoveResult.Equal equal:
                    await WriteTablesAsync(output, equal.Tables);
                    await output.WriteLineAsync(
                        $"move: every table equal ({equal.Tables.Count} tables, the copy committed and compared again)");
                    return Equal;
                default:
                    throw new MoveException($"Unknown result {result.GetType().Name}");
            }
        }
        catch (Exception e)
        {
            // The line names the cause by its type: a connection string, which may hold a password, is never printed,
            // and no message but the job's own is, since another's can quote a value (a key, or a bulk copy's
            // conversion error).
            if (progress.Committed || progress.CommitStarted)
            {
                await error.WriteLineAsync(
                    $"move: failed after the commit: {Describe(e)}; the copy is " +
                    $"{(progress.Committed ? "committed" : "perhaps committed (the commit's answer was lost)")} and not " +
                    "checked: do not switch to it; retire it");
                return CommittedUnverified;
            }
            await error.WriteLineAsync($"move: failed: {Describe(e)}; nothing committed");
            return Failed;
        }
    }

    /// <summary>
    /// The exception and its cause, each by its type alone: a SqlException with its number and class, the job's own
    /// <see cref="MoveException"/> with its message, which quotes no value.
    /// </summary>
    private static string Describe(Exception e)
    {
        static string One(Exception x) => x switch
        {
            MoveException own => $"{own.Message}",
            SqlException sql => $"SqlException number {sql.Number.ToString(System.Globalization.CultureInfo.InvariantCulture)}, " +
                $"class {sql.Class.ToString(System.Globalization.CultureInfo.InvariantCulture)}",
            _ => x.GetType().Name,
        };
        return e.InnerException is { } cause ? $"{One(e)} ({One(cause)})" : One(e);
    }

    private static async Task WriteTablesAsync(TextWriter output, IReadOnlyList<TableComparison> tables)
    {
        foreach (var table in tables)
        {
            await output.WriteLineAsync(table.ToString());
        }
    }

    /// <summary>
    /// The connection string in <paramref name="variable"/>, or the reason it cannot be used. The reason names the
    /// variable, never its value: a parse error's own message can quote part of the string.
    /// </summary>
    private static SqlConnectionStringBuilder? Parse(
        Func<string, string?> environment, string variable, string purpose, out string? problem)
    {
        var value = environment(variable);
        if (string.IsNullOrWhiteSpace(value))
        {
            problem = $"{variable} is not set; it names {purpose}";
            return null;
        }
        try
        {
            var builder = new SqlConnectionStringBuilder(value);
            problem = string.IsNullOrWhiteSpace(builder.InitialCatalog) ? $"{variable} names no database" : null;
            return builder;
        }
        catch (Exception e) when (e is ArgumentException or FormatException or KeyNotFoundException)
        {
            problem = $"{variable} is not a connection string SqlClient reads";
            return null;
        }
    }

    private static bool SameDatabase(SqlConnectionStringBuilder source, SqlConnectionStringBuilder target) =>
        string.Equals(Server(source.DataSource), Server(target.DataSource), StringComparison.OrdinalIgnoreCase)
        && string.Equals(source.InitialCatalog, target.InitialCatalog, StringComparison.OrdinalIgnoreCase);

    /// <summary>The server's name without the protocol prefix or the default port.</summary>
    private static string Server(string dataSource)
    {
        var server = dataSource.Trim();
        if (server.StartsWith("tcp:", StringComparison.OrdinalIgnoreCase))
        {
            server = server[4..];
        }
        return server.EndsWith(",1433", StringComparison.Ordinal) ? server[..^5] : server;
    }

    private static SettlementDbContext NewContext(
        string connection, IReadOnlyList<Microsoft.EntityFrameworkCore.Diagnostics.IInterceptor> interceptors) =>
        new(new DbContextOptionsBuilder<SettlementDbContext>()
            .UseSettlementSqlServer(connection, RetryPolicy.Seed, TimeProvider.System)
            .AddInterceptors(interceptors).Options);
}
