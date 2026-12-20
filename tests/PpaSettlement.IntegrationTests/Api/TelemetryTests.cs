using System.Diagnostics;
using System.Net;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using PpaSettlement.IntegrationTests.Fixtures;
using PpaSettlement.Testing;

namespace PpaSettlement.IntegrationTests.Api;

[Trait("Kind", "integration")]
[Collection(SqlServerCollection.Name)]
public sealed class TelemetryTests(SqlServerFixture sql)
{
    /// <summary>
    /// A data route's SQL is traced, and no SQL parameter value reaches a span or a log record the exporter would
    /// send: the customers query takes the route tenant's id as a parameter, and that id appears nowhere.
    /// </summary>
    [Fact]
    public async Task TelemetryRecordsNoSqlParameterValue()
    {
        var cancel = TestContext.Current.CancellationToken;
        Guid tenantId;
        await using (var context = sql.Seeded.NewContext())
        {
            tenantId = await context.Tenants.Where(t => t.Key == "tenant-a").Select(t => t.Id).SingleAsync(cancel);
        }
        var telemetry = new ExportedTelemetry();
        await using var factory = new WebApplicationFactory<Program>();
        await using var host = factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting($"ConnectionStrings:{Program.ConnectionStringName}", sql.Seeded.ConnectionString);
            telemetry.Enable(builder);
        });
        // The recorder's client puts the request in a trace of its own, so the spans checked are this request's.
        using var client = telemetry.CreateClient(host);

        using (var response = await client.GetAsync("/t/tenant-a/customers", cancel))
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }

        await telemetry.WaitForSpanAsync(s => s.Kind == ActivityKind.Server && s.Tag("url.path") == "/t/tenant-a/customers", cancel);
        Assert.Contains(telemetry.Spans, s => s.Kind == ActivityKind.Client && s.Tags.Any(t => t.Key.StartsWith("db.", StringComparison.Ordinal)));
        var leaks = telemetry.AllText
            .Where(text => text.Contains(tenantId.ToString(), StringComparison.OrdinalIgnoreCase)
                || text.Contains(tenantId.ToString("N"), StringComparison.OrdinalIgnoreCase))
            .ToList();
        Assert.True(leaks.Count == 0, "a SQL parameter value would be exported: " + string.Join(" | ", leaks));
    }
}
