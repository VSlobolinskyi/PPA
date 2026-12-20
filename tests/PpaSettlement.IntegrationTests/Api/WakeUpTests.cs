using System.Diagnostics;
using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PpaSettlement.Api.Features.Robots;
using PpaSettlement.Api.Infrastructure.Pipeline;
using PpaSettlement.Data;
using PpaSettlement.Data.Resilience;
using PpaSettlement.IntegrationTests.Commands;
using PpaSettlement.IntegrationTests.Fixtures;
using PpaSettlement.Testing;

namespace PpaSettlement.IntegrationTests.Api;

/// <summary>
/// The database's wake-up error (40613, injected, since a SQL Server container never returns it) on the container
/// database: a data route retries through it and answers, or answers 503 once the retries run out; a command retried
/// through it commits once. SqlClient's timeout (-2) on a command, and a fault of the code, are not retried and answer
/// 500. A connect held without an answer is ended by the attempt's connect cap and tried again: here
/// <c>LaterAttemptGetsAFreshConnect</c>, under the API's own policy, reaches the database on the later attempt; the
/// unit tests <c>ConnectHeldOnTheTenantsLoadAnswers503</c>, <c>ConnectHeldOnTheRouteQueryAnswers503</c> and
/// <c>CappedConnectIsRetriedWithinTheBudget</c> hold every connect, on a real SqlClient connect, until the 503. The
/// other retries use a short policy here, so the tests run quickly; the API's own policy and its 20-second budget are
/// also the unit test <c>PausedDatabaseAnswers503</c>'s.
/// </summary>
[Trait("Kind", "integration")]
[Collection(SqlServerCollection.Name)]
public sealed class WakeUpTests(SqlServerFixture sql)
{
    /// <summary>Three retries, 50 ms apart, well inside a 30-second budget.</summary>
    private static readonly RetryPolicy Quick = new(
        Budget: TimeSpan.FromSeconds(30),
        ConnectCap: TimeSpan.FromSeconds(8),
        Delays: [TimeSpan.FromMilliseconds(50)],
        MaxRetryCount: 3,
        MinimumAttempt: TimeSpan.FromMilliseconds(100));

    /// <summary>
    /// The wake-up error on the first two tries of the tenants' load, then on the first two tries of a data route's
    /// query: each request is retried through it and answers 200.
    /// </summary>
    [Fact]
    public async Task DataRouteRetriesThroughTheWakeUp()
    {
        var cancel = TestContext.Current.CancellationToken;
        await using var database = await TestDatabase.SeededAsync(sql, "wakeup_retry", cancel);
        var fault = new DatabaseFault();
        await using var factory = new WebApplicationFactory<Program>();
        await using var host = Host(factory, database, fault);
        using var client = host.CreateClient();

        // The first request's first database work is the tenants' load.
        fault.Arm(WakeUpError.Create, count: 2);
        using (var first = await client.GetAsync("/t/tenant-a/customers", cancel))
        {
            Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        }
        Assert.Equal(2, fault.Injected);

        // The tenants are loaded now: these fail the customers' query.
        fault.Arm(WakeUpError.Create, count: 2);
        using (var second = await client.GetAsync("/t/tenant-b/customers", cancel))
        {
            Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        }
        Assert.Equal(4, fault.Injected);
    }

    /// <summary>
    /// The wake-up error on every try: the data route answers 503 once the retries run out (one try and three
    /// retries), with <c>Retry-After: 30</c>, the noindex header and a problem-details body that says both causes
    /// and names no exception, error number or server. <c>/health</c> and <c>/robots.txt</c> still answer 200 with no
    /// <c>Retry-After</c>. Once the database answers, the same route answers 200: the failed load was not kept.
    /// </summary>
    [Fact]
    public async Task DataRouteAnswers503WhenRetriesRunOut()
    {
        var cancel = TestContext.Current.CancellationToken;
        await using var database = await TestDatabase.SeededAsync(sql, "wakeup_503", cancel);
        var fault = new DatabaseFault();
        await using var factory = new WebApplicationFactory<Program>();
        await using var host = Host(factory, database, fault);
        using var client = host.CreateClient();

        fault.Arm(WakeUpError.Create);
        using (var unavailable = await client.GetAsync("/t/tenant-a/customers", cancel))
        {
            await AssertUnavailableAsync(unavailable, cancel);
        }
        Assert.Equal(Quick.MaxRetryCount + 1, fault.Injected);

        foreach (var path in new[] { "/health", RobotsTxtEndpoint.Path })
        {
            using var answered = await client.GetAsync(path, cancel);
            Assert.Equal(HttpStatusCode.OK, answered.StatusCode);
            Assert.Null(answered.Headers.RetryAfter);
        }
        Assert.Equal(Quick.MaxRetryCount + 1, fault.Injected);

        fault.Disarm();
        using (var awake = await client.GetAsync("/t/tenant-a/customers", cancel))
        {
            Assert.Equal(HttpStatusCode.OK, awake.StatusCode);
        }
    }

    /// <summary>
    /// Rule R4's fresh attempt, under the API's own policy (a 20-second budget, each connect capped at 8 seconds): the
    /// first connect is held without an answer by a relay in front of the test database, as a gateway's half-open
    /// path holds it; the cap ends it, and the next attempt's connect, passed through to the database, loads the
    /// tenants, so the data route answers 200 after the cap and within the 20 seconds, the relay having seen exactly
    /// two connections. The pool's blocking period is off (<c>NeverBlock</c>), as SqlClient's <c>Auto</c> leaves it for
    /// the deployed Azure SQL host: on the loopback, <c>Auto</c> would hand the next attempt the held connect's stored
    /// failure for the blocking period's first seconds instead of a new connect.
    /// </summary>
    [Fact]
    public async Task LaterAttemptGetsAFreshConnect()
    {
        var cancel = TestContext.Current.CancellationToken;
        await using var database = await TestDatabase.SeededAsync(sql, "wakeup_fresh", cancel);
        await using var relay = new HoldFirstRelay(database.ConnectionString);
        var setting = new SqlConnectionStringBuilder(relay.Through(database.ConnectionString))
        {
            PoolBlockingPeriod = PoolBlockingPeriod.NeverBlock,
        }.ConnectionString;
        await using var host = new SeededHost(setting);
        using var client = host.CreateClient();

        var started = Stopwatch.StartNew();
        using var response = await client.GetAsync("/t/tenant-a/customers", cancel);
        var took = started.Elapsed;

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(took >= RetryPolicy.Api.ConnectCap && took < RetryPolicy.Api.Budget, $"the request took {took}");
        Assert.Equal(2, relay.Connections);
    }

    /// <summary>
    /// What stays 500: a fault of the code (208, "Invalid object name") on a data route's query, and SqlClient's
    /// timeout (-2) on a command whose connection is open, which EF Core does not retry because the command may have
    /// completed. Each is tried once and answers 500 with no <c>Retry-After</c>; the tenants are loaded first, so each
    /// comes on the route's own query.
    /// </summary>
    [Theory]
    [InlineData(SqlErrors.InvalidObjectNumber)]
    [InlineData(SqlErrors.TimeoutNumber)]
    public async Task ErrorOnAnOpenConnectionAnswers500(int number)
    {
        var cancel = TestContext.Current.CancellationToken;
        await using var database = await TestDatabase.SeededAsync(sql, $"wakeup_open_{Math.Abs(number)}", cancel);
        var fault = new DatabaseFault();
        await using var factory = new WebApplicationFactory<Program>();
        await using var host = Host(factory, database, fault);
        using var client = host.CreateClient();
        using (var loaded = await client.GetAsync("/t/tenant-a/customers", cancel))
        {
            Assert.Equal(HttpStatusCode.OK, loaded.StatusCode);
        }

        fault.Arm(number == SqlErrors.TimeoutNumber ? SqlErrors.Timeout : SqlErrors.InvalidObject, point: FaultPoint.Command);
        using var response = await client.GetAsync("/t/tenant-b/customers", cancel);

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.Null(response.Headers.RetryAfter);
        Assert.Equal(1, fault.Injected);
    }

    /// <summary>
    /// A command meets the wake-up error twice inside its transaction, the first time on its write: each attempt is
    /// rolled back and the whole command runs again, so it succeeds, writes its one reading once, and started one
    /// transaction per attempt. The guard: without the execution strategy around the transaction, EF Core refuses the user-started
    /// transaction under the retrying strategy.
    /// </summary>
    [Fact]
    public async Task CommandUnderTheWakeUpCommitsOnce()
    {
        var cancel = TestContext.Current.CancellationToken;
        await using var database = await TestDatabase.SeededAsync(sql, "wakeup_command", cancel);
        var fault = new DatabaseFault();
        await using var host = new CommandHost(database, Quick, fault);
        var tenant = Seeded.Tenant("tenant-a").Id;
        var before = await database.TableStatesAsync(cancel);

        // Let the tenant check, the plant's and the version's lookups through, then fail the insert and the retry's
        // first command, each inside its attempt's transaction.
        fault.Arm(WakeUpError.Create, count: 2, point: FaultPoint.Command, skip: 3);
        var written = await host.SendAsync(new WritesWhenValid(tenant, EnergyWh: 7), cancel);

        Assert.True(written.Succeeded, written.ToString());
        Assert.Equal(2, fault.Injected);
        Assert.Equal(3, host.TransactionsStarted);
        var after = await database.TableStatesAsync(cancel);
        Assert.Equal(before["GenerationReadings"].Rows + 1, after["GenerationReadings"].Rows);
        await using var read = database.NewContext(tenant);
        Assert.Equal(1, await read.GenerationReadings.CountAsync(r => r.EnergyWh == 7, cancel));
    }

    /// <summary>
    /// A data route whose query meets a real error just after its try is cut at the request's deadline answers 500,
    /// the error's own answer, not the 503 of a database that did not answer in time. The tenants are loaded first, so
    /// the error comes on the route's own query.
    /// </summary>
    [Fact]
    public async Task ErrorAfterTheDeadlineAnswers500()
    {
        var cancel = TestContext.Current.CancellationToken;
        await using var database = await TestDatabase.SeededAsync(sql, "wakeup_500", cancel);
        var failing = new FailsWhenCancelled();
        var shortBudget = Quick with { Budget = TimeSpan.FromSeconds(2) };
        await using var factory = new WebApplicationFactory<Program>();
        await using var host = new DatabaseActivity().Host(factory, database, services =>
        {
            services.AddSingleton(shortBudget);
            services.ConfigureDbContext<SettlementDbContext>(options => options.AddInterceptors(failing));
        });
        using var client = host.CreateClient();
        using (var loaded = await client.GetAsync("/t/tenant-a/customers", cancel))
        {
            Assert.Equal(HttpStatusCode.OK, loaded.StatusCode);
        }

        failing.Arm();
        using var response = await client.GetAsync("/t/tenant-b/customers", cancel);

        Assert.Equal(1, failing.Failed);
        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.Null(response.Headers.RetryAfter);
    }

    /// <summary>
    /// What the strategy around the transaction prevents: a transaction started outside it, under the retrying
    /// strategy, is refused by EF Core at its first query, so every command would fail on the deployed database.
    /// </summary>
    [Fact]
    public async Task UserTransactionOutsideTheStrategyIsRefused()
    {
        var cancel = TestContext.Current.CancellationToken;
        await using var database = await TestDatabase.SeededAsync(sql, "wakeup_refused", cancel);
        await using var context = new SettlementDbContext(new DbContextOptionsBuilder<SettlementDbContext>()
            .UseSettlementSqlServer(database.ConnectionString, Quick, TimeProvider.System).Options);

        await using var transaction = await context.Database.BeginTransactionAsync(cancel);
        var refused = await Assert.ThrowsAsync<InvalidOperationException>(() => context.Tenants.AnyAsync(cancel));
        Assert.Contains("does not support user-initiated transactions", refused.Message, StringComparison.Ordinal);
    }

    private static WebApplicationFactory<Program> Host(
        WebApplicationFactory<Program> factory, TestDatabase database, DatabaseFault fault) =>
        new DatabaseActivity().Host(factory, database, services =>
        {
            services.AddSingleton(Quick);
            services.ConfigureDbContext<SettlementDbContext>(options => options.AddInterceptors(fault));
        });

    private static async Task AssertUnavailableAsync(HttpResponseMessage response, CancellationToken cancel)
    {
        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Equal(TimeSpan.FromSeconds(30), response.Headers.RetryAfter?.Delta);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        Assert.True(response.Headers.TryGetValues(NoIndex.HeaderName, out var noindex));
        Assert.Equal([NoIndex.HeaderValue], noindex);
        var text = await response.Content.ReadAsStringAsync(cancel);
        using var body = JsonDocument.Parse(text);
        Assert.Equal(503, body.RootElement.GetProperty("status").GetInt32());
        Assert.Equal(DatabaseUnavailable.Title, body.RootElement.GetProperty("title").GetString());
        Assert.Equal(DatabaseUnavailable.Detail, body.RootElement.GetProperty("detail").GetString());
        foreach (var leak in new[] { "40613", WakeUpError.Server, "SqlException", "Exception", "not currently available" })
        {
            Assert.DoesNotContain(leak, text, StringComparison.OrdinalIgnoreCase);
        }
    }
}
