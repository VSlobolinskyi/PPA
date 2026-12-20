using System.Net;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using PpaSettlement.Api.Features.Robots;
using PpaSettlement.Api.Infrastructure.Pipeline;
using PpaSettlement.Api.Infrastructure.Telemetry;

namespace PpaSettlement.Tests.Api;

/// <summary>
/// Rule R4 on the host alone, with no database it can reach: every response carries <c>X-Robots-Tag: noindex</c>,
/// whoever answers it, and <c>/robots.txt</c> disallows everything without a database context.
/// </summary>
[Trait("Kind", "unit")]
public sealed class NoIndexTests
{
    /// <summary>
    /// A 200 (<c>/health</c>), the framework's own 404 for an unknown path and 405 for a wrong method, a 400 for invalid
    /// input, a 404 for a missing record and a 500 for an unexpected exception: each carries the header once, with the
    /// value <c>noindex</c>.
    /// </summary>
    [Theory]
    [InlineData("GET", "/health", HttpStatusCode.OK)]
    [InlineData("GET", "/no-such-path", HttpStatusCode.NotFound)]
    [InlineData("POST", "/health", HttpStatusCode.MethodNotAllowed)]
    [InlineData("GET", "/test-only/probe", HttpStatusCode.BadRequest)]
    [InlineData("GET", "/test-only/records/0b7c51d2-3f8e-4a61-9d2c-5e4f6a7b8c9d", HttpStatusCode.NotFound)]
    [InlineData("GET", "/test-only/fail", HttpStatusCode.InternalServerError)]
    public async Task EveryAnswerCarriesNoindex(string method, string path, HttpStatusCode status)
    {
        await using var host = new ApiHost();
        using var client = host.CreateClient();

        using var request = new HttpRequestMessage(new HttpMethod(method), path);
        using var response = await client.SendAsync(request, TestContext.Current.CancellationToken);

        Assert.Equal(status, response.StatusCode);
        Assert.True(response.Headers.TryGetValues(NoIndex.HeaderName, out var values), $"{method} {path}: no {NoIndex.HeaderName}");
        Assert.Equal([NoIndex.HeaderValue], values);
    }

    /// <summary>
    /// <c>/robots.txt</c> answers 200, <c>text/plain</c>, <c>User-agent: *</c> and <c>Disallow: /</c>, with the
    /// noindex header, and the host resolves no database context to answer it.
    /// </summary>
    [Fact]
    public async Task RobotsTxtDisallowsEverything()
    {
        await using var host = new ApiHost();
        using var client = host.CreateClient();

        using var response = await client.GetAsync(RobotsTxtEndpoint.Path, TestContext.Current.CancellationToken);

        await AssertRobotsTxtAsync(response);
        Assert.Equal(0, host.ContextsResolved);
    }

    /// <summary><c>/robots.txt</c> answers the same on a host given no connection string at all.</summary>
    [Fact]
    public async Task RobotsTxtAnswersWithNoDatabaseConfigured()
    {
        await using var factory = new WebApplicationFactory<Program>();
        // Both set to empty, so neither a database nor a telemetry connection string in the shell's environment
        // reaches this host.
        await using var host = factory.WithWebHostBuilder(builder => builder
            .UseSetting($"ConnectionStrings:{Program.ConnectionStringName}", "")
            .UseSetting(TelemetryRegistration.ConnectionStringKey, ""));
        using var client = host.CreateClient();

        using var response = await client.GetAsync(RobotsTxtEndpoint.Path, TestContext.Current.CancellationToken);

        await AssertRobotsTxtAsync(response);
    }

    private static async Task AssertRobotsTxtAsync(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("text/plain", response.Content.Headers.ContentType?.MediaType);
        var lines = (await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken))
            .Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(["User-agent: *", "Disallow: /"], lines);
        Assert.True(response.Headers.TryGetValues(NoIndex.HeaderName, out var values), $"no {NoIndex.HeaderName}");
        Assert.Equal([NoIndex.HeaderValue], values);
    }
}
