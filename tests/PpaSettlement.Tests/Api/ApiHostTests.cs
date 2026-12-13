using System.Net;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using PpaSettlement.Data;

namespace PpaSettlement.Tests.Api;

/// <summary>
/// The API host's one path: a route sends a MediatR request, one pipeline behaviour validates it, and every failure
/// answers problem details. In memory, with no database reachable (SPEC.md section 2, "The public deployment").
/// </summary>
[Trait("Kind", "unit")]
public sealed class ApiHostTests
{
    private const string ProblemJson = "application/problem+json";

    [Fact]
    public async Task InvalidInputIsProblemDetails()
    {
        await using var host = new ApiHost();
        using var client = host.CreateClient();

        using var response = await client.GetAsync("/test-only/probe", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(ProblemJson, response.Content.Headers.ContentType?.MediaType);
        using var body = await ReadJsonAsync(response);
        Assert.Equal(400, body.RootElement.GetProperty("status").GetInt32());
        // The field as the client sends it: request fields are named in camel case on the wire.
        var errors = body.RootElement.GetProperty("errors");
        Assert.True(errors.TryGetProperty("name", out var nameErrors), "no error names the field: " + errors);
        Assert.NotEqual(0, nameErrors.GetArrayLength());
        Assert.Equal(0, host.ProbeHandler.Runs);
    }

    /// <summary>
    /// The pipeline behaviour is the only place a request is validated: a valid request runs its validator once, then
    /// its handler; an invalid one runs its validator once and never its handler.
    /// </summary>
    [Fact]
    public async Task ValidationRunsOnceInThePipeline()
    {
        await using var host = new ApiHost();
        using var client = host.CreateClient();
        var cancel = TestContext.Current.CancellationToken;

        using var valid = await client.GetAsync("/test-only/probe?name=site-01", cancel);

        Assert.Equal(HttpStatusCode.OK, valid.StatusCode);
        Assert.Equal(1, host.ProbeValidator.Runs);
        Assert.Equal(1, host.ProbeHandler.Runs);

        using var invalid = await client.GetAsync("/test-only/probe", cancel);

        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        Assert.Equal(2, host.ProbeValidator.Runs);
        Assert.Equal(1, host.ProbeHandler.Runs);
    }

    [Fact]
    public async Task UnboundInputIsProblemDetails()
    {
        await using var host = new ApiHost();
        using var client = host.CreateClient();

        using var response = await client.GetAsync("/test-only/records/not-a-guid", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(ProblemJson, response.Content.Headers.ContentType?.MediaType);
        using var body = await ReadJsonAsync(response);
        var errors = body.RootElement.GetProperty("errors");
        Assert.Contains(errors.EnumerateObject(), e => string.Equals(e.Name, "id", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task MissingRouteIsProblemDetails()
    {
        await using var host = new ApiHost();
        using var client = host.CreateClient();

        using var response = await client.GetAsync("/nope", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal(ProblemJson, response.Content.Headers.ContentType?.MediaType);
        using var body = await ReadJsonAsync(response);
        Assert.Equal(404, body.RootElement.GetProperty("status").GetInt32());
    }

    [Fact]
    public async Task MissingRecordIsProblemDetails()
    {
        await using var host = new ApiHost();
        using var client = host.CreateClient();
        var id = new Guid("0b7c51d2-3f8e-4a61-9d2c-5e4f6a7b8c9d");

        using var response = await client.GetAsync($"/test-only/records/{id}", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal(ProblemJson, response.Content.Headers.ContentType?.MediaType);
        using var body = await ReadJsonAsync(response);
        Assert.Equal(404, body.RootElement.GetProperty("status").GetInt32());
        Assert.Contains(id.ToString(), body.RootElement.GetProperty("detail").GetString());
    }

    /// <summary>
    /// <c>/health</c> answers 200 with the database on a host that cannot exist, and the host resolves no database
    /// context to answer it (D29: only the data routes touch the database).
    /// </summary>
    [Fact]
    public async Task HealthNeverTouchesTheDatabase()
    {
        await using var host = new ApiHost();
        using var client = host.CreateClient();

        using var response = await client.GetAsync("/health", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var body = await ReadJsonAsync(response);
        Assert.Equal("healthy", body.RootElement.GetProperty("status").GetString());
        Assert.Equal(0, host.ContextsResolved);

        // The count is live: resolving a context afterwards is counted.
        using (var scope = host.Services.CreateScope())
        {
            scope.ServiceProvider.GetRequiredService<SettlementDbContext>();
        }
        Assert.Equal(1, host.ContextsResolved);
    }

    private static async Task<JsonDocument> ReadJsonAsync(HttpResponseMessage response) =>
        JsonDocument.Parse(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
}
