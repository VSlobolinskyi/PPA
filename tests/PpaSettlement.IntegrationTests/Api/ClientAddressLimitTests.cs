using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Primitives;
using PpaSettlement.Api.Features.Health;
using PpaSettlement.Api.Features.Robots;
using PpaSettlement.Api.Infrastructure.Pipeline;
using PpaSettlement.IntegrationTests.Fixtures;

namespace PpaSettlement.IntegrationTests.Api;

/// <summary>
/// Rule R5 on a seeded database: each client address may send the data routes 30 requests in a window of 60 seconds,
/// and past that a data route answers 429 before the database is read. A request is sent through the test server
/// with its connection's address set on the request's context, as Kestrel sets it from the socket: a test host's
/// request otherwise has none, and every such request shares the one count of requests with no address. Each test has
/// a host of its own, so its counts start at zero; the addresses are from the documentation ranges (RFC 5737, RFC
/// 3849), and the front end's from the private ranges R5 trusts.
/// </summary>
[Trait("Kind", "integration")]
[Collection(SqlServerCollection.Name)]
public sealed class ClientAddressLimitTests(SqlServerFixture sql)
{
    private const string Customers = "/t/tenant-a/customers";
    private const string FrontEnd = "10.0.0.4";

    /// <summary>The four data routes; past the limit the answer is 429 whatever the id, so any id serves.</summary>
    private static readonly string[] DataRoutes =
    [
        Customers,
        $"/t/tenant-a/runs/{Guid.NewGuid()}",
        $"/t/tenant-a/invoices/{Guid.NewGuid()}",
        $"/t/tenant-a/customers/{Guid.NewGuid()}/invoices",
    ];

    /// <summary>
    /// One address past the limit gets, on each of the four data routes, 429 with <c>Retry-After: 60</c>,
    /// <c>X-Robots-Tag: noindex</c> and a problem-details body naming no exception and no server; and the refusals
    /// open no database connection and send no command.
    /// </summary>
    [Fact]
    public async Task DataRoutesAnswer429PastTheLimit()
    {
        var cancel = TestContext.Current.CancellationToken;
        await using var database = await TestDatabase.SeededAsync(sql, "limit-429", cancel);
        var activity = new DatabaseActivity();
        await using var factory = new WebApplicationFactory<Program>();
        await using var host = activity.Host(factory, database);

        await SpendTheLimitAsync(host, Customers, "203.0.113.10", cancel);
        var connections = activity.ConnectionsOpened;
        var commands = activity.CommandsSent;
        var server = new SqlConnectionStringBuilder(database.ConnectionString).DataSource;

        foreach (var route in DataRoutes)
        {
            var refused = await SendAsync(host, route, "203.0.113.10", cancel: cancel);

            Assert.Equal(StatusCodes.Status429TooManyRequests, refused.Response.StatusCode);
            Assert.Equal(ClientAddressLimit.RetryAfterSeconds, refused.Response.Headers.RetryAfter.ToString());
            Assert.Equal("60", refused.Response.Headers.RetryAfter.ToString());
            Assert.Equal(NoIndex.HeaderValue, refused.Response.Headers[NoIndex.HeaderName].ToString());
            Assert.Equal("application/problem+json", refused.Response.ContentType);
            var body = await new StreamReader(refused.Response.Body).ReadToEndAsync(cancel);
            using var problem = JsonDocument.Parse(body);
            Assert.Equal(429, problem.RootElement.GetProperty("status").GetInt32());
            Assert.Equal(ClientAddressLimit.Title, problem.RootElement.GetProperty("title").GetString());
            Assert.Equal(ClientAddressLimit.Detail, problem.RootElement.GetProperty("detail").GetString());
            Assert.DoesNotContain("Exception", body, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(server, body, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(database.Name, body, StringComparison.OrdinalIgnoreCase);
        }

        Assert.Equal(connections, activity.ConnectionsOpened);
        Assert.Equal(commands, activity.CommandsSent);
    }

    /// <summary>A second address is still answered 200 while the first is limited.</summary>
    [Fact]
    public async Task EachClientIpHasItsOwnLimit()
    {
        var cancel = TestContext.Current.CancellationToken;
        await using var database = await TestDatabase.SeededAsync(sql, "limit-own", cancel);
        await using var factory = new WebApplicationFactory<Program>();
        await using var host = new DatabaseActivity().Host(factory, database);

        await SpendTheLimitAsync(host, Customers, "203.0.113.20", cancel);
        Assert.Equal(StatusCodes.Status429TooManyRequests, (await SendAsync(host, Customers, "203.0.113.20", cancel: cancel)).Response.StatusCode);

        Assert.Equal(StatusCodes.Status200OK, (await SendAsync(host, Customers, "203.0.113.21", cancel: cancel)).Response.StatusCode);
    }

    /// <summary>
    /// Through the front end, a caller that writes its own <c>X-Forwarded-For</c> entries ahead of the one the front end
    /// appended, a different one on every request, is still limited by the appended one; another caller through the
    /// same front end keeps its own count.
    /// </summary>
    [Fact]
    public async Task ClientWrittenForwardedForDoesNotChooseThePartition()
    {
        var cancel = TestContext.Current.CancellationToken;
        await using var database = await TestDatabase.SeededAsync(sql, "limit-forged", cancel);
        await using var factory = new WebApplicationFactory<Program>();
        await using var host = new DatabaseActivity().Host(factory, database);

        for (var i = 0; i < ClientAddressLimit.PermitLimit; i++)
        {
            var admitted = await SendAsync(host, Customers, FrontEnd, $"192.0.2.{i + 1}, 198.51.100.7", cancel);
            Assert.Equal(StatusCodes.Status200OK, admitted.Response.StatusCode);
        }

        var forged = await SendAsync(host, Customers, FrontEnd, "192.0.2.200, 198.51.100.7", cancel);
        Assert.Equal(StatusCodes.Status429TooManyRequests, forged.Response.StatusCode);
        var other = await SendAsync(host, Customers, FrontEnd, "192.0.2.201, 198.51.100.8", cancel);
        Assert.Equal(StatusCodes.Status200OK, other.Response.StatusCode);
    }

    /// <summary>
    /// <c>/health</c> and <c>/robots.txt</c> answer 200 past the data routes' limit, and do not count: an address that
    /// sends them more than the limit first still has its 30 data requests.
    /// </summary>
    [Fact]
    public async Task HealthIsNotRateLimited()
    {
        var cancel = TestContext.Current.CancellationToken;
        await using var database = await TestDatabase.SeededAsync(sql, "limit-health", cancel);
        await using var factory = new WebApplicationFactory<Program>();
        await using var host = new DatabaseActivity().Host(factory, database);

        await SpendTheLimitAsync(host, Customers, "203.0.113.30", cancel);
        for (var i = 0; i < ClientAddressLimit.PermitLimit + 5; i++)
        {
            Assert.Equal(StatusCodes.Status200OK, (await SendAsync(host, HostHealth.Path, "203.0.113.30", cancel: cancel)).Response.StatusCode);
            Assert.Equal(StatusCodes.Status200OK, (await SendAsync(host, RobotsTxtEndpoint.Path, "203.0.113.30", cancel: cancel)).Response.StatusCode);
            Assert.Equal(StatusCodes.Status200OK, (await SendAsync(host, HostHealth.Path, "203.0.113.31", cancel: cancel)).Response.StatusCode);
            Assert.Equal(StatusCodes.Status200OK, (await SendAsync(host, RobotsTxtEndpoint.Path, "203.0.113.31", cancel: cancel)).Response.StatusCode);
        }

        await SpendTheLimitAsync(host, Customers, "203.0.113.31", cancel);
    }

    /// <summary>
    /// Requests with no address share one count, whatever <c>X-Forwarded-For</c> they carry: each of them writes a
    /// different entry, and the one after the limit is refused; a request with an address keeps its own count.
    /// </summary>
    [Fact]
    public async Task RequestsWithNoAddressShareOneCount()
    {
        var cancel = TestContext.Current.CancellationToken;
        await using var database = await TestDatabase.SeededAsync(sql, "limit-none", cancel);
        await using var factory = new WebApplicationFactory<Program>();
        await using var host = new DatabaseActivity().Host(factory, database);

        for (var i = 0; i < ClientAddressLimit.PermitLimit; i++)
        {
            var admitted = await SendAsync(host, Customers, peer: null, $"198.51.100.{i + 1}", cancel);
            Assert.Equal(StatusCodes.Status200OK, admitted.Response.StatusCode);
        }

        Assert.Equal(StatusCodes.Status429TooManyRequests, (await SendAsync(host, Customers, peer: null, "198.51.100.99", cancel)).Response.StatusCode);
        Assert.Equal(StatusCodes.Status429TooManyRequests, (await SendAsync(host, Customers, peer: null, cancel: cancel)).Response.StatusCode);
        Assert.Equal(StatusCodes.Status200OK, (await SendAsync(host, Customers, "198.51.100.99", cancel: cancel)).Response.StatusCode);
    }

    /// <summary>
    /// The front end is trusted in both forms its address arrives in: a client counted through a front end whose
    /// address is IPv4-mapped IPv6 is the same client through one whose address is IPv4, in another of the three ranges.
    /// </summary>
    [Fact]
    public async Task FrontEndIsTrustedInEitherForm()
    {
        var cancel = TestContext.Current.CancellationToken;
        await using var database = await TestDatabase.SeededAsync(sql, "limit-mapped", cancel);
        await using var factory = new WebApplicationFactory<Program>();
        await using var host = new DatabaseActivity().Host(factory, database);

        for (var i = 0; i < ClientAddressLimit.PermitLimit; i++)
        {
            var admitted = await SendAsync(host, Customers, "::ffff:172.16.0.5", "198.51.100.50", cancel);
            Assert.Equal(StatusCodes.Status200OK, admitted.Response.StatusCode);
        }

        Assert.Equal(StatusCodes.Status429TooManyRequests, (await SendAsync(host, Customers, "192.168.1.1", "198.51.100.50", cancel)).Response.StatusCode);
        Assert.Equal(StatusCodes.Status429TooManyRequests, (await SendAsync(host, Customers, "::ffff:198.51.100.50", cancel: cancel)).Response.StatusCode);
        Assert.Equal(StatusCodes.Status200OK, (await SendAsync(host, Customers, "::ffff:172.16.0.5", cancel: cancel)).Response.StatusCode);
    }

    /// <summary>
    /// The rightmost entry's port is dropped, for IPv4 and for bracketed IPv6: requests from one client, each through a
    /// different port, share its count, as do the entry with and without its port.
    /// </summary>
    [Fact]
    public async Task RightmostEntryIsCountedWithoutItsPort()
    {
        var cancel = TestContext.Current.CancellationToken;
        await using var database = await TestDatabase.SeededAsync(sql, "limit-port", cancel);
        await using var factory = new WebApplicationFactory<Program>();
        await using var host = new DatabaseActivity().Host(factory, database);

        for (var i = 0; i < ClientAddressLimit.PermitLimit; i++)
        {
            Assert.Equal(StatusCodes.Status200OK, (await SendAsync(host, Customers, FrontEnd, $"198.51.100.60:{40000 + i}", cancel)).Response.StatusCode);
            Assert.Equal(StatusCodes.Status200OK, (await SendAsync(host, Customers, FrontEnd, $"[2001:db8::60]:{40000 + i}", cancel)).Response.StatusCode);
        }

        Assert.Equal(StatusCodes.Status429TooManyRequests, (await SendAsync(host, Customers, FrontEnd, "198.51.100.60", cancel)).Response.StatusCode);
        Assert.Equal(StatusCodes.Status429TooManyRequests, (await SendAsync(host, Customers, FrontEnd, "2001:db8::60", cancel)).Response.StatusCode);
    }

    /// <summary>
    /// From the front end, a request whose rightmost entry is not an address, or is empty, or that carries no header,
    /// is counted under the front end's own address, never under an entry to the left of the rightmost; that entry's
    /// address keeps its own count.
    /// </summary>
    [Fact]
    public async Task MissingOrMalformedRightmostEntryCountsUnderTheConnection()
    {
        var cancel = TestContext.Current.CancellationToken;
        await using var database = await TestDatabase.SeededAsync(sql, "limit-malformed", cancel);
        await using var factory = new WebApplicationFactory<Program>();
        await using var host = new DatabaseActivity().Host(factory, database);

        StringValues[] headers = ["198.51.100.70, not-an-address", "198.51.100.70, ", "198.51.100.70,", default];
        for (var i = 0; i < ClientAddressLimit.PermitLimit; i++)
        {
            var admitted = await SendAsync(host, Customers, FrontEnd, headers[i % headers.Length], cancel);
            Assert.Equal(StatusCodes.Status200OK, admitted.Response.StatusCode);
        }

        Assert.Equal(StatusCodes.Status429TooManyRequests, (await SendAsync(host, Customers, FrontEnd, cancel: cancel)).Response.StatusCode);
        Assert.Equal(StatusCodes.Status200OK, (await SendAsync(host, Customers, "192.168.0.9", "198.51.100.70", cancel)).Response.StatusCode);
    }

    /// <summary>
    /// A header sent on more than one line is one list, its rightmost entry the last line's last: the client is
    /// counted under it, whatever the earlier lines say.
    /// </summary>
    [Fact]
    public async Task HeaderOnSeveralLinesIsReadAsOneList()
    {
        var cancel = TestContext.Current.CancellationToken;
        await using var database = await TestDatabase.SeededAsync(sql, "limit-lines", cancel);
        await using var factory = new WebApplicationFactory<Program>();
        await using var host = new DatabaseActivity().Host(factory, database);

        for (var i = 0; i < ClientAddressLimit.PermitLimit; i++)
        {
            var lines = new StringValues([$"192.0.2.{i + 1}", "198.51.100.80"]);
            Assert.Equal(StatusCodes.Status200OK, (await SendAsync(host, Customers, FrontEnd, lines, cancel)).Response.StatusCode);
        }

        Assert.Equal(StatusCodes.Status429TooManyRequests, (await SendAsync(host, Customers, FrontEnd, "198.51.100.80", cancel)).Response.StatusCode);
        Assert.Equal(StatusCodes.Status200OK, (await SendAsync(host, Customers, FrontEnd, "192.0.2.1", cancel)).Response.StatusCode);
    }

    /// <summary>
    /// A loopback peer, which ASP.NET Core trusts by default, is a peer like any other outside the three ranges: its
    /// requests, in either loopback form, are counted under its own address, whatever entry each writes.
    /// </summary>
    [Fact]
    public async Task LoopbackPeerIsCountedUnderItsOwnAddress()
    {
        var cancel = TestContext.Current.CancellationToken;
        await using var database = await TestDatabase.SeededAsync(sql, "limit-loopback", cancel);
        await using var factory = new WebApplicationFactory<Program>();
        await using var host = new DatabaseActivity().Host(factory, database);

        foreach (var peer in new[] { "127.0.0.1", "::1" })
        {
            for (var i = 0; i < ClientAddressLimit.PermitLimit; i++)
            {
                var admitted = await SendAsync(host, Customers, peer, $"198.51.100.{i + 1}", cancel);
                Assert.Equal(StatusCodes.Status200OK, admitted.Response.StatusCode);
            }

            Assert.Equal(StatusCodes.Status429TooManyRequests, (await SendAsync(host, Customers, peer, "198.51.100.99", cancel)).Response.StatusCode);
        }
    }

    /// <summary>Sends the limit's 30 data requests from <paramref name="peer"/>, each answered 200.</summary>
    private static async Task SpendTheLimitAsync(
        WebApplicationFactory<Program> host, string path, string peer, CancellationToken cancel)
    {
        for (var i = 0; i < ClientAddressLimit.PermitLimit; i++)
        {
            var admitted = await SendAsync(host, path, peer, cancel: cancel);
            Assert.Equal(StatusCodes.Status200OK, admitted.Response.StatusCode);
        }
    }

    /// <summary>
    /// A GET of <paramref name="path"/> whose connection comes from <paramref name="peer"/> (none when null), carrying
    /// <paramref name="forwardedFor"/> as its <c>X-Forwarded-For</c> lines when given.
    /// </summary>
    private static Task<HttpContext> SendAsync(
        WebApplicationFactory<Program> host, string path, string? peer, StringValues forwardedFor = default,
        CancellationToken cancel = default) =>
        host.Server.SendAsync(context =>
        {
            context.Request.Method = HttpMethods.Get;
            context.Request.Path = path;
            context.Connection.RemoteIpAddress = peer is null ? null : IPAddress.Parse(peer);
            if (forwardedFor.Count > 0)
            {
                context.Request.Headers["X-Forwarded-For"] = forwardedFor;
            }
        }, cancel);
}
