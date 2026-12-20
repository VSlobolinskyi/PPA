using Microsoft.Data.SqlClient;

namespace PpaSettlement.IntegrationTests.Fixtures;

[Trait("Kind", "integration")]
[Collection(SqlServerCollection.Name)]
public sealed class SqlServerFixtureTests(SqlServerFixture sql)
{
    /// <summary>The shared container answers a query, and it is the pinned SQL Server 2022 (major version 16).</summary>
    [Fact]
    public async Task SqlServerFixtureAnswers()
    {
        var cancel = TestContext.Current.CancellationToken;
        await using var connection = new SqlConnection(sql.ConnectionString);
        await connection.OpenAsync(cancel);
        await using var command = new SqlCommand(
            "SELECT 1, CAST(SERVERPROPERTY('ProductMajorVersion') AS nvarchar(8))", connection);
        await using var reader = await command.ExecuteReaderAsync(cancel);

        Assert.True(await reader.ReadAsync(cancel));
        Assert.Equal(1, reader.GetInt32(0));
        Assert.Equal("16", reader.GetString(1));
    }
}
