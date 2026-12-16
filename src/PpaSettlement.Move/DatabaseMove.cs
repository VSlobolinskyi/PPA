using System.Data.Common;
using System.Globalization;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Storage;
using PpaSettlement.Data;
using PpaSettlement.Data.Resilience;

namespace PpaSettlement.Move;

/// <summary>Options the integration tests set; the console job sets none.</summary>
internal sealed record MoveOptions
{
    /// <summary>No option set: what the console job runs.</summary>
    public static MoveOptions None { get; } = new();

    /// <summary>
    /// Tables the copy leaves out, by name: the test's take-out, which shows the comparison finds a table the copy did
    /// not write.
    /// </summary>
    public IReadOnlySet<string> Skip { get; init; } = new HashSet<string>(StringComparer.Ordinal);

    /// <summary>
    /// Run on the target inside the copy's transaction, after the copy and before the comparison: a test changes one
    /// value there, to show the comparison finds it.
    /// </summary>
    public Func<SqlConnection, SqlTransaction, CancellationToken, Task>? BeforeCompare { get; init; }

    /// <summary>Interceptors added to the target's context: a test injects a fault at or after the commit.</summary>
    public IReadOnlyList<IInterceptor> TargetInterceptors { get; init; } = [];
}

/// <summary>
/// Whether the copy's commit was started, and whether it is known to have finished. A failure after the commit started
/// leaves the target holding the copy, or possibly holding it when the commit's answer was lost.
/// </summary>
internal sealed class MoveProgress
{
    public bool CommitStarted { get; set; }

    public bool Committed { get; set; }
}

/// <summary>
/// One table's row count and the SHA-256 of its rows (none for an empty table): each row as JSON, every stored column
/// with its nulls, hashed with SHA-256; the row hashes in hexadecimal joined in the order of the table's key, and that
/// text hashed again.
/// </summary>
internal sealed record TableState(long Rows, string? Sha256)
{
    public override string ToString() =>
        $"{Rows.ToString(CultureInfo.InvariantCulture)} rows, sha256 {Sha256 ?? "none"}";
}

/// <summary>One table's state on both sides.</summary>
internal sealed record TableComparison(string Table, TableState Source, TableState Target)
{
    public bool Equal => Source == Target;

    public override string ToString() =>
        $"compare: {Table}: source {Source}; target {Target}: {(Equal ? "equal" : "DIFFERENT")}";
}

/// <summary>What a run found, and what it wrote.</summary>
internal abstract record MoveResult
{
    /// <summary>The copy is committed and every table is equal on both sides, compared again after the commit.</summary>
    public sealed record Equal(IReadOnlyList<TableComparison> Tables) : MoveResult;

    /// <summary>A table differs; <see cref="Committed"/> says whether the copy was kept.</summary>
    public sealed record Different(IReadOnlyList<TableComparison> Tables, bool Committed) : MoveResult;

    /// <summary>A precondition failed before anything was written.</summary>
    public sealed record Refused(string Reason) : MoveResult;

    /// <summary>
    /// A retry found the target holding rows after an earlier attempt had started its commit: that commit reached the
    /// database although its answer was lost. The comparison after the commit decides whether the rows are the copy.
    /// </summary>
    public sealed record AlreadyCommitted : MoveResult;
}

/// <summary>
/// The database move's copy: from a source database to an empty target migrated to the same last migration, every
/// table of the model in one transaction on the target, then each table's row count and SHA-256 compared on both
/// sides. The comparison runs before the commit, so a difference rolls the copy back and leaves the target empty; it
/// runs again after the commit, on the committed rows. A retry after the commit started, which finds rows on the target,
/// is that commit's lost answer: the rows are compared, never refused as a target that was not empty.
/// </summary>
internal static class DatabaseMove
{
    public static async Task<MoveResult> RunAsync(
        SettlementDbContext source,
        SettlementDbContext target,
        MoveOptions options,
        MoveProgress progress,
        CancellationToken cancel)
    {
        var plan = CopyPlan.For(target);
        var expected = target.Database.GetMigrations().LastOrDefault()
            ?? throw new InvalidOperationException("The copy job holds no migration.");

        // Each database may be paused: a first statement wakes it, retried under the seed's policy, before the copy's
        // own budget starts.
        await source.Database.ExecuteSqlRawAsync("SELECT 1;", cancel);
        await target.Database.ExecuteSqlRawAsync("SELECT 1;", cancel);

        var result = await RetriableUnit.RunAsync(
            target, ct => CopyOnceAsync(source, target, plan, expected, options, progress, ct), cancel);
        if (result is not (MoveResult.Equal or MoveResult.AlreadyCommitted))
        {
            return result;
        }
        progress.Committed = true;

        // The committed rows, read again outside the transaction.
        var after = await target.Database.CreateExecutionStrategy().ExecuteAsync(
            ct => CompareAsync(source, target, plan, targetTransaction: null, ct), cancel);
        return after.All(t => t.Equal) ? new MoveResult.Equal(after) : new MoveResult.Different(after, Committed: true);
    }

    private static async Task<MoveResult> CopyOnceAsync(
        SettlementDbContext source,
        SettlementDbContext target,
        CopyPlan plan,
        string expected,
        MoveOptions options,
        MoveProgress progress,
        CancellationToken cancel)
    {
        await source.Database.OpenConnectionAsync(cancel);
        try
        {
            await using var transaction = await target.Database.BeginTransactionAsync(cancel);
            var sqlTransaction = (SqlTransaction)transaction.GetDbTransaction();
            var sourceConnection = (SqlConnection)source.Database.GetDbConnection();
            var targetConnection = (SqlConnection)target.Database.GetDbConnection();

            var sourceMigration = await LastMigrationAsync(sourceConnection, null, cancel);
            var targetMigration = await LastMigrationAsync(targetConnection, sqlTransaction, cancel);
            if (sourceMigration != expected || targetMigration != expected)
            {
                return new MoveResult.Refused(
                    $"both databases must be at the copy job's last migration, {expected}; the source is at " +
                    $"{sourceMigration ?? "none"}, the target at {targetMigration ?? "none"}");
            }

            var holding = new List<string>();
            foreach (var table in plan.Tables)
            {
                if (await HasRowAsync(targetConnection, sqlTransaction, table, cancel))
                {
                    holding.Add(table.Name);
                }
            }
            if (holding.Count > 0)
            {
                // Only this run's own commit can have filled a target that was empty when the run started: the
                // deploy and the move share one concurrency group, and nothing else writes to a new database.
                return progress.CommitStarted
                    ? new MoveResult.AlreadyCommitted()
                    : new MoveResult.Refused($"the target is not empty: {string.Join(", ", holding)} hold rows");
            }
            // An empty target on a retry: an earlier attempt's commit, if one started, did not land.
            progress.CommitStarted = false;

            foreach (var table in plan.Tables.Where(t => !options.Skip.Contains(t.Name)))
            {
                await CopyTableAsync(sourceConnection, targetConnection, sqlTransaction, table, cancel);
            }
            foreach (var table in plan.Tables.Where(t => t.Deferred.Count > 0 && !options.Skip.Contains(t.Name)))
            {
                await SetDeferredAsync(sourceConnection, targetConnection, sqlTransaction, table, cancel);
            }
            if (options.BeforeCompare is { } change)
            {
                await change(targetConnection, sqlTransaction, cancel);
            }

            var tables = await CompareAsync(source, target, plan, sqlTransaction, cancel);
            if (!tables.All(t => t.Equal))
            {
                await transaction.RollbackAsync(cancel);
                return new MoveResult.Different(tables, Committed: false);
            }
            progress.CommitStarted = true;
            await transaction.CommitAsync(cancel);
            progress.Committed = true;
            return new MoveResult.Equal(tables);
        }
        finally
        {
            await source.Database.CloseConnectionAsync();
        }
    }

    /// <summary>
    /// The first pass for one table: every row, the deferred keys written empty and their constraint's column with its
    /// fixed value. The bulk copy checks constraints, so the target's keys stay trusted.
    /// </summary>
    private static async Task CopyTableAsync(
        SqlConnection source, SqlConnection target, SqlTransaction transaction, CopyTable table, CancellationToken cancel)
    {
        var select = string.Join(", ", table.Columns.Select(c =>
            table.Deferred.Contains(c) ? $"NULL AS {Sql.Bracket(c)}"
            : table.Substitutes.TryGetValue(c, out var value) ? $"{value.ToString(CultureInfo.InvariantCulture)} AS {Sql.Bracket(c)}"
            : Sql.Bracket(c)));
        await BulkCopyAsync(source, target, transaction, $"SELECT {select} FROM {table.Quoted};", table.Quoted, table.Columns, cancel);
    }

    /// <summary>
    /// The second pass for one table: its key and the columns the first pass left empty or fixed, copied into a
    /// temporary table, then set on the copied rows in one statement, so the check constraint sees them together.
    /// </summary>
    private static async Task SetDeferredAsync(
        SqlConnection source, SqlConnection target, SqlTransaction transaction, CopyTable table, CancellationToken cancel)
    {
        const string Staging = "#deferred";
        var set = table.Deferred.Concat(table.Substitutes.Keys).Distinct(StringComparer.Ordinal).ToList();
        var columns = table.Key.Concat(set).ToList();
        var list = string.Join(", ", columns.Select(Sql.Bracket));

        await ExecuteAsync(target, transaction, $"SELECT TOP (0) {list} INTO {Staging} FROM {table.Quoted};", cancel);
        await BulkCopyAsync(source, target, transaction, $"SELECT {list} FROM {table.Quoted};", Staging, columns, cancel);
        var assignments = string.Join(", ", set.Select(c => $"t.{Sql.Bracket(c)} = d.{Sql.Bracket(c)}"));
        var join = string.Join(" AND ", table.Key.Select(c => $"t.{Sql.Bracket(c)} = d.{Sql.Bracket(c)}"));
        await ExecuteAsync(
            target, transaction, $"UPDATE t SET {assignments} FROM {table.Quoted} AS t JOIN {Staging} AS d ON {join};", cancel);
        await ExecuteAsync(target, transaction, $"DROP TABLE {Staging};", cancel);
    }

    private static async Task BulkCopyAsync(
        SqlConnection source,
        SqlConnection target,
        SqlTransaction transaction,
        string select,
        string destination,
        IEnumerable<string> columns,
        CancellationToken cancel)
    {
        await using var command = source.CreateCommand();
        command.CommandText = select;
        await using var reader = await command.ExecuteReaderAsync(cancel);
        using var bulk = new SqlBulkCopy(target, SqlBulkCopyOptions.CheckConstraints | SqlBulkCopyOptions.KeepNulls, transaction)
        {
            DestinationTableName = destination,
            // The retry budget's cancellation bounds the copy, not a timeout of its own.
            BulkCopyTimeout = 0,
        };
        foreach (var column in columns)
        {
            bulk.ColumnMappings.Add(column, column);
        }
        await bulk.WriteToServerAsync(reader, cancel);
    }

    /// <summary>
    /// Each table's row count and SHA-256 on both sides (<see cref="TableState"/>). Every stored column of a row is in
    /// its JSON, so a column the target has and the model lacks shows too. Inside the copy's transaction, the target
    /// is read through it.
    /// </summary>
    private static async Task<IReadOnlyList<TableComparison>> CompareAsync(
        SettlementDbContext source,
        SettlementDbContext target,
        CopyPlan plan,
        SqlTransaction? targetTransaction,
        CancellationToken cancel)
    {
        var opened = new List<SettlementDbContext>();
        foreach (var context in new[] { source, target })
        {
            if (context.Database.GetDbConnection().State != System.Data.ConnectionState.Open)
            {
                await context.Database.OpenConnectionAsync(cancel);
                opened.Add(context);
            }
        }
        try
        {
            var tables = new List<TableComparison>();
            foreach (var table in plan.Tables)
            {
                tables.Add(new TableComparison(
                    table.Name,
                    await StateAsync((SqlConnection)source.Database.GetDbConnection(), null, table, cancel),
                    await StateAsync((SqlConnection)target.Database.GetDbConnection(), targetTransaction, table, cancel)));
            }
            return tables;
        }
        finally
        {
            foreach (var context in opened)
            {
                await context.Database.CloseConnectionAsync();
            }
        }
    }

    /// <summary>
    /// The table's row count and SHA-256. Each row is <c>FOR JSON PATH</c> with its nulls, the same text for the same
    /// row on any database of the same schema; its SHA-256 in hexadecimal; the hexadecimal hashes joined in the order of
    /// the table's key, and hashed again.
    /// </summary>
    private static async Task<TableState> StateAsync(
        SqlConnection connection, SqlTransaction? transaction, CopyTable table, CancellationToken cancel)
    {
        var keys = table.Key.Select((c, i) => (Column: c, Alias: $"[k{i.ToString(CultureInfo.InvariantCulture)}]")).ToList();
        var keySelect = string.Join(", ", keys.Select(k => $"t.{Sql.Bracket(k.Column)} AS {k.Alias}"));
        var keyOrder = string.Join(", ", keys.Select(k => $"r.{k.Alias}"));
        await using var command = Command(
            connection,
            transaction,
            "SELECT COUNT_BIG(*), CONVERT(char(64), HASHBYTES('SHA2_256', " +
            $"STRING_AGG(CONVERT(nvarchar(max), r.[h], 2), N'') WITHIN GROUP (ORDER BY {keyOrder})), 2) " +
            $"FROM (SELECT {keySelect}, HASHBYTES('SHA2_256', " +
            "(SELECT t.* FOR JSON PATH, WITHOUT_ARRAY_WRAPPER, INCLUDE_NULL_VALUES)) AS [h] " +
            $"FROM {table.Quoted} AS t) AS r;");
        await using var reader = await command.ExecuteReaderAsync(cancel);
        await reader.ReadAsync(cancel);
        return new TableState(reader.GetInt64(0), reader.IsDBNull(1) ? null : reader.GetString(1).ToLowerInvariant());
    }

    private static async Task<bool> HasRowAsync(
        SqlConnection connection, SqlTransaction transaction, CopyTable table, CancellationToken cancel)
    {
        await using var command = Command(connection, transaction, $"SELECT TOP (1) 1 FROM {table.Quoted};");
        return await command.ExecuteScalarAsync(cancel) is not null;
    }

    /// <summary>The last migration the database records, or none when it has no history table or an empty one.</summary>
    private static async Task<string?> LastMigrationAsync(
        SqlConnection connection, SqlTransaction? transaction, CancellationToken cancel)
    {
        await using var command = Command(
            connection,
            transaction,
            "IF OBJECT_ID(N'[dbo].[__EFMigrationsHistory]', N'U') IS NULL SELECT CAST(NULL AS nvarchar(150)) " +
            "ELSE SELECT MAX([MigrationId]) FROM [dbo].[__EFMigrationsHistory];");
        return await command.ExecuteScalarAsync(cancel) as string;
    }

    private static async Task ExecuteAsync(
        SqlConnection connection, SqlTransaction transaction, string text, CancellationToken cancel)
    {
        await using var command = Command(connection, transaction, text);
        await command.ExecuteNonQueryAsync(cancel);
    }

    private static DbCommand Command(SqlConnection connection, SqlTransaction? transaction, string text)
    {
        var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = text;
        return command;
    }
}
