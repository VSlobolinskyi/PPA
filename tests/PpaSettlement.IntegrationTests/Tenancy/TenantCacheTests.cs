using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PpaSettlement.Data;
using PpaSettlement.Data.Seeding;
using PpaSettlement.IntegrationTests.Fixtures;
using PpaSettlement.Testing;

namespace PpaSettlement.IntegrationTests.Tenancy;

/// <summary>
/// The tenants are kept in memory once a load has found them, and loaded again until then, so a key no tenant has
/// reaches no database once a tenant request has loaded them; a load that fails is not kept.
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
    /// request answers the missing-record 404, reading the empty table once; once the seed has written, the next
    /// request loads again and answers 200, with no restart.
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
        // One read of the empty table: the store answers from the load the middleware waited for.
        Assert.Equal(1, activity.CommandsSent);

        await using (var seed = database.NewContext())
        {
            Assert.Equal(SeedResult.Written, await ReferenceDataSeed.RunAsync(seed, cancel));
        }

        using (var after = await client.GetAsync("/t/tenant-a/customers", cancel))
        {
            Assert.Equal(HttpStatusCode.OK, after.StatusCode);
        }
    }
}
