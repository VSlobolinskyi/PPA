using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace PpaSettlement.IntegrationTests;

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
