using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using PpaSettlement.Data;
using PpaSettlement.Data.Entities;
using PpaSettlement.Data.Resilience;
using PpaSettlement.Data.Seeding;
using PpaSettlement.IntegrationTests.Commands;

namespace PpaSettlement.IntegrationTests.Fixtures;

/// <summary>
/// A database of its own for one test, on the shared container of <see cref="SqlServerFixture"/>: a new name each
/// time, so tests never see each other's rows. It is created by the first migration and dropped on dispose.
/// </summary>
public sealed class TestDatabase : IAsyncDisposable
{
    private readonly string _connectionString;

    public TestDatabase(SqlServerFixture sql, string purpose)
    {
        Name = $"{purpose}_{Guid.NewGuid():N}";
        _connectionString = new SqlConnectionStringBuilder(sql.ConnectionString) { InitialCatalog = Name }.ConnectionString;
    }

    /// <summary>The database's name on the container.</summary>
    public string Name { get; }

    /// <summary>
    /// The connection string, for a host under test to read from its configuration. It holds the password: never print
    /// or log it.
    /// </summary>
    public string ConnectionString => _connectionString;

    /// <summary>
    /// A new context on this database, scoped to <paramref name="tenant"/>: with none, a query on a tenant-owned record
    /// reads no row (rule T1). Its connection string holds the password: never print it.
    /// </summary>
    public SettlementDbContext NewContext(Guid? tenant = null) =>
        new(new DbContextOptionsBuilder<SettlementDbContext>()
            .UseSqlServer(_connectionString, sql => sql.MigrationsAssembly(SettlementDbContext.MigrationsAssembly))
            .Options)
        {
            CurrentTenantId = tenant,
        };

    /// <summary>
    /// A new context on this database configured as the seed job configures its own: SQL Server under the seed's retry
    /// policy, so its transaction runs inside the retrying execution strategy. Its connection string holds the
    /// password: never print it.
    /// </summary>
    public SettlementDbContext NewSeedContext() =>
        new(new DbContextOptionsBuilder<SettlementDbContext>()
            .UseSettlementSqlServer(_connectionString, RetryPolicy.Seed, TimeProvider.System).Options);

    /// <summary>
    /// A new database with every migration applied. When the migration fails, the database is dropped before the
    /// failure goes on, so a failed setup leaves nothing on the shared container.
    /// </summary>
    public static async Task<TestDatabase> MigratedAsync(SqlServerFixture sql, string purpose, CancellationToken cancel)
    {
        var database = new TestDatabase(sql, purpose);
        await DroppedOnFailureAsync(database, async () =>
        {
            await using var context = database.NewContext();
            await context.Database.MigrateAsync(cancel);
        });
        return database;
    }

    /// <summary>
    /// A new database with every migration applied and the whole seed written, as the seed job writes it: the
    /// reference data and each tenant's chain (<see cref="SeedChain"/>), its commands on the seed's retrying context.
    /// The shared database (<see cref="SqlServerFixture.Seeded"/>) is this one. Dropped, as in
    /// <see cref="MigratedAsync"/>, when the seeding fails.
    /// </summary>
    public static async Task<TestDatabase> ChainSeededAsync(SqlServerFixture sql, string purpose, CancellationToken cancel)
    {
        var database = await MigratedAsync(sql, purpose, cancel);
        await DroppedOnFailureAsync(database, async () =>
        {
            await using var host = new CommandHost(database, RetryPolicy.Seed);
            if (await SeedChain.RunAsync(host.Scopes, onStep: null, cancel) != SeedResult.Written)
            {
                throw new InvalidOperationException($"The seed job wrote nothing to the new database {database.Name}");
            }
        });
        return database;
    }

    /// <summary>
    /// A new database with every migration applied and the seed job's reference data alone written, with no chain:
    /// a test's own database, on which its scenario sends its own commands. Dropped, as in <see cref="MigratedAsync"/>,
    /// when the seeding fails.
    /// </summary>
    public static async Task<TestDatabase> SeededAsync(SqlServerFixture sql, string purpose, CancellationToken cancel)
    {
        var database = await MigratedAsync(sql, purpose, cancel);
        await DroppedOnFailureAsync(database, async () =>
        {
            await using var context = database.NewContext();
            if (await ReferenceDataSeed.RunAsync(context, cancel) != SeedResult.Written)
            {
                throw new InvalidOperationException($"The seed job wrote nothing to the new database {database.Name}");
            }
        });
        return database;
    }

    /// <summary>
    /// Runs <paramref name="setup"/>; when it throws, drops the database and lets the setup's exception go on. A drop
    /// that fails too is not reported over it: the setup's failure is the cause.
    /// </summary>
    private static async Task DroppedOnFailureAsync(TestDatabase database, Func<Task> setup)
    {
        try
        {
            await setup();
        }
        catch
        {
            try
            {
                await database.DisposeAsync();
            }
            catch (Exception)
            {
                // Dropped on purpose: see the summary.
            }
            throw;
        }
    }

    /// <summary>
    /// Each table of the model with its row count and the checksum of its rows, read with plain SQL, so no tenant
    /// filter applies: two equal results mean no row was inserted, updated or deleted between them.
    /// </summary>
    public Task<Dictionary<string, TableState>> TableStatesAsync(CancellationToken cancel) => StatesAsync(null, cancel);

    /// <summary>
    /// <see cref="TableStatesAsync"/> over <paramref name="tenant"/>'s rows only: each tenant-owned table's rows whose
    /// <c>TenantId</c> it is, and the tenant's own <c>Tenants</c> row. Two equal results mean no row of the tenant was
    /// inserted, updated or deleted between them.
    /// </summary>
    public Task<Dictionary<string, TableState>> TenantTableStatesAsync(Guid tenant, CancellationToken cancel) =>
        StatesAsync(tenant, cancel);

    private async Task<Dictionary<string, TableState>> StatesAsync(Guid? tenant, CancellationToken cancel)
    {
        await using var context = NewContext();
        var connection = context.Database.GetDbConnection();
        await connection.OpenAsync(cancel);
        var states = new Dictionary<string, TableState>(StringComparer.Ordinal);
        var defaultSchema = context.Model.GetDefaultSchema() ?? "dbo";
        var tables = context.Model.GetEntityTypes()
            .Where(e => e.GetTableName() is not null)
            .Select(e => (Schema: e.GetSchema() ?? defaultSchema, Name: e.GetTableName()!, Entity: e))
            .DistinctBy(t => (t.Schema, t.Name));
        foreach (var (schema, name, entity) in tables)
        {
            await using var command = connection.CreateCommand();
            // The names come from the model, not from input, bracketed as QUOTENAME would.
            command.CommandText = $"SELECT COUNT_BIG(*), CHECKSUM_AGG(BINARY_CHECKSUM(*)) FROM {Bracket(schema)}.{Bracket(name)}";
            if (tenant is { } id)
            {
                // A tenant-owned table by its TenantId, the Tenants table by its key, the tenant's id.
                var owner = entity.FindProperty(nameof(Customer.TenantId)) ?? entity.FindPrimaryKey()!.Properties.Single();
                command.CommandText += $" WHERE {Bracket(owner.GetColumnName())} = @tenant";
                var parameter = command.CreateParameter();
                parameter.ParameterName = "@tenant";
                parameter.Value = id;
                command.Parameters.Add(parameter);
            }
            await using var reader = await command.ExecuteReaderAsync(cancel);
            await reader.ReadAsync(cancel);
            states[name] = new TableState(reader.GetInt64(0), reader.IsDBNull(1) ? null : reader.GetInt32(1));
        }
        return states;
    }

    /// <summary>
    /// The <c>Id</c> of every row whose <c>TenantId</c> is <paramref name="tenant"/>, for each record of the model that
    /// carries one, read with plain SQL, so no tenant filter applies: what a tenant owns, as the tables hold it.
    /// </summary>
    public async Task<Dictionary<Type, List<Guid>>> TenantRowIdsAsync(Guid tenant, CancellationToken cancel)
    {
        await using var context = NewContext();
        var connection = context.Database.GetDbConnection();
        await connection.OpenAsync(cancel);
        var ids = new Dictionary<Type, List<Guid>>();
        var defaultSchema = context.Model.GetDefaultSchema() ?? "dbo";
        foreach (var entity in context.Model.GetEntityTypes())
        {
            if (entity.GetTableName() is not { } table
                || entity.FindProperty(nameof(Customer.TenantId)) is not { } tenantId
                || tenantId.ClrType != typeof(Guid)
                || entity.FindProperty(nameof(Customer.Id)) is not { } id)
            {
                continue;
            }
            await using var command = connection.CreateCommand();
            // The names come from the model, not from input, bracketed as QUOTENAME would; the tenant is a parameter.
            command.CommandText =
                $"SELECT {Bracket(id.GetColumnName())} FROM {Bracket(entity.GetSchema() ?? defaultSchema)}.{Bracket(table)} " +
                $"WHERE {Bracket(tenantId.GetColumnName())} = @tenant";
            var parameter = command.CreateParameter();
            parameter.ParameterName = "@tenant";
            parameter.Value = tenant;
            command.Parameters.Add(parameter);
            var rows = new List<Guid>();
            await using (var reader = await command.ExecuteReaderAsync(cancel))
            {
                while (await reader.ReadAsync(cancel))
                {
                    rows.Add(reader.GetGuid(0));
                }
            }
            ids[entity.ClrType] = rows;
        }
        return ids;
    }

    private static string Bracket(string name) => "[" + name.Replace("]", "]]") + "]";

    public async ValueTask DisposeAsync()
    {
        await using var context = NewContext();
        await context.Database.EnsureDeletedAsync();
    }
}

/// <summary>One table's row count and the checksum of its rows (none for an empty table).</summary>
public sealed record TableState(long Rows, int? Checksum)
{
    public override string ToString() => $"{Rows} rows, checksum {Checksum?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "none"}";
}
