using System.Security.Cryptography;
using Microsoft.Extensions.Logging.Abstractions;
using PpaSettlement.Data;
using Testcontainers.MsSql;

namespace PpaSettlement.IntegrationTests;

/// <summary>
/// One SQL Server container that the integration tests share, started when the first test of
/// <see cref="SqlServerCollection"/> runs and removed after its last. Its password is generated per run, held in
/// memory only, and never printed: Testcontainers' logger is the null logger.
/// </summary>
public sealed class SqlServerFixture : IAsyncLifetime
{
    /// <summary>SQL Server 2022 CU28 GDR1, pinned by tag and digest: the one place the image is named.</summary>
    public const string Image =
        "mcr.microsoft.com/mssql/server:2022-CU28-GDR1-ubuntu-22.04"
        + "@sha256:aa8b3d8c1fcfbc2613c30c9f47df4cdb83cca7d1af3793809be23d9268dc8aff";

    private readonly MsSqlContainer _container = new MsSqlBuilder(Image)
        .WithPassword(NewPassword())
        .WithLogger(NullLogger.Instance)
        .Build();

    /// <summary>The container's connection string. It holds the password: never print or log it.</summary>
    public string ConnectionString => _container.GetConnectionString();

    /// <summary>
    /// The database the tests share, migrated and written by the seed job when the container starts (SPEC.md section
    /// 2: the seed job runs at the start of each integration test fixture). A test that writes, or needs an empty
    /// database, makes its own <see cref="TestDatabase"/> instead.
    /// </summary>
    public TestDatabase Seeded { get; private set; } = null!;

    public async ValueTask InitializeAsync()
    {
        await _container.StartAsync();
        Seeded = await TestDatabase.MigratedAsync(this, "seeded", CancellationToken.None);
        await using var context = Seeded.NewContext();
        if (await ReferenceDataSeed.RunAsync(context, CancellationToken.None) != SeedResult.Written)
        {
            throw new InvalidOperationException($"The seed job wrote nothing to the new database {Seeded.Name}");
        }
    }

    public ValueTask DisposeAsync() => _container.DisposeAsync();

    /// <summary>Upper, lower, digit and symbol, so SQL Server's password policy takes it; 128 random bits.</summary>
    private static string NewPassword() => $"Pp1!{RandomNumberGenerator.GetHexString(32, lowercase: true)}";
}

/// <summary>The integration tests that share one <see cref="SqlServerFixture"/>; they run one at a time.</summary>
[CollectionDefinition(Name)]
public sealed class SqlServerCollection : ICollectionFixture<SqlServerFixture>
{
    public const string Name = "SQL Server";
}
