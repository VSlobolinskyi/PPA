using System.Security.Cryptography;
using DotNet.Testcontainers.Configurations;
using DotNet.Testcontainers.Images;
using Microsoft.Extensions.Logging.Abstractions;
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

    /// <summary>
    /// Ryuk, the container Testcontainers starts to remove the others if the test process dies: Testcontainers
    /// 4.17.0's own default, pinned here by digest so neither an environment variable nor a properties file replaces it.
    /// </summary>
    public const string ResourceReaperImage =
        "testcontainers/ryuk:0.14.0"
        + "@sha256:7c1a8a9a47c780ed0f983770a662f80deb115d95cce3e2daa3d12115b8cd28f0";

    private readonly MsSqlContainer _container;

    public SqlServerFixture()
    {
        TestcontainersSettings.ResourceReaperEnabled = true;
        TestcontainersSettings.ResourceReaperImage = new DockerImage(ResourceReaperImage);
        _container = new MsSqlBuilder(Image)
            .WithPassword(NewPassword())
            .WithLogger(NullLogger.Instance)
            .Build();
    }

    /// <summary>The container's connection string. It holds the password: never print or log it.</summary>
    public string ConnectionString => _container.GetConnectionString();

    public async ValueTask InitializeAsync() => await _container.StartAsync();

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
