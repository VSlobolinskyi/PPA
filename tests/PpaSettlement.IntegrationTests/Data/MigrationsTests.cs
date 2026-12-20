using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using PpaSettlement.Data.Entities;
using PpaSettlement.Data.Resilience;
using PpaSettlement.Data.Seeding;
using PpaSettlement.IntegrationTests.Commands;
using PpaSettlement.IntegrationTests.Fixtures;

namespace PpaSettlement.IntegrationTests.Data;

[Trait("Kind", "integration")]
[Collection(SqlServerCollection.Name)]
public sealed class MigrationsTests(SqlServerFixture sql)
{
    /// <summary>
    /// Every migration applies to an empty database, after which none is pending and every record of the model has
    /// its table; applying them again changes nothing.
    /// </summary>
    [Fact]
    public async Task MigrationsApplyToEmptyDatabase()
    {
        var cancel = TestContext.Current.CancellationToken;
        await using var database = new TestDatabase(sql, "migrations");
        await using var context = database.NewContext();

        Assert.False(await context.Database.CanConnectAsync(cancel), $"{database.Name} exists before the migrations");
        var migrations = context.Database.GetMigrations().ToList();
        Assert.NotEmpty(migrations);

        await context.Database.MigrateAsync(cancel);

        Assert.Equal(migrations, await context.Database.GetAppliedMigrationsAsync(cancel));
        Assert.Empty(await context.Database.GetPendingMigrationsAsync(cancel));

        var tables = context.Model.GetEntityTypes().Select(e => e.GetTableName()!).ToList();
        Assert.NotEmpty(tables);
        var missing = new List<string>();
        foreach (var table in tables)
        {
            if (!await TableExistsAsync(context, table, cancel))
            {
                missing.Add(table);
            }
        }
        Assert.True(missing.Count == 0, "No table for: " + string.Join(", ", missing));

        await context.Database.MigrateAsync(cancel);
        Assert.Equal(migrations, await context.Database.GetAppliedMigrationsAsync(cancel));
    }

    /// <summary>
    /// The migrations that key every reference by its tenant apply to a database the seed's whole chain fills, as
    /// production's is: the database migrated to <c>EnableSnapshotIsolation</c>, the last migration before them, the
    /// chain written by the branch's seed, then migrated to the end. Both migrations are applied, none is pending, and
    /// every table's rows are as they were.
    /// </summary>
    [Fact]
    public async Task TenantKeysMigrateTheSeededChain()
    {
        var cancel = TestContext.Current.CancellationToken;
        await using var database = new TestDatabase(sql, "keys_seeded");
        await SeededBeforeTheKeysAsync(database, cancel);
        await using var context = database.NewContext();
        var appliedBefore = (await context.Database.GetAppliedMigrationsAsync(cancel)).ToList();
        var before = await database.TableStatesAsync(cancel);

        await context.Database.MigrateAsync(cancel);

        var applied = (await context.Database.GetAppliedMigrationsAsync(cancel)).ToList();
        TestContext.Current.TestOutputHelper?.WriteLine(
            $"Applied before: {string.Join(", ", appliedBefore)}; after: {string.Join(", ", applied)}.");
        Assert.Equal(BeforeTheKeys(context), appliedBefore.Last());
        Assert.Equal(context.Database.GetMigrations(), applied);
        Assert.Contains(applied, m => m.EndsWith("_TenantScopedReferences", StringComparison.Ordinal));
        Assert.Contains(applied, m => m.EndsWith("_OneCorrectionPerInvoice", StringComparison.Ordinal));
        Assert.Empty(await context.Database.GetPendingMigrationsAsync(cancel));
        Assert.Equal(before, await database.TableStatesAsync(cancel));
    }

    /// <summary>
    /// A row that breaks a new key fails the migration whole. On the seeded chain at <c>EnableSnapshotIsolation</c>, a
    /// site of tenant A on tenant B's contract, written by SQL; migrating to the end fails with SQL Server's error 547
    /// naming the new foreign key from a site to its contract, and the database is as it was: the applied migrations
    /// end at <c>EnableSnapshotIsolation</c>, every table's rows are unchanged, and so are the names of the user tables'
    /// foreign keys, key constraints and indexes, which a half-applied migration would change while its history and
    /// rows stayed.
    /// </summary>
    [Fact]
    public async Task TenantKeysMigrationRefusesACrossTenantRow()
    {
        var cancel = TestContext.Current.CancellationToken;
        await using var database = new TestDatabase(sql, "keys_refused");
        await SeededBeforeTheKeysAsync(database, cancel);
        var a = Seeded.Tenant("tenant-a");
        var b = Seeded.Tenant("tenant-b");
        Guid contractB;
        await using (var read = database.NewContext(b.Id))
        {
            contractB = await read.Contracts.Select(c => c.Id).SingleAsync(cancel);
        }
        await using var context = database.NewContext();
        await context.Database.ExecuteSqlAsync(
            $"INSERT INTO [Sites] ([Id], [TenantId], [ContractId], [Code], [Name]) VALUES ({Guid.NewGuid()}, {a.Id}, {contractB}, N'S90', N'Site S90 (synthetic)')",
            cancel);
        var appliedBefore = (await context.Database.GetAppliedMigrationsAsync(cancel)).ToList();
        var before = await database.TableStatesAsync(cancel);
        var schemaBefore = await SchemaNamesAsync(context, cancel);

        var failed = await Assert.ThrowsAnyAsync<Exception>(() => context.Database.MigrateAsync(cancel));

        var constraint = context.Model.FindEntityType(typeof(Site))!.GetForeignKeys()
            .Single(fk => fk.PrincipalEntityType.ClrType == typeof(Contract)).GetConstraintName();
        var error = SqlErrorIn(failed);
        Assert.True(error is not null, failed.ToString());
        var applied = (await context.Database.GetAppliedMigrationsAsync(cancel)).ToList();
        var schema = await SchemaNamesAsync(context, cancel);
        TestContext.Current.TestOutputHelper?.WriteLine(
            $"The migration failed with {error.Number} on {constraint}. Applied before: {string.Join(", ", appliedBefore)}; "
            + $"after: {string.Join(", ", applied)}. Schema names before: {schemaBefore.Count}, after: {schema.Count}; "
            + $"only before: {string.Join(", ", schemaBefore.Except(schema))}; only after: {string.Join(", ", schema.Except(schemaBefore))}.");
        Assert.Equal(547, error.Number);
        Assert.Contains($"constraint \"{constraint}\"", error.Message, StringComparison.Ordinal);
        Assert.Equal(BeforeTheKeys(context), applied.Last());
        Assert.Equal(appliedBefore, applied);
        Assert.Equal(before, await database.TableStatesAsync(cancel));
        Assert.Equal(schemaBefore, schema);
    }

    /// <summary>The last migration before the tenant keys, the one production stood at with the seeded chain.</summary>
    private static string BeforeTheKeys(DbContext context) =>
        context.Database.GetMigrations().Single(m => m.EndsWith("_EnableSnapshotIsolation", StringComparison.Ordinal));

    /// <summary>
    /// <paramref name="database"/> created and migrated to the last migration before the tenant keys, then the seed's
    /// whole chain written on it, as the seed job writes it (<see cref="TestDatabase.ChainSeededAsync"/>).
    /// </summary>
    private static async Task SeededBeforeTheKeysAsync(TestDatabase database, CancellationToken cancel)
    {
        await using (var context = database.NewContext())
        {
            await context.GetService<IMigrator>().MigrateAsync(BeforeTheKeys(context), cancel);
        }
        await using var host = new CommandHost(database, RetryPolicy.Seed);
        Assert.Equal(SeedResult.Written, await SeedChain.RunAsync(host.Scopes, onStep: null, cancel));
    }

    /// <summary>
    /// The names of the user tables' foreign keys, primary and unique key constraints and indexes, each with its kind
    /// and table, ordered.
    /// </summary>
    private static async Task<List<string>> SchemaNamesAsync(DbContext context, CancellationToken cancel) =>
        (await context.Database.SqlQueryRaw<string>(
                """
                SELECT N'foreign key ' + OBJECT_NAME(f.parent_object_id) + N'.' + f.name AS [Value]
                FROM sys.foreign_keys AS f WHERE f.is_ms_shipped = 0
                UNION ALL
                SELECT N'key ' + OBJECT_NAME(k.parent_object_id) + N'.' + k.name
                FROM sys.key_constraints AS k WHERE k.is_ms_shipped = 0
                UNION ALL
                SELECT N'index ' + t.name + N'.' + i.name
                FROM sys.indexes AS i JOIN sys.tables AS t ON t.object_id = i.object_id
                WHERE t.is_ms_shipped = 0 AND i.name IS NOT NULL
                """)
            .ToListAsync(cancel))
        .Order(StringComparer.Ordinal)
        .ToList();

    /// <summary>The first <see cref="SqlException"/> in <paramref name="exception"/> or the exceptions inside it.</summary>
    private static SqlException? SqlErrorIn(Exception? exception) => exception switch
    {
        null => null,
        SqlException sql => sql,
        _ => SqlErrorIn(exception.InnerException),
    };

    private static async Task<bool> TableExistsAsync(DbContext context, string table, CancellationToken cancel)
    {
        var connection = context.Database.GetDbConnection();
        if (connection.State != System.Data.ConnectionState.Open)
        {
            await connection.OpenAsync(cancel);
        }
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT OBJECT_ID(@name, N'U')";
        command.Parameters.Add(new SqlParameter("@name", "dbo." + table));
        return await command.ExecuteScalarAsync(cancel) is not (null or DBNull);
    }
}
