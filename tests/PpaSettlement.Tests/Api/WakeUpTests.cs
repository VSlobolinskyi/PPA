using System.Data.Common;
using System.Diagnostics;
using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using PpaSettlement.Api.Pipeline;
using PpaSettlement.Api.Tenancy;
using PpaSettlement.Data;
using PpaSettlement.Data.Resilience;
using PpaSettlement.Testing;

namespace PpaSettlement.Tests.Api;

/// <summary>
/// Rule R4's paused database on the in-memory host, whose database cannot be reached: the wake-up error is injected
/// where the connection opens and the clock is the test's, or a real connect is held by a server that never answers.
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
        Assert.True(await api.Log.WaitForAsync(e => e.Message == loadFailed, cancel), "the load's failure was not logged");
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
    /// The tenants' load meets a database that holds the connect and never answers (a real SqlClient connect to
    /// <see cref="SilentServer"/>), on a connection string whose own connect timeout, one second, is shorter than the
    /// budget, as SqlClient's 15-second default is shorter than the API's 20 seconds. The connect timeout is set from
    /// the policy, so the budget's cut ends the connect, not SqlClient's own timeout (error -2, which the retries do
    /// not know), and the request answers R4's 503, never 500. The load ends as the database not answering too.
    /// </summary>
    [Fact]
    public async Task ConnectHeldOnTheTenantsLoadAnswers503()
    {
        var cancel = TestContext.Current.CancellationToken;
        await using var silent = new SilentServer();
        await using var api = new ApiHost();
        await using var host = OnSilentServer(api, silent);
        using var client = host.CreateClient();

        var started = Stopwatch.StartNew();
        using var response = await client.GetAsync("/t/tenant-a/customers", cancel);
        var took = started.Elapsed;

        await AssertUnavailableAsync(response, cancel);
        Assert.True(silent.Connections >= 1, "no connect reached the server");
        Assert.True(took >= TimeSpan.FromSeconds(2.5) && took < TimeSpan.FromSeconds(8), $"the request took {took}");
        Assert.True(
            await api.Log.WaitForAsync(e => e.Message.StartsWith(
                "The tenants' load failed (RetryLimitExceededException, ", StringComparison.Ordinal), cancel),
            "the load did not end as the database not answering");
    }

    /// <summary>
    /// A data route's own query meets a database that holds the connect, the tenants already known (the directory reads
    /// them from no database here): as on the tenants' load, the budget's cut ends the real connect, not the
    /// connection string's one-second timeout, and the route answers R4's 503, never 500.
    /// </summary>
    [Fact]
    public async Task ConnectHeldOnTheRouteQueryAnswers503()
    {
        var cancel = TestContext.Current.CancellationToken;
        await using var silent = new SilentServer();
        await using var api = new ApiHost();
        var tenants = new TenantDirectory(
            () => Task.FromResult<IReadOnlyCollection<RouteTenant>>([new RouteTenant(Guid.NewGuid(), "tenant-a")]),
            RetryPolicy.Api, TimeProvider.System, NullLogger<TenantDirectory>.Instance);
        await using var host = OnSilentServer(api, silent, services => services.AddSingleton(tenants));
        using var client = host.CreateClient();

        var started = Stopwatch.StartNew();
        using var response = await client.GetAsync("/t/tenant-a/customers", cancel);
        var took = started.Elapsed;

        await AssertUnavailableAsync(response, cancel);
        Assert.True(silent.Connections >= 1, "no connect reached the server");
        Assert.True(took >= TimeSpan.FromSeconds(2.5) && took < TimeSpan.FromSeconds(8), $"the request took {took}");
        Assert.Contains(api.Log.Entries, e => e.Message.StartsWith(
            "The database did not answer within the retry budget on GET /t/tenant-a/customers", StringComparison.Ordinal));
    }

    /// <summary>
    /// The connection string every context is built on has SqlClient's connect timeout beyond each policy's budget, the
    /// API's and the seed job's (which the database move's copy job uses too), whatever the operator's string sets:
    /// none, as the deployed setting names none, so SqlClient's default of 15 seconds is what the policy replaces; a
    /// shorter one; or a longer one. The policy's value wins, as its <c>ConnectRetryCount=0</c> does.
    /// </summary>
    [Theory]
    [InlineData(nameof(RetryPolicy.Api), "", 15)]
    [InlineData(nameof(RetryPolicy.Api), ";Connect Timeout=1", 1)]
    [InlineData(nameof(RetryPolicy.Api), ";Connect Timeout=600", 600)]
    [InlineData(nameof(RetryPolicy.Seed), "", 15)]
    [InlineData(nameof(RetryPolicy.Seed), ";Connect Timeout=1", 1)]
    [InlineData(nameof(RetryPolicy.Seed), ";Connect Timeout=600", 600)]
    public void ConnectTimeoutOutlastsTheBudget(string policyName, string operatorSetting, int operatorTimeout)
    {
        var policy = policyName == nameof(RetryPolicy.Api) ? RetryPolicy.Api : RetryPolicy.Seed;
        var setting = "Server=database.invalid;Database=PpaSettlement" + operatorSetting;
        Assert.Equal(operatorTimeout, new SqlConnectionStringBuilder(setting).ConnectTimeout);
        using var context = new SettlementDbContext(new DbContextOptionsBuilder<SettlementDbContext>()
            .UseSettlementSqlServer(setting, policy, TimeProvider.System)
            .Options);

        var built = new SqlConnectionStringBuilder(context.Database.GetConnectionString());

        Assert.True(TimeSpan.FromSeconds(built.ConnectTimeout) > policy.Budget,
            $"Connect Timeout {built.ConnectTimeout} s does not outlast the {policy.Budget} budget");
        Assert.Equal(DatabaseResilienceExtensions.ConnectTimeoutSeconds(policy), built.ConnectTimeout);
        Assert.Equal(0, built.ConnectRetryCount);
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

    /// <summary>
    /// The API on <paramref name="silent"/>, its connection string's own connect timeout one second, under a
    /// three-second budget, so a connect SqlClient's own timeout ended would fail at one second and a connect the
    /// budget's cut ends would fail at three.
    /// </summary>
    private static WebApplicationFactory<Program> OnSilentServer(
        ApiHost api, SilentServer silent, Action<IServiceCollection>? configure = null) =>
        api.WithWebHostBuilder(builder => builder
            .UseSetting($"ConnectionStrings:{Program.ConnectionStringName}", silent.ConnectionString(1))
            .ConfigureTestServices(services =>
            {
                services.AddSingleton(new RetryPolicy(
                    Budget: TimeSpan.FromSeconds(3),
                    Delays: [TimeSpan.FromMilliseconds(100)],
                    MaxRetryCount: 10,
                    MinimumAttempt: TimeSpan.FromMilliseconds(500)));
                configure?.Invoke(services);
            }));

    /// <summary>R4's 503: <c>Retry-After: 30</c>, problem details in R4's words, and nothing of the cause.</summary>
    private static async Task AssertUnavailableAsync(HttpResponseMessage response, CancellationToken cancel)
    {
        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Equal(TimeSpan.FromSeconds(30), response.Headers.RetryAfter?.Delta);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        var text = await response.Content.ReadAsStringAsync(cancel);
        using var body = JsonDocument.Parse(text);
        Assert.Equal(503, body.RootElement.GetProperty("status").GetInt32());
        Assert.Equal(DatabaseUnavailable.Title, body.RootElement.GetProperty("title").GetString());
        Assert.Equal(DatabaseUnavailable.Detail, body.RootElement.GetProperty("detail").GetString());
        foreach (var leak in new[] { "127.0.0.1", "SqlException", "Exception", "Timeout Expired" })
        {
            Assert.DoesNotContain(leak, text, StringComparison.OrdinalIgnoreCase);
        }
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
