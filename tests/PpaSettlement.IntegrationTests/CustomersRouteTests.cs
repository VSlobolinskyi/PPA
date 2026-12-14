using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using PpaSettlement.Api.Customers;

namespace PpaSettlement.IntegrationTests;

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

    /// <summary>A key no tenant has answers 404 with a problem-details body, as a missing record does.</summary>
    [Fact]
    public async Task UnknownTenantKeyIsNotFound()
    {
        var cancel = TestContext.Current.CancellationToken;
        await using var host = Host();
        using var client = host.CreateClient();

        using var response = await client.GetAsync("/t/nope/customers", cancel);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancel));
        Assert.Equal(404, body.RootElement.GetProperty("status").GetInt32());
    }

    private SeededHost Host() => new(sql.Seeded.ConnectionString);

    /// <summary>The API in memory on the shared seeded database.</summary>
    private sealed class SeededHost(string connectionString) : WebApplicationFactory<Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder) =>
            builder.UseSetting($"ConnectionStrings:{Program.ConnectionStringName}", connectionString);
    }
}
