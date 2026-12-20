using System.Net;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PpaSettlement.Data;
using PpaSettlement.Testing;

namespace PpaSettlement.Tests.Api;

/// <summary>
/// What reaches the telemetry exporter while a data request meets the paused database's wake-up error, in memory: the
/// exporter's endpoints are under <c>.invalid</c>, the error is injected where the connection opens, and the clock is
/// the test's.
/// </summary>
[Trait("Kind", "unit")]
public sealed class EfCoreRetryLogTests
{
    /// <summary>The database the injected error names, as its message writes it.</summary>
    private const string InjectedDatabase = "'settlement'";

    /// <summary>EF Core's category of the retry line, <c>ExecutionStrategyRetrying</c>.</summary>
    private const string RetryCategory = "Microsoft.EntityFrameworkCore.Infrastructure";

    /// <summary>EF Core's category of the failed query's line, <c>QueryIterationFailed</c>.</summary>
    private const string QueryCategory = "Microsoft.EntityFrameworkCore.Query";

    /// <summary>
    /// A data request retried through the wake-up error until it answers 503: none of the exported spans and log
    /// records holds the injected error's server or database name, EF Core's lines that carried them are not exported,
    /// and the API's own two warnings, which name the cause's type and the SQL error's number, still are.
    /// </summary>
    [Fact]
    public async Task EfCoreRetryLogIsNotExported()
    {
        var cancel = TestContext.Current.CancellationToken;
        var telemetry = new ExportedTelemetry();
        var clock = new ManualClock(new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero));
        var fault = new DatabaseFault { OnInjected = () => clock.Advance(TimeSpan.FromSeconds(6)) };
        fault.Arm(WakeUpError.Create);
        await using var api = new ApiHost();
        await using var host = WithFault(api, fault, clock, telemetry);
        using var client = telemetry.CreateClient(host);

        using var response = await client.GetAsync("/t/tenant-a/customers", cancel);

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Equal(3, fault.Injected);
        var loadFailed = "The tenants' load failed (RetryLimitExceededException, SQL error 40613)";
        Assert.True(await api.Log.WaitForAsync(e => e.Message == loadFailed, cancel), "the load's failure was not logged");
        // The host still logs EF Core's two lines, to every other provider: only the exporter misses them.
        Assert.Contains(api.Log.Entries, e => e.Category == RetryCategory && e.Level == Microsoft.Extensions.Logging.LogLevel.Information);
        Assert.Contains(api.Log.Entries, e => e.Category == QueryCategory && e.Level == Microsoft.Extensions.Logging.LogLevel.Error);

        var records = telemetry.LogRecords;
        var listing = string.Join("; ", records.Select(r => $"{r.Category} {r.Level} {r.EventId.Id}"));
        var leaks = telemetry.AllText
            .Where(t => t.Contains(WakeUpError.Server, StringComparison.Ordinal) || t.Contains(InjectedDatabase, StringComparison.Ordinal))
            .ToList();
        Assert.True(leaks.Count == 0, $"{leaks.Count} exported records name the injected server or database; exported logs, by category, level and event id: {listing}");
        Assert.DoesNotContain(records, r => r.Category is RetryCategory or QueryCategory);

        Assert.Contains(records, r => r.Category == "PpaSettlement.Api.Infrastructure.Tenancy.TenantDirectory"
            && r.Level == Microsoft.Extensions.Logging.LogLevel.Warning
            && r.Text.Contains("(RetryLimitExceededException, SQL error 40613)", StringComparison.Ordinal));
        Assert.Contains(records, r => r.Category == "PpaSettlement.Api.Infrastructure.Pipeline.ProblemExceptionHandler"
            && r.Level == Microsoft.Extensions.Logging.LogLevel.Warning
            && r.Text.Contains("(SqlException, SQL error 40613)", StringComparison.Ordinal));
    }

    private static WebApplicationFactory<Program> WithFault(
        ApiHost api, DatabaseFault fault, TimeProvider clock, ExportedTelemetry telemetry) =>
        api.WithWebHostBuilder(builder =>
        {
            telemetry.Enable(builder);
            builder.ConfigureTestServices(services =>
            {
                services.AddSingleton(clock);
                services.ConfigureDbContext<SettlementDbContext>(options => options.AddInterceptors(fault));
            });
        });
}
