using Microsoft.EntityFrameworkCore;
using PpaSettlement.IntegrationTests.Fixtures;

namespace PpaSettlement.IntegrationTests.Data;

[Trait("Kind", "integration")]
[Collection(SqlServerCollection.Name)]
public sealed class SnapshotSettingsTests(SqlServerFixture sql)
{
    /// <summary>
    /// A test database, made and migrated as every integration test's is, has READ_COMMITTED_SNAPSHOT on and allows
    /// SNAPSHOT isolation, which the invoice routes' one-statement reads and the commands' SNAPSHOT reads rest on. Where
    /// each value comes from:
    /// <list type="bullet">
    /// <item>The container image's <c>model</c> database has both off, so a plain <c>CREATE DATABASE</c> gets 0 and 0.</item>
    /// <item>READ_COMMITTED_SNAPSHOT is set by EF Core's database creation, which <c>MigrateAsync</c> runs on a database
    /// that does not exist yet: after <c>CREATE DATABASE</c> it sends <c>IF SERVERPROPERTY('EngineEdition') &lt;&gt; 5
    /// BEGIN ALTER DATABASE ... SET READ_COMMITTED_SNAPSHOT ON; END;</c>. It skips Azure SQL Database (engine edition
    /// 5), where the setting is that service's default, on unless its owner turns it off; the deploy reads and prints
    /// production's after its migrations.</item>
    /// <item>snapshot_isolation_state is set by the migration <c>EnableSnapshotIsolation</c>
    /// (<c>ALTER DATABASE CURRENT SET ALLOW_SNAPSHOT_ISOLATION ON</c>), here and on Azure.</item>
    /// </list>
    /// The query is the one the deploy runs.
    /// </summary>
    [Fact]
    public async Task TestDatabaseReadsCommittedSnapshot()
    {
        var cancel = TestContext.Current.CancellationToken;
        await using var database = await TestDatabase.MigratedAsync(sql, "snapshot", cancel);
        await using var context = database.NewContext();
        var connection = context.Database.GetDbConnection();
        await connection.OpenAsync(cancel);
        await using var command = connection.CreateCommand();
        command.CommandText =
            "SELECT is_read_committed_snapshot_on, snapshot_isolation_state FROM sys.databases WHERE name = DB_NAME()";
        await using var reader = await command.ExecuteReaderAsync(cancel);

        Assert.True(await reader.ReadAsync(cancel), $"sys.databases has no row for {database.Name}");
        Assert.True(reader.GetBoolean(0), $"{database.Name} has READ_COMMITTED_SNAPSHOT off");
        Assert.Equal(1, reader.GetByte(1));
    }
}
