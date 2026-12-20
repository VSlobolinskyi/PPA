using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using PpaSettlement.Api.Features.Customers;
using PpaSettlement.IntegrationTests.Fixtures;
using PpaSettlement.Testing;

namespace PpaSettlement.IntegrationTests.Api;

[Trait("Kind", "integration")]
[Collection(SqlServerCollection.Name)]
public sealed class CustomersRouteTests(SqlServerFixture sql)
{
    /// <summary>
    /// Rule T1 end to end, on the seeded database: <c>GET /t/tenant-a/customers</c> answers 200 with tenant A's
    /// customers only, ordered by code, and <c>GET /t/tenant-b/customers</c> tenant B's only, each compared with the
    /// tenant's own rows. So the context the handler reads through carries the route's tenant.
    /// </summary>
    [Fact]
    public async Task CustomersAreTheRouteTenants()
    {
        var cancel = TestContext.Current.CancellationToken;
        await using var host = Host();
        using var client = host.CreateClient();

        Dictionary<string, Guid> tenants;
        await using (var context = sql.Seeded.NewContext())
        {
            tenants = await context.Tenants.ToDictionaryAsync(t => t.Key, t => t.Id, cancel);
        }
        Assert.Equal(["tenant-a", "tenant-b"], tenants.Keys.Order(StringComparer.Ordinal));

        foreach (var (key, tenantId) in tenants)
        {
            List<CustomerItem> expected;
            await using (var context = sql.Seeded.NewContext(tenantId))
            {
                expected = await context.Customers.OrderBy(c => c.Code)
                    .Select(c => new CustomerItem(c.Id, c.Code, c.Name)).ToListAsync(cancel);
            }
            Assert.NotEmpty(expected);

            using var response = await client.GetAsync($"/t/{key}/customers", cancel);

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var answered = await response.Content.ReadFromJsonAsync<List<CustomerItem>>(cancel);
            Assert.Equal(expected, answered);
        }
    }

    /// <summary>
    /// A key no tenant has answers 404 with the problem-details body of a missing record: the same type and title,
    /// and a detail naming the tenant key, as a missing record's names its id.
    /// </summary>
    [Fact]
    public async Task UnknownTenantKeyIsNotFound()
    {
        var cancel = TestContext.Current.CancellationToken;
        await using var host = Host();
        using var client = host.CreateClient();

        using var response = await client.GetAsync("/t/nope/customers", cancel);

        await AssertMissingTenantAsync(response, "nope", cancel);
    }

    /// <summary>
    /// A key matches a tenant's only exactly: the database's collation ignores case and trailing spaces, the route does
    /// not, so another spelling of a tenant's key answers 404 as an unknown key does.
    /// </summary>
    [Theory]
    [InlineData("TENANT-A")]
    [InlineData("Tenant-A")]
    [InlineData("tenant-a ")]
    public async Task TenantKeyMatchesOnlyExactly(string key)
    {
        var cancel = TestContext.Current.CancellationToken;
        await using var host = Host();
        using var client = host.CreateClient();

        using var response = await client.GetAsync($"/t/{Uri.EscapeDataString(key)}/customers", cancel);

        await AssertMissingTenantAsync(response, key, cancel);
    }

    private static Task AssertMissingTenantAsync(HttpResponseMessage response, string key, CancellationToken cancel) =>
        MissingRecordProblem.AssertAsync(response, $"No Tenant has the key {key}.", cancel);

    private SeededHost Host() => new(sql.Seeded.ConnectionString);
}
