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
/// Rule R4's paused database on the in-memory host, whose database cannot be reached: the wake-up error, or a connect
/// timeout, is injected where the connection opens, and the clock is the test's.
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

        // Both warnings name the SQL error's number, never its message or the server: the 503's, and the tenants'
        // load's own, which is logged as the load fails, whether or not a request still waits for it.
        var loadFailed = "The tenants' load failed (RetryLimitExceededException, SQL error 40613)";
        for (var waited = 0; waited < 50 && !api.Log.Entries.Any(e => e.Message == loadFailed); waited++)
        {
            await Task.Delay(TimeSpan.FromMilliseconds(100), cancel);
        }
        Assert.Contains(api.Log.Entries, e => e.Message == loadFailed);
        var unavailable = Assert.Single(api.Log.Entries,
            e => e.Message.StartsWith("The database did not answer", StringComparison.Ordinal));
        Assert.EndsWith("(SqlException, SQL error 40613)", unavailable.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(WakeUpError.Server, unavailable.Message, StringComparison.Ordinal);

        // /health answers from the host alone, database or not.
        using var health = await client.GetAsync("/health", cancel);
        Assert.Equal(HttpStatusCode.OK, health.StatusCode);
        Assert.Null(health.Headers.RetryAfter);
        Assert.Equal(3, fault.Injected);
    }

    /// <summary>
    /// Every connect of the tenants' load ends in SqlClient's own timeout (-2) before its connection opens, as a
    /// connect does while the database resumes, each try taking six seconds on the test's clock: the tries are
    /// retried as the wake-up error is, at 0, 6 and 12 seconds, and the request answers R4's 503 with
    /// <c>Retry-After: 30</c>, never the 500 of an error the retries do not know.
    /// </summary>
    [Fact]
    public async Task ConnectTimeoutOnTheTenantsLoadAnswers503()
    {
        var cancel = TestContext.Current.CancellationToken;
        var clock = new ManualClock(new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero));
        var fault = new DatabaseFault { OnInjected = () => clock.Advance(TimeSpan.FromSeconds(6)) };
        fault.Arm(SqlErrors.Timeout);
        await using var api = new ApiHost();
        await using var host = WithFault(api, fault, clock);
        using var client = host.CreateClient();

        using var response = await client.GetAsync("/t/tenant-a/customers", cancel);

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Equal(3, fault.Injected);
        Assert.Equal(TimeSpan.FromSeconds(30), response.Headers.RetryAfter?.Delta);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        var text = await response.Content.ReadAsStringAsync(cancel);
        using var body = JsonDocument.Parse(text);
        Assert.Equal(503, body.RootElement.GetProperty("status").GetInt32());
        Assert.Equal(DatabaseUnavailable.Title, body.RootElement.GetProperty("title").GetString());
        Assert.Equal(DatabaseUnavailable.Detail, body.RootElement.GetProperty("detail").GetString());
        foreach (var leak in new[] { WakeUpError.Server, "SqlException", "Exception", "Timeout Expired", "pre-login" })
        {
            Assert.DoesNotContain(leak, text, StringComparison.OrdinalIgnoreCase);
        }

        var loadFailed = "The tenants' load failed (RetryLimitExceededException, SQL error -2)";
        for (var waited = 0; waited < 50 && !api.Log.Entries.Any(e => e.Message == loadFailed); waited++)
        {
            await Task.Delay(TimeSpan.FromMilliseconds(100), cancel);
        }
        Assert.Contains(api.Log.Entries, e => e.Message == loadFailed);
        var unavailable = Assert.Single(api.Log.Entries,
            e => e.Message.StartsWith("The database did not answer", StringComparison.Ordinal));
        Assert.EndsWith("(TimeoutException, SQL error -2)", unavailable.Message, StringComparison.Ordinal);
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
    /// a connect that, once its try is cancelled, fails with an error of its own fails the query with that error, not
    /// with the strategy's "retries ran out" that the API answers 503. The data route's 500 is the integration test
    /// <c>ErrorAfterTheDeadlineAnswers500</c>'s.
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
        failing.Arm();
        await using var context = new SettlementDbContext(new DbContextOptionsBuilder<SettlementDbContext>()
            .UseSettlementSqlServer(ApiHost.UnreachableDatabase, policy, TimeProvider.System)
            .AddInterceptors(failing)
            .Options);

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => context.Tenants.ToListAsync(cancel));

        Assert.Equal(FailsWhenCancelled.Message, error.Message);
        Assert.Equal(1, failing.Failed);
    }

    private static WebApplicationFactory<Program> WithFault(ApiHost api, DatabaseFault fault, TimeProvider clock) =>
        api.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.AddSingleton(clock);
            services.ConfigureDbContext<SettlementDbContext>(options => options.AddInterceptors(fault));
        }));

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
