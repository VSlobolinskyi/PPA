using System.Net;
using System.Text.Json;
using FluentValidation.Results;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using PpaSettlement.Api.Features.Health;
using PpaSettlement.Api.Infrastructure.Pipeline;
using PpaSettlement.Api.Infrastructure.Telemetry;
using PpaSettlement.Data;
using PpaSettlement.Testing;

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

    /// <summary>Two validators failing on different fields: each field's message is answered once.</summary>
    [Fact]
    public async Task EachFailureIsAnsweredOnce()
    {
        await using var host = new ApiHost();
        using var client = host.CreateClient();

        using var response = await client.GetAsync("/test-only/pair", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        using var body = await ReadJsonAsync(response);
        var errors = body.RootElement.GetProperty("errors");
        Assert.Equal(["name", "site"], errors.EnumerateObject().Select(e => e.Name).Order().ToArray());
        Assert.Equal(1, errors.GetProperty("name").GetArrayLength());
        Assert.Equal(1, errors.GetProperty("site").GetArrayLength());
    }

    /// <summary>
    /// Input that fails to bind answers the same 400 as input that fails validation: the same <c>type</c> and
    /// <c>title</c>, and a <c>traceId</c>.
    /// </summary>
    [Fact]
    public async Task UnboundInputIsProblemDetails()
    {
        await using var host = new ApiHost();
        using var client = host.CreateClient();
        var cancel = TestContext.Current.CancellationToken;

        using var response = await client.GetAsync("/test-only/records/not-a-guid", cancel);
        using var invalid = await client.GetAsync("/test-only/probe", cancel);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(ProblemJson, response.Content.Headers.ContentType?.MediaType);
        using var body = await ReadJsonAsync(response);
        var errors = body.RootElement.GetProperty("errors");
        Assert.Contains(errors.EnumerateObject(), e => string.Equals(e.Name, "id", StringComparison.OrdinalIgnoreCase));

        using var pipeline = await ReadJsonAsync(invalid);
        foreach (var field in new[] { "type", "title" })
        {
            Assert.Equal(pipeline.RootElement.GetProperty(field).GetString(), body.RootElement.GetProperty(field).GetString());
        }
        Assert.Equal(400, body.RootElement.GetProperty("status").GetInt32());
        Assert.False(string.IsNullOrEmpty(body.RootElement.GetProperty("traceId").GetString()));
        Assert.False(string.IsNullOrEmpty(pipeline.RootElement.GetProperty("traceId").GetString()));
    }

    /// <summary>A failure that names no field is listed under the empty key, not an exception of its own.</summary>
    [Fact]
    public void FailureWithoutFieldHasEmptyKey()
    {
        var errors = ProblemResponses.Errors([new ValidationFailure(null!, "The request is not valid.")]);

        Assert.Equal(["The request is not valid."], errors[""]);
    }

    /// <summary>A request the server refuses as malformed keeps its own status, as problem details, and is no error.</summary>
    [Fact]
    public async Task MalformedRequestKeepsItsStatus()
    {
        await using var host = new ApiHost();
        using var client = host.CreateClient();

        using var response = await client.GetAsync("/test-only/malformed", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, response.StatusCode);
        Assert.Equal(ProblemJson, response.Content.Headers.ContentType?.MediaType);
        using var body = await ReadJsonAsync(response);
        Assert.Equal(413, body.RootElement.GetProperty("status").GetInt32());
        Assert.DoesNotContain(host.Log.Entries, e => e.Level >= LogLevel.Error);
    }

    /// <summary>A request the client aborted gets no body, and nothing is logged as an error.</summary>
    [Fact]
    public async Task AbortedRequestIsNoError()
    {
        var log = new LogRecorder();
        using var loggers = new LoggerFactory([log]);
        var handler = new ProblemExceptionHandler(loggers.CreateLogger<ProblemExceptionHandler>());
        await using var services = new ServiceCollection().AddLogging().AddProblemDetails().BuildServiceProvider();
        using var aborted = new CancellationTokenSource();
        await aborted.CancelAsync();
        var httpContext = new DefaultHttpContext { RequestAborted = aborted.Token, RequestServices = services };
        using var responseBody = new MemoryStream();
        httpContext.Response.Body = responseBody;

        var handled = await handler.TryHandleAsync(
            httpContext, new OperationCanceledException(aborted.Token), TestContext.Current.CancellationToken);

        Assert.True(handled);
        // No response at all: the status a new context starts with, and no body.
        Assert.Equal(StatusCodes.Status200OK, httpContext.Response.StatusCode);
        Assert.Equal(0, responseBody.Length);
        Assert.DoesNotContain(log.Entries, e => e.Level >= LogLevel.Error);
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
        Assert.Equal(MissingRecordProblem.Type, body.RootElement.GetProperty("type").GetString());
        Assert.Equal(MissingRecordProblem.Title, body.RootElement.GetProperty("title").GetString());
        Assert.Equal($"No Invoice has the id {id}.", body.RootElement.GetProperty("detail").GetString());
    }

    /// <summary>
    /// A <c>{key}</c> outside <c>/t/{key}/</c> is an ordinary parameter: the route answers with no tenant resolved and
    /// no database context made, so only a tenant route reads the tenants.
    /// </summary>
    [Fact]
    public async Task KeyOutsideTenantRouteResolvesNoTenant()
    {
        await using var host = new ApiHost();
        using var client = host.CreateClient();

        using var response = await client.GetAsync("/lookup/tenant-a", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var body = await ReadJsonAsync(response);
        Assert.Equal("tenant-a", body.RootElement.GetProperty("name").GetString());
        Assert.Equal(0, host.ContextsResolved);
    }

    /// <summary>
    /// <c>/health</c> answers 200 with the database on a host that cannot exist, and the host resolves no database
    /// context to answer it (SPEC.md rule R4: <c>/health</c> reads no database or other service).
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

    /// <summary>
    /// <c>/health</c> names the commit the image was built from, read from configuration (the image's
    /// <c>Build__Commit</c>), so a deployment can wait for the new image to answer; a host given none names none.
    /// </summary>
    [Fact]
    public async Task HealthNamesTheBuildCommit()
    {
        var cancel = TestContext.Current.CancellationToken;
        const string commit = "0123456789abcdef0123456789abcdef01234567";
        await using var host = new ApiHost();
        await using var built = host.WithWebHostBuilder(builder => builder.UseSetting(HealthResponseWriter.CommitKey, commit));

        using (var client = built.CreateClient())
        using (var response = await client.GetAsync("/health", cancel))
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            using var body = await ReadJsonAsync(response);
            Assert.Equal("healthy", body.RootElement.GetProperty("status").GetString());
            Assert.Equal(commit, body.RootElement.GetProperty("commit").GetString());
        }

        using (var client = host.CreateClient())
        using (var response = await client.GetAsync("/health", cancel))
        {
            using var body = await ReadJsonAsync(response);
            Assert.False(
                body.RootElement.TryGetProperty("commit", out var none) && none.ValueKind != JsonValueKind.Null,
                "a host given no commit names one: " + body.RootElement);
        }
    }

    /// <summary>
    /// Every health check the host registers is built and run, and none takes a database context: <c>/health</c> is a
    /// liveness check of the host alone (SPEC.md rule R4), so App Service's check a minute never wakes the database.
    /// </summary>
    [Fact]
    public async Task HealthChecksTakeNoDatabaseContext()
    {
        var cancel = TestContext.Current.CancellationToken;
        await using var host = new ApiHost();
        var registrations = host.Services.GetRequiredService<IOptions<HealthCheckServiceOptions>>().Value.Registrations;
        Assert.NotEmpty(registrations);

        var took = new List<string>();
        foreach (var registration in registrations)
        {
            var before = host.ContextsResolved;
            using (var scope = host.Services.CreateScope())
            {
                var check = registration.Factory(scope.ServiceProvider);
                await check.CheckHealthAsync(new HealthCheckContext { Registration = registration }, cancel);
            }
            if (host.ContextsResolved != before)
            {
                took.Add(registration.Name);
            }
        }

        Assert.True(took.Count == 0, "health checks that take the database context: " + string.Join(", ", took));
    }

    /// <summary><c>/health</c> answers 200 on a host given no connection string at all.</summary>
    [Fact]
    public async Task HealthAnswersWithNoConnectionString()
    {
        await using var factory = new WebApplicationFactory<Program>();
        // Both set to empty, so neither a database nor a telemetry connection string in the shell's environment
        // reaches this host.
        await using var host = factory.WithWebHostBuilder(builder => builder
            .UseSetting($"ConnectionStrings:{Program.ConnectionStringName}", "")
            .UseSetting(TelemetryRegistration.ConnectionStringKey, ""));
        using var client = host.CreateClient();

        using var response = await client.GetAsync("/health", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(string.IsNullOrEmpty(
            host.Services.GetRequiredService<IConfiguration>().GetConnectionString(Program.ConnectionStringName)));
        using var body = await ReadJsonAsync(response);
        Assert.Equal("healthy", body.RootElement.GetProperty("status").GetString());
    }

    private static async Task<JsonDocument> ReadJsonAsync(HttpResponseMessage response) =>
        JsonDocument.Parse(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
}
