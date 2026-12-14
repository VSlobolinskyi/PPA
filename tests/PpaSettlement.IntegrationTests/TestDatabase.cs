using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using PpaSettlement.Data;

namespace PpaSettlement.IntegrationTests;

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
        new(new DbContextOptionsBuilder<SettlementDbContext>().UseSqlServer(_connectionString).Options)
        {
            CurrentTenantId = tenant,
        };

    /// <summary>A new database with every migration applied.</summary>
    public static async Task<TestDatabase> MigratedAsync(SqlServerFixture sql, string purpose, CancellationToken cancel)
    {
        var database = new TestDatabase(sql, purpose);
        await using var context = database.NewContext();
        await context.Database.MigrateAsync(cancel);
        return database;
    }

    public async ValueTask DisposeAsync()
    {
        await using var context = NewContext();
        await context.Database.EnsureDeletedAsync();
    }
}
