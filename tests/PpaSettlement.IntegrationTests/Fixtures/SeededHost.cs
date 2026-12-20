using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using PpaSettlement.Api.Infrastructure.Telemetry;

namespace PpaSettlement.IntegrationTests.Fixtures;

/// <summary>The API in memory on a seeded database of the shared container.</summary>
public sealed class SeededHost(string connectionString) : WebApplicationFactory<Program>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder) => builder
        .UseSetting($"ConnectionStrings:{Program.ConnectionStringName}", connectionString)
        .UseSetting(TelemetryRegistration.ConnectionStringKey, "");
}
