using System.Diagnostics;
using System.Net;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Azure.Monitor.OpenTelemetry.AspNetCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using OpenTelemetry.Logs;
using OpenTelemetry.Metrics;
using OpenTelemetry.Trace;
using PpaSettlement.Api.Telemetry;
using PpaSettlement.Testing;

namespace PpaSettlement.Tests.Api;

/// <summary>
/// The API exports its telemetry to Application Insights only when the platform gives it a connection string, and
/// what it would send holds no query string value. In memory: the exporter's endpoints are under <c>.invalid</c>.
/// </summary>
[Trait("Kind", "unit")]
public sealed class TelemetryTests
{
    /// <summary>
    /// With <c>APPLICATIONINSIGHTS_CONNECTION_STRING</c> set, the host registers the Azure Monitor exporter's services
    /// and the trace, metric and log providers it feeds.
    /// </summary>
    [Fact]
    public async Task ExporterRegisteredWithConnectionString()
    {
        IReadOnlyList<ServiceDescriptor> registered = [];
        await using var host = new ApiHost().WithWebHostBuilder(builder =>
        {
            new ExportedTelemetry().Enable(builder);
            builder.ConfigureTestServices(services => registered = services.ToList());
        });

        Assert.NotNull(host.Services.GetService<TracerProvider>());
        Assert.NotNull(host.Services.GetService<MeterProvider>());
        Assert.NotNull(host.Services.GetService<LoggerProvider>());
        Assert.Contains(registered, IsAzureMonitor);
        // The background collectors are off: nothing here reads them, and they spend the free plan's CPU.
        var options = host.Services.GetRequiredService<IOptionsMonitor<AzureMonitorOptions>>().CurrentValue;
        Assert.False(options.EnableLiveMetrics);
        Assert.False(options.EnablePerformanceCounters);
    }

    /// <summary>With no connection string, nothing of OpenTelemetry or the exporter is registered: nothing is sent.</summary>
    [Fact]
    public async Task NoExporterWithoutConnectionString()
    {
        IReadOnlyList<ServiceDescriptor> registered = [];
        await using var host = new ApiHost().WithWebHostBuilder(builder =>
            builder.ConfigureTestServices(services => registered = services.ToList()));

        Assert.Null(host.Services.GetService<TracerProvider>());
        Assert.Null(host.Services.GetService<MeterProvider>());
        Assert.Null(host.Services.GetService<LoggerProvider>());
        Assert.DoesNotContain(registered, IsAzureMonitor);
    }

    /// <summary>
    /// A request's query string value reaches neither a span nor a log record the exporter would send: the request's
    /// span carries the query with its value redacted, and ASP.NET Core's request logs, which name the full query
    /// string, are not exported. The health check's requests make no span at all.
    /// </summary>
    [Fact]
    public async Task TelemetryRecordsNoQueryValue()
    {
        var cancel = TestContext.Current.CancellationToken;
        const string value = "query-value-7f3a9c";
        var telemetry = new ExportedTelemetry();
        await using var host = new ApiHost().WithWebHostBuilder(telemetry.Enable);
        using var client = host.CreateClient();

        // Each request through the recorder, in a trace of its own: another test's host may serve the same routes
        // meanwhile, and its spans reach this recorder too.
        foreach (var path in new[] { "/health", "/health/", "/HEALTH" })
        {
            using var health = await telemetry.GetAsync(client, path, cancel);
            Assert.Equal(HttpStatusCode.OK, health.StatusCode);
        }
        using (var probe = await telemetry.GetAsync(client, $"/test-only/probe?name={value}", cancel))
        {
            Assert.Equal(HttpStatusCode.OK, probe.StatusCode);
        }
        // Only /health itself is left out: a path below it is traced as any other.
        using (var below = await telemetry.GetAsync(client, "/health/other", cancel))
        {
            Assert.Equal(HttpStatusCode.NotFound, below.StatusCode);
        }

        var span = await telemetry.WaitForSpanAsync(
            s => s.Kind == ActivityKind.Server && s.Tag("url.path") == "/test-only/probe", cancel);
        Assert.Equal("name=Redacted", span.Tag("url.query")?.TrimStart('?'));
        await telemetry.WaitForSpanAsync(s => s.Kind == ActivityKind.Server && s.Tag("url.path") == "/health/other", cancel);
        Assert.DoesNotContain(telemetry.Spans, s => s.Tag("url.path") is "/health" or "/health/" or "/HEALTH");
        var leaks = telemetry.AllText.Where(text => text.Contains(value, StringComparison.Ordinal)).ToList();
        Assert.True(leaks.Count == 0, "the query value would be exported: " + string.Join(" | ", leaks));
    }

    /// <summary>Whether a registration names a type of the Azure Monitor distribution or its exporter.</summary>
    private static bool IsAzureMonitor(ServiceDescriptor descriptor)
    {
        // A keyed registration throws on the unkeyed properties, and the other way round.
        var types = descriptor.IsKeyedService
            ? new List<Type?> { descriptor.ServiceType, descriptor.KeyedImplementationType, descriptor.KeyedImplementationInstance?.GetType() }
            : new List<Type?> { descriptor.ServiceType, descriptor.ImplementationType, descriptor.ImplementationInstance?.GetType() };
        types.AddRange(descriptor.ServiceType.GenericTypeArguments);
        return types.Any(type => type?.Assembly.GetName().Name?.StartsWith("Azure.Monitor.OpenTelemetry", StringComparison.Ordinal) == true);
    }
}
