using System.Net;
using Microsoft.AspNetCore.Mvc.Testing;
using PpaSettlement.Api.Features.Robots;
using PpaSettlement.Api.Infrastructure.Pipeline;
using PpaSettlement.IntegrationTests.Fixtures;

namespace PpaSettlement.IntegrationTests.Api;

/// <summary>
/// Rule R4 with a database the host can reach, seeded, so that a route that touched it would show in the counts: only
/// the data routes under <c>/t/{key}/</c> reach the database, and every response carries <c>X-Robots-Tag: noindex</c>.
/// </summary>
[Trait("Kind", "integration")]
[Collection(SqlServerCollection.Name)]
public sealed class HostOnlyRoutesTests(SqlServerFixture sql)
{
    /// <summary>
    /// <c>/robots.txt</c> answers its two lines and <c>GET /anything</c> answers 404, and neither opens a database
    /// connection nor sends a command, on a host whose database is up and seeded; <c>/health</c> neither.
    /// </summary>
    [Fact]
    public async Task RobotsTxtAndUnknownPathReadNoDatabase()
    {
        var cancel = TestContext.Current.CancellationToken;
        await using var database = await TestDatabase.SeededAsync(sql, "robots", cancel);
        var activity = new DatabaseActivity();
        await using var factory = new WebApplicationFactory<Program>();
        await using var host = activity.Host(factory, database);
        using var client = host.CreateClient();

        using (var robots = await client.GetAsync(RobotsTxtEndpoint.Path, cancel))
        {
            Assert.Equal(HttpStatusCode.OK, robots.StatusCode);
            Assert.Equal("text/plain", robots.Content.Headers.ContentType?.MediaType);
            Assert.Equal(RobotsTxtEndpoint.Body, await robots.Content.ReadAsStringAsync(cancel));
        }
        using (var anything = await client.GetAsync("/anything", cancel))
        {
            Assert.Equal(HttpStatusCode.NotFound, anything.StatusCode);
        }
        using (var health = await client.GetAsync("/health", cancel))
        {
            Assert.Equal(HttpStatusCode.OK, health.StatusCode);
        }

        Assert.Equal(0, activity.ConnectionsOpened);
        Assert.Equal(0, activity.CommandsSent);

        // The counts are live: a data route does open a connection.
        using (var customers = await client.GetAsync("/t/tenant-a/customers", cancel))
        {
            Assert.Equal(HttpStatusCode.OK, customers.StatusCode);
        }
        Assert.NotEqual(0, activity.ConnectionsOpened);
    }

    /// <summary>
    /// Every response carries <c>X-Robots-Tag: noindex</c> on a host with its database: a data route's 200, a 404 for
    /// a key no tenant has, a 404 for an unknown path, a 405 for a wrong method, <c>/health</c> and
    /// <c>/robots.txt</c>.
    /// </summary>
    [Fact]
    public async Task EveryResponseIsNoindex()
    {
        var cancel = TestContext.Current.CancellationToken;
        await using var database = await TestDatabase.SeededAsync(sql, "noindex", cancel);
        var activity = new DatabaseActivity();
        await using var factory = new WebApplicationFactory<Program>();
        await using var host = activity.Host(factory, database);
        using var client = host.CreateClient();

        (string Method, string Path, HttpStatusCode Status)[] answers =
        [
            ("GET", "/t/tenant-a/customers", HttpStatusCode.OK),
            ("GET", "/t/no-such-tenant/customers", HttpStatusCode.NotFound),
            ("GET", "/anything", HttpStatusCode.NotFound),
            ("DELETE", "/t/tenant-a/customers", HttpStatusCode.MethodNotAllowed),
            ("GET", "/health", HttpStatusCode.OK),
            ("GET", RobotsTxtEndpoint.Path, HttpStatusCode.OK),
        ];
        var wrong = new List<string>();
        foreach (var (method, path, status) in answers)
        {
            using var request = new HttpRequestMessage(new HttpMethod(method), path);
            using var response = await client.SendAsync(request, cancel);
            var header = response.Headers.TryGetValues(NoIndex.HeaderName, out var values) ? string.Join(",", values) : "none";
            if (response.StatusCode != status || header != NoIndex.HeaderValue)
            {
                wrong.Add($"{method} {path}: {(int)response.StatusCode} with {NoIndex.HeaderName} {header}");
            }
        }
        Assert.True(wrong.Count == 0, string.Join("; ", wrong));
    }
}
