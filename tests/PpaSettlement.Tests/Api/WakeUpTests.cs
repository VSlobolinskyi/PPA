using System.Data.Common;
using System.Diagnostics;
using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using PpaSettlement.Api.Pipeline;
using PpaSettlement.Data;
using PpaSettlement.Data.Resilience;
using PpaSettlement.Testing;

namespace PpaSettlement.Tests.Api;

/// <summary>
/// Rule R4's paused database on the in-memory host, whose database cannot be reached: the wake-up error is injected
/// where the connection opens, and the clock is the test's.
/// </summary>
[Trait("Kind", "unit")]
public sealed class WakeUpTests
{
    /// <summary>
    /// Every try meets the wake-up error, the first at the tenants' lookup, and each try takes six seconds on the
    /// test's clock: under the API's own policy (20 seconds in all; retries after 1, 2, then 4 seconds) the request
    /// tries at 0, 6 and 12 seconds, finds no room for a fourth, and answers 503, never the missing-tenant 404 the
    /// lookup answered before, nor 500: <c>Retry-After: 30</c>, the noindex header, and a problem-details body naming
    /// both causes and no exception, error number or server.
    /// </summary>
    [Fact]
    public async Task PausedDatabaseAnswers503()
    {
        var cancel = TestContext.Current.CancellationToken;
        var clock = new ManualClock(new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero));
        var fault = new DatabaseFault { OnInjected = () => clock.Advance(TimeSpan.FromSeconds(6)) };
        fault.Arm(WakeUpError.Create);
        await using var api = new ApiHost();
        await using var host = WithFault(api, fault, clock);
        using var client = host.CreateClient();

        using var response = await client.GetAsync("/t/tenant-a/customers", cancel);

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Equal(3, fault.Injected);
        Assert.Equal(TimeSpan.FromSeconds(30), response.Headers.RetryAfter?.Delta);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        Assert.True(response.Headers.TryGetValues(NoIndex.HeaderName, out var noindex));
        Assert.Equal([NoIndex.HeaderValue], noindex);
        var text = await response.Content.ReadAsStringAsync(cancel);
        using var body = JsonDocument.Parse(text);
        Assert.Equal(503, body.RootElement.GetProperty("status").GetInt32());
        Assert.Equal(DatabaseUnavailable.Title, body.RootElement.GetProperty("title").GetString());
        var detail = body.RootElement.GetProperty("detail").GetString();
        Assert.Equal(DatabaseUnavailable.Detail, detail);
        Assert.Contains("about a minute", detail, StringComparison.Ordinal);
        Assert.Contains("next calendar month", detail, StringComparison.Ordinal);
        foreach (var leak in new[] { "40613", WakeUpError.Server, "SqlException", "Exception", "not currently available" })
        {
            Assert.DoesNotContain(leak, text, StringComparison.OrdinalIgnoreCase);
        }

        // /health answers from the host alone, database or not.
        using var health = await client.GetAsync("/health", cancel);
        Assert.Equal(HttpStatusCode.OK, health.StatusCode);
        Assert.Null(health.Headers.RetryAfter);
        Assert.Equal(3, fault.Injected);
    }

    /// <summary>
    /// A try that hangs (a connect that does not answer) is cut when the budget's time is up, not when SqlClient's own
    /// timeout ends it: with a two-second budget the request answers 503 within a few seconds.
    /// </summary>
    [Fact]
    public async Task HangingAttemptIsCutAtTheBudget()
    {
        var cancel = TestContext.Current.CancellationToken;
        var policy = new RetryPolicy(
            Budget: TimeSpan.FromSeconds(2),
            Delays: [TimeSpan.FromMilliseconds(100)],
            MaxRetryCount: 10,
            MinimumAttempt: TimeSpan.FromMilliseconds(500));
        var hang = new HangingOpen();
        await using var api = new ApiHost();
        await using var host = api.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.AddSingleton(policy);
            services.ConfigureDbContext<SettlementDbContext>(options => options.AddInterceptors(hang));
        }));
        using var client = host.CreateClient();

        var started = Stopwatch.StartNew();
        using var response = await client.GetAsync("/t/tenant-a/customers", cancel);
        var took = started.Elapsed;

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.True(hang.Started >= 1, "no try reached the connection");
        Assert.True(took >= TimeSpan.FromSeconds(1.5) && took < TimeSpan.FromSeconds(8), $"the request took {took}");
    }

    /// <summary>
    /// A failure that is not the budget's cancellation keeps its own type even when it comes just after the deadline:
    /// a connect that, once its try is cancelled, fails with an error of its own answers 500, not the 503 of a database
    /// that did not answer in time.
    /// </summary>
    [Fact]
    public async Task ErrorAfterTheDeadlineKeepsItsType()
    {
        var cancel = TestContext.Current.CancellationToken;
        var policy = new RetryPolicy(
            Budget: TimeSpan.FromSeconds(1),
            Delays: [TimeSpan.FromMilliseconds(100)],
            MaxRetryCount: 10,
            MinimumAttempt: TimeSpan.FromMilliseconds(500));
        var failing = new FailsWhenCancelled();
        await using var api = new ApiHost();
        await using var host = api.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.AddSingleton(policy);
            services.ConfigureDbContext<SettlementDbContext>(options => options.AddInterceptors(failing));
        }));
        using var client = host.CreateClient();

        using var response = await client.GetAsync("/t/tenant-a/customers", cancel);

        Assert.Equal(1, failing.Failed);
        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.Null(response.Headers.RetryAfter);
    }

    private static WebApplicationFactory<Program> WithFault(ApiHost api, DatabaseFault fault, TimeProvider clock) =>
        api.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.AddSingleton(clock);
            services.ConfigureDbContext<SettlementDbContext>(options => options.AddInterceptors(fault));
        }));

    /// <summary>A connect that waits until its try is cancelled, then fails with an error that is not a cancellation.</summary>
    private sealed class FailsWhenCancelled : DbConnectionInterceptor
    {
        private int _failed;

        public int Failed => Volatile.Read(ref _failed);

        public override async ValueTask<InterceptionResult> ConnectionOpeningAsync(
            DbConnection connection, ConnectionEventData eventData, InterceptionResult result,
            CancellationToken cancellationToken = default)
        {
            try
            {
                await Task.Delay(Timeout.Infinite, cancellationToken);
            }
            catch (OperationCanceledException)
            {
                Interlocked.Increment(ref _failed);
                throw new InvalidOperationException("A failure of its own, just after the deadline.");
            }
            return result;
        }
    }

    /// <summary>A connect that never answers: it waits until its try is cancelled.</summary>
    private sealed class HangingOpen : DbConnectionInterceptor
    {
        private int _started;

        public int Started => Volatile.Read(ref _started);

        public override async ValueTask<InterceptionResult> ConnectionOpeningAsync(
            DbConnection connection, ConnectionEventData eventData, InterceptionResult result,
            CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref _started);
            await Task.Delay(Timeout.Infinite, cancellationToken);
            return result;
        }
    }
}
