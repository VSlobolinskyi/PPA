using System.Data.Common;
using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using PpaSettlement.Data;
using PpaSettlement.Testing;

namespace PpaSettlement.IntegrationTests;

/// <summary>
/// The tenants are read once per process and answered from memory after that, so a key no tenant has reaches no
/// database once the first tenant request has loaded them; a load that fails is not kept.
/// </summary>
[Trait("Kind", "integration")]
[Collection(SqlServerCollection.Name)]
public sealed class TenantCacheTests(SqlServerFixture sql)
{
    /// <summary>
    /// After one tenant request, a key no tenant has answers the missing-record 404 (rule T2) and sends no SQL
    /// command, and so does a known key in another case (keys match ordinally); a known tenant's data route sends only
    /// its own query, not a tenant lookup.
    /// </summary>
    [Fact]
    public async Task UnknownKeyAfterFirstLoadSendsNoSql()
    {
        var cancel = TestContext.Current.CancellationToken;
        await using var database = await TestDatabase.SeededAsync(sql, "tenant_cache", cancel);
        var activity = new DatabaseActivity();
        await using var factory = new WebApplicationFactory<Program>();
        await using var host = activity.Host(factory, database);
        using var client = host.CreateClient();

        using (var first = await client.GetAsync("/t/tenant-a/customers", cancel))
        {
            Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        }
        // The tenants' load and the customers' query.
        Assert.Equal(2, activity.CommandsSent);

        foreach (var key in new[] { "no-such-tenant", "TENANT-A", "tenant-a " })
        {
            var before = activity.CommandsSent;
            using var response = await client.GetAsync($"/t/{Uri.EscapeDataString(key)}/customers", cancel);

            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
            Assert.Equal(MissingRecordProblem.ContentType, response.Content.Headers.ContentType?.MediaType);
            using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancel));
            Assert.Equal(MissingRecordProblem.Type, body.RootElement.GetProperty("type").GetString());
            Assert.Equal($"No Tenant has the key {key}.", body.RootElement.GetProperty("detail").GetString());
            Assert.True(before == activity.CommandsSent, $"the key '{key}' sent {activity.CommandsSent - before} SQL command(s)");
        }

        var beforeKnown = activity.CommandsSent;
        using (var known = await client.GetAsync("/t/tenant-b/customers", cancel))
        {
            Assert.Equal(HttpStatusCode.OK, known.StatusCode);
        }
        Assert.Equal(beforeKnown + 1, activity.CommandsSent);
    }

    /// <summary>
    /// A first load that fails is not kept as "no tenants": the request it fails answers an error, never the
    /// missing-record 404, and the next request loads the tenants again and answers 200.
    /// </summary>
    [Fact]
    public async Task FailedLoadIsRetriedByTheNextRequest()
    {
        var cancel = TestContext.Current.CancellationToken;
        await using var database = await TestDatabase.SeededAsync(sql, "tenant_reload", cancel);
        var activity = new DatabaseActivity();
        var fault = new DatabaseFault();
        await using var factory = new WebApplicationFactory<Program>();
        await using var host = activity.Host(factory, database, services =>
            services.ConfigureDbContext<SettlementDbContext>(options => options.AddInterceptors(fault)));
        using var client = host.CreateClient();

        fault.Arm(() => new InvalidOperationException("The database is not there (injected)."), count: 1);
        using (var failed = await client.GetAsync("/t/tenant-a/customers", cancel))
        {
            Assert.Equal(1, fault.Injected);
            Assert.NotEqual(HttpStatusCode.NotFound, failed.StatusCode);
            Assert.NotEqual(HttpStatusCode.OK, failed.StatusCode);
        }

        using (var next = await client.GetAsync("/t/tenant-a/customers", cancel))
        {
            Assert.Equal(HttpStatusCode.OK, next.StatusCode);
        }
        using (var other = await client.GetAsync("/t/tenant-b/customers", cancel))
        {
            Assert.Equal(HttpStatusCode.OK, other.StatusCode);
        }
    }

    /// <summary>
    /// A load that finds no tenant is not kept: on a migrated database the seed job has not written yet, a tenant
    /// request answers the missing-record 404; once the seed has written, the next request loads again and answers
    /// 200, with no restart.
    /// </summary>
    [Fact]
    public async Task EmptyLoadIsNotKept()
    {
        var cancel = TestContext.Current.CancellationToken;
        await using var database = await TestDatabase.MigratedAsync(sql, "tenant_empty", cancel);
        var activity = new DatabaseActivity();
        await using var factory = new WebApplicationFactory<Program>();
        await using var host = activity.Host(factory, database);
        using var client = host.CreateClient();

        using (var before = await client.GetAsync("/t/tenant-a/customers", cancel))
        {
            Assert.Equal(HttpStatusCode.NotFound, before.StatusCode);
        }

        await using (var seed = database.NewContext())
        {
            Assert.Equal(SeedResult.Written, await ReferenceDataSeed.RunAsync(seed, cancel));
        }

        using (var after = await client.GetAsync("/t/tenant-a/customers", cancel))
        {
            Assert.Equal(HttpStatusCode.OK, after.StatusCode);
        }
    }

    /// <summary>
    /// A request that joins a load another request started waits for it only until its own deadline, not the
    /// starter's, and starts the next load when the shared one fails. Request A starts the load at 0 s on the test's
    /// clock; its connect hangs until the test lets it fail with the wake-up error. B arrives at 19.5 s and joins.
    /// The load, with half a second of its own 20-second budget left, gives up; A, out of time too, answers 503; B,
    /// with 20 seconds of its own, starts a new load, which reaches the database, and answers 200.
    /// </summary>
    [Fact]
    public async Task LateJoinerWaitsOnItsOwnDeadline()
    {
        var cancel = TestContext.Current.CancellationToken;
        await using var database = await TestDatabase.SeededAsync(sql, "tenant_late", cancel);
        var clock = new ManualClock(new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero));
        var gate = new FirstOpenGate();
        await using var factory = new WebApplicationFactory<Program>();
        await using var host = new DatabaseActivity().Host(factory, database, services =>
        {
            services.AddSingleton<TimeProvider>(clock);
            services.ConfigureDbContext<SettlementDbContext>(options => options.AddInterceptors(gate));
        });
        using var client = host.CreateClient();

        var a = client.GetAsync("/t/tenant-a/customers", cancel);
        await gate.Entered.WaitAsync(TimeSpan.FromSeconds(30), cancel);
        clock.Advance(TimeSpan.FromSeconds(19.5));
        var b = client.GetAsync("/t/tenant-b/customers", cancel);
        // B reaches the tenants' load and waits on it: the in-memory host answers nothing before that.
        await Task.Delay(TimeSpan.FromSeconds(1), cancel);
        gate.Fail(WakeUpError.Create());

        using var answeredA = await a;
        using var answeredB = await b;
        Assert.Equal(HttpStatusCode.ServiceUnavailable, answeredA.StatusCode);
        Assert.Equal(HttpStatusCode.OK, answeredB.StatusCode);
    }

    /// <summary>The first connect waits until the test fails it; every later one goes through.</summary>
    private sealed class FirstOpenGate : DbConnectionInterceptor
    {
        private readonly TaskCompletionSource _entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _opens;

        public Task Entered => _entered.Task;

        public void Fail(Exception error) => _release.TrySetException(error);

        public override async ValueTask<InterceptionResult> ConnectionOpeningAsync(
            DbConnection connection, ConnectionEventData eventData, InterceptionResult result,
            CancellationToken cancellationToken = default)
        {
            if (Interlocked.Increment(ref _opens) == 1)
            {
                _entered.TrySetResult();
                await _release.Task;
            }
            return result;
        }
    }
}
