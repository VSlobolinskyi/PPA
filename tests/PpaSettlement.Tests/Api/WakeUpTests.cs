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
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using PpaSettlement.Api.Infrastructure.Pipeline;
using PpaSettlement.Api.Infrastructure.Tenancy;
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
    /// <see cref="SilentServer"/>), under a policy whose connect cap, one second, is below its three-second budget, as
    /// the API's 8 seconds are below its 20. The cap ends the connect with SqlClient's timeout (error -2) before the
    /// connection opens, the strategy retries it, and the request answers R4's 503 once the retries run out, never
    /// 500. The load ends as the database not answering too. The connection string is the one the API builds, the
    /// pool's blocking period at <c>Auto</c>, which is on for the loopback: the retries after the first are handed its
    /// stored -2 without a new connect, and are retried the same way, so they may run out before the budget does. The
    /// request answers after at least the cap's one second and in under 8 seconds.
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
        Assert.True(took >= TimeSpan.FromSeconds(1) && took < TimeSpan.FromSeconds(8), $"the request took {took}");
        Assert.True(
            await api.Log.WaitForAsync(e => e.Message.StartsWith(
                "The tenants' load failed (RetryLimitExceededException, ", StringComparison.Ordinal), cancel),
            "the load did not end as the database not answering");
    }

    /// <summary>
    /// A data route's own query meets a database that holds the connect, the tenants already known (the directory reads
    /// them from no database here): as on the tenants' load, the one-second cap ends the real connect before the
    /// connection opens, the strategy retries it within the budget, and the route answers R4's 503, never 500, after at
    /// least the cap's one second and in under 8 seconds.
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
        Assert.True(took >= TimeSpan.FromSeconds(1) && took < TimeSpan.FromSeconds(8), $"the request took {took}");
        Assert.Contains(api.Log.Entries, e => e.Message.StartsWith(
            "The database did not answer within the retry budget on GET /t/tenant-a/customers", StringComparison.Ordinal));
    }

    /// <summary>
    /// The connection string every context is built on has SqlClient's connect timeout at the policy's connect cap,
    /// below its budget: R4's 8 seconds for the API, 15 for the seed job (which the database move's copy job uses too),
    /// whatever the operator's string sets: none, as the deployed setting names none, so SqlClient's default of 15
    /// seconds is what the policy replaces; a shorter one; or a longer one. The policy's value wins, as its
    /// <c>ConnectRetryCount=0</c> does.
    /// </summary>
    [Theory]
    [InlineData(nameof(RetryPolicy.Api), "", 15, 8)]
    [InlineData(nameof(RetryPolicy.Api), ";Connect Timeout=1", 1, 8)]
    [InlineData(nameof(RetryPolicy.Api), ";Connect Timeout=600", 600, 8)]
    [InlineData(nameof(RetryPolicy.Seed), "", 15, 15)]
    [InlineData(nameof(RetryPolicy.Seed), ";Connect Timeout=1", 1, 15)]
    [InlineData(nameof(RetryPolicy.Seed), ";Connect Timeout=600", 600, 15)]
    public void ConnectTimeoutIsThePolicyCap(string policyName, string operatorSetting, int operatorTimeout, int cap)
    {
        var policy = policyName == nameof(RetryPolicy.Api) ? RetryPolicy.Api : RetryPolicy.Seed;
        var setting = "Server=database.invalid;Database=PpaSettlement" + operatorSetting;
        Assert.Equal(operatorTimeout, new SqlConnectionStringBuilder(setting).ConnectTimeout);
        using var context = new SettlementDbContext(new DbContextOptionsBuilder<SettlementDbContext>()
            .UseSettlementSqlServer(setting, policy, TimeProvider.System)
            .Options);

        var built = new SqlConnectionStringBuilder(context.Database.GetConnectionString());

        Assert.Equal(cap, built.ConnectTimeout);
        Assert.Equal(TimeSpan.FromSeconds(cap), policy.ConnectCap);
        Assert.True(policy.ConnectCap < policy.Budget,
            $"the cap {policy.ConnectCap} is not below the {policy.Budget} budget");
        Assert.Equal(DatabaseResilienceExtensions.ConnectTimeoutSeconds(policy), built.ConnectTimeout);
        Assert.Equal(0, built.ConnectRetryCount);
    }

    /// <summary>
    /// A connect cap SqlClient's connect timeout cannot hold is refused as the context is built: none (0, which
    /// SqlClient reads as no limit at all), one under a second, and one with a fraction of a second, which the whole
    /// seconds would round.
    /// </summary>
    [Theory]
    [InlineData(0)]
    [InlineData(500)]
    [InlineData(1500)]
    public void ConnectCapSqlClientCannotHoldIsRefused(int capMilliseconds)
    {
        var policy = RetryPolicy.Api with { ConnectCap = TimeSpan.FromMilliseconds(capMilliseconds) };

        var refused = Assert.Throws<ArgumentOutOfRangeException>(() =>
            new DbContextOptionsBuilder<SettlementDbContext>()
                .UseSettlementSqlServer("Server=database.invalid;Database=PpaSettlement", policy, TimeProvider.System));

        Assert.Equal("policy", refused.ParamName);
    }

    /// <summary>
    /// Rule R4's capped connect, on a real SqlClient connect to <see cref="SilentServer"/>, which holds each one
    /// without answering: under a test policy of a four-second budget and a one-second cap in place of the 20 and the
    /// 8, on the real clock, since SqlClient's connect timeout runs on it. Each connect ends at the cap with
    /// SqlClient's timeout (-2) before the connection opens and is tried again with a new connect, and the work fails
    /// as the retries run out with the budget, <see cref="RetryLimitExceededException"/>, which
    /// <see cref="DatabaseUnavailable.Is"/> takes for the database not answering, so a data route answers it 503;
    /// never as the -2 itself, which the problem handler would answer 500. The pool's blocking period is off
    /// (<c>NeverBlock</c>), as SqlClient's <c>Auto</c> leaves it for the deployed Azure SQL host: on the loopback,
    /// <c>Auto</c> would hand each retry the first connect's stored failure, and the server would see one connect.
    /// </summary>
    [Fact]
    public async Task CappedConnectIsRetriedWithinTheBudget()
    {
        var cancel = TestContext.Current.CancellationToken;
        await using var silent = new SilentServer();
        var policy = new RetryPolicy(
            Budget: TimeSpan.FromSeconds(4),
            ConnectCap: TimeSpan.FromSeconds(1),
            Delays: [TimeSpan.FromMilliseconds(100)],
            MaxRetryCount: 10,
            MinimumAttempt: TimeSpan.FromMilliseconds(500));
        var setting = new SqlConnectionStringBuilder(silent.ConnectionString(15))
        {
            PoolBlockingPeriod = PoolBlockingPeriod.NeverBlock,
        }.ConnectionString;
        await using var context = new SettlementDbContext(new DbContextOptionsBuilder<SettlementDbContext>()
            .UseSettlementSqlServer(setting, policy, TimeProvider.System)
            .Options);

        var started = Stopwatch.StartNew();
        var failed = await Record.ExceptionAsync(() => context.Tenants.ToListAsync(cancel));
        var took = started.Elapsed;

        var limit = Assert.IsType<RetryLimitExceededException>(failed);
        Assert.True(DatabaseUnavailable.Is(limit), "the failure is not what a data route answers 503");
        Assert.IsType<TimeoutException>(limit.InnerException);
        Assert.True(silent.Connections >= 2, $"the server saw {silent.Connections} connect(s), not a fresh one");
        Assert.True(took >= TimeSpan.FromSeconds(3.5) && took < TimeSpan.FromSeconds(8), $"the work took {took}");
    }

    /// <summary>
    /// Rule R4's cap on a sign-in token fetch (<c>Active Directory Managed Identity</c> on the deployed API, <c>Active
    /// Directory Default</c> in the jobs). SqlClient's provider cancels a fetch that outlasts the connect timeout, now
    /// the cap. SqlClient 6.1.7 reports that as one error numbered 0, of class 20, naming the procedure
    /// <c>AcquireToken</c>, with the cancellation inside; <c>GetFedAuthToken</c> builds it in
    /// <c>SqlInternalConnectionTds.cs:2729-2745</c>. A token fetch needs a server that answers the TLS pre-login and the
    /// login, which no server of these tests does, so an interceptor in this test stands in for SqlClient's own throw:
    /// it throws that shape where the connection opens. EF Core reports the interceptor's throw to
    /// <c>ConnectionFailed</c>, as it reports SqlClient's, so the open's failure is marked; this test's take-out (the
    /// recognition removed, the test failing with the <see cref="SqlException"/>) is the evidence that the marking
    /// happens. The open is tried again until the two-second budget runs out, and the work fails as
    /// <see cref="RetryLimitExceededException"/>, which <see cref="DatabaseUnavailable.Is"/> takes for the database
    /// not answering (503), never as the error itself (500). The cancellation is found inside directly (Managed
    /// Identity), or one exception further in, as Azure.Identity's <c>AuthenticationFailedException</c> carries it
    /// from a <c>DefaultAzureCredential</c> whose source is chosen (another exception stands in for it here, since two
    /// referenced assemblies define that name). Two shapes keep their type after one try: the same error with no
    /// cancellation inside, a token fetch that failed otherwise; and MSAL's own failure, of class 11 with no inner
    /// exception (<c>AdapterUtil.cs:456-479</c>).
    /// </summary>
    [Fact]
    public async Task CappedTokenFetchIsRetriedWithinTheBudget()
    {
        var cancel = TestContext.Current.CancellationToken;
        var policy = new RetryPolicy(
            Budget: TimeSpan.FromSeconds(2),
            ConnectCap: TimeSpan.FromSeconds(1),
            Delays: [TimeSpan.FromMilliseconds(100)],
            MaxRetryCount: 10,
            MinimumAttempt: TimeSpan.FromMilliseconds(500));

        Exception[] cancellations =
        [
            new TaskCanceledException(),
            new InvalidOperationException("The token request failed.", new TaskCanceledException()),
        ];
        foreach (var cancellation in cancellations)
        {
            var cancelled = new FailingOpen(() => TokenFetchFailure(OpenFailures.TokenFetchErrorClass, cancellation));

            var failed = await Record.ExceptionAsync(() => QueryAsync(policy, cancelled, cancel));

            var limit = Assert.IsType<RetryLimitExceededException>(failed);
            Assert.True(DatabaseUnavailable.Is(limit), "the failure is not what a data route answers 503");
            Assert.IsType<TimeoutException>(limit.InnerException);
            Assert.True(cancelled.Thrown >= 2, $"the open was tried {cancelled.Thrown} time(s), not again");
        }

        (byte ErrorClass, Exception? Inner)[] others =
        [
            (OpenFailures.TokenFetchErrorClass, new InvalidOperationException("No identity is available.")),
            (11, null),
        ];
        foreach (var (errorClass, inner) in others)
        {
            var other = new FailingOpen(() => TokenFetchFailure(errorClass, inner));

            var failed = await Record.ExceptionAsync(() => QueryAsync(policy, other, cancel));

            Assert.IsType<SqlException>(failed);
            Assert.Equal(1, other.Thrown);
        }
    }

    /// <summary>The token fetch's failure in the shape SqlClient 6.1.7 builds it, of the given class.</summary>
    private static SqlException TokenFetchFailure(byte errorClass, Exception? inner) =>
        SqlErrors.Create(0, 0, errorClass, WakeUpError.Server, inner?.Message ?? "The token fetch failed.",
            OpenFailures.TokenFetchProcedure, inner);

    /// <summary>A query on a context under <paramref name="policy"/>, every open failing through <paramref name="open"/>.</summary>
    private static async Task QueryAsync(RetryPolicy policy, FailingOpen open, CancellationToken cancel)
    {
        await using var context = new SettlementDbContext(new DbContextOptionsBuilder<SettlementDbContext>()
            .UseSettlementSqlServer(ApiHost.UnreachableDatabase, policy, TimeProvider.System)
            .AddInterceptors(open)
            .Options);
        await context.Tenants.ToListAsync(cancel);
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
            ConnectCap: TimeSpan.FromSeconds(8),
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
            ConnectCap: TimeSpan.FromSeconds(8),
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
    /// The API on <paramref name="silent"/>, under a three-second budget whose connect cap is one second, so each
    /// connect ends at the cap and is retried, until the retries or the budget's three seconds run out. The setting's
    /// own connect timeout is 15 seconds, SqlClient's default, which the policy's cap replaces.
    /// </summary>
    private static WebApplicationFactory<Program> OnSilentServer(
        ApiHost api, SilentServer silent, Action<IServiceCollection>? configure = null) =>
        api.WithWebHostBuilder(builder => builder
            .UseSetting($"ConnectionStrings:{Program.ConnectionStringName}", silent.ConnectionString(15))
            .ConfigureTestServices(services =>
            {
                services.AddSingleton(new RetryPolicy(
                    Budget: TimeSpan.FromSeconds(3),
                    ConnectCap: TimeSpan.FromSeconds(1),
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

    /// <summary>
    /// An open that fails, after a short wait, with the exception <paramref name="failure"/> makes, thrown where EF Core
    /// opens the connection, so EF Core reports it to its interceptors' <c>ConnectionFailed</c> as SqlClient's own.
    /// </summary>
    private sealed class FailingOpen(Func<Exception> failure) : DbConnectionInterceptor
    {
        private int _thrown;

        public int Thrown => Volatile.Read(ref _thrown);

        public override async ValueTask<InterceptionResult> ConnectionOpeningAsync(
            DbConnection connection, ConnectionEventData eventData, InterceptionResult result,
            CancellationToken cancellationToken = default)
        {
            await Task.Delay(TimeSpan.FromMilliseconds(200), cancellationToken);
            Interlocked.Increment(ref _thrown);
            throw failure();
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
