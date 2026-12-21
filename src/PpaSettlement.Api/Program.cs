using FastEndpoints;
using FluentValidation;
using Microsoft.Extensions.DependencyInjection.Extensions;
using PpaSettlement.Api.Features.Health;
using PpaSettlement.Api.Infrastructure.Pipeline;
using PpaSettlement.Api.Infrastructure.Telemetry;
using PpaSettlement.Api.Infrastructure.Tenancy;
using PpaSettlement.Api.Infrastructure.Vault;
using PpaSettlement.Data;
using PpaSettlement.Data.Resilience;

var builder = WebApplication.CreateBuilder(args);

// The database is named by configuration only (ConnectionStrings:Settlement), never in a committed file. Nothing
// connects until a handler that takes the context runs a query. While the free database wakes, each operation is
// retried within the request's budget (RetryPolicy.Api, rule R4).
builder.Services.TryAddSingleton(TimeProvider.System);
builder.Services.TryAddSingleton(RetryPolicy.Api);
builder.Services.AddDbContext<SettlementDbContext>((services, options) =>
    options.UseSettlementSqlServer(
        builder.Configuration.GetConnectionString(Program.ConnectionStringName),
        services.GetRequiredService<RetryPolicy>(),
        services.GetRequiredService<TimeProvider>()));

// The tenant comes from the route, /t/{key}/ (rule T1).
builder.Services.AddRouteTenancy();

builder.Services.AddMediatR(config =>
{
    config.RegisterServicesFromAssemblyContaining<Program>();
    config.AddOpenBehavior(typeof(ValidationBehavior<,>));
});
builder.Services.AddValidatorsFromAssemblyContaining<Program>();

// FastEndpoints runs no validator of its own: only its Validator<T> type would be, and none exists, and
// AbstractValidator<T> stays with the MediatR pipeline, the one place a request is validated.
builder.Services.AddFastEndpoints(options => options.IncludeAbstractValidators = false);

builder.Services.AddProblemDetails();
builder.Services.AddExceptionHandler<ProblemExceptionHandler>();

// /health: liveness only, never the database (rule R4).
builder.Services.AddHostHealth();

// Each client address limited on the data routes, the address read from App Service's front ends (rule R5).
builder.Services.AddClientAddressLimit();

// The data routes allow a cross-origin read from the page's origin alone, Cors:PageOrigin, and from none when it is
// unset (rule R6). The environment is passed because an http loopback origin is accepted in Development alone.
builder.Services.AddPageOriginCors(builder.Configuration, builder.Environment);

// Traces, metrics and logs to Application Insights, only when the platform sets its connection string.
builder.AddTelemetry();

// One line at start-up saying whether the vault's demonstration value resolved, never the value.
builder.Services.AddHostedService<VaultValueCheck>();

var app = builder.Build();

// First, so every response carries X-Robots-Tag: noindex, the exception handler's and the status-code pages' included
// (rule R4).
app.UseNoIndex();
// The client's address, from the front end's X-Forwarded-For, before anything reads it; it answers nothing.
app.UseClientAddress();
app.UseExceptionHandler();
app.UseStatusCodePages(ProblemResponses.WriteStatusAsync);
// Routing first, so the tenant is read from the matched route before the endpoint runs. Between them, the page's
// CORS policy (rule R6), then the per-address limit of the data routes (rule R5). Each reads the matched endpoint's
// policy, so each runs after routing. The CORS step comes before the limit and route tenancy, since each of those
// answers without running the steps after it, so their 429 and 404 carry its headers. The limit refuses before route
// tenancy looks the tenant's key up and before the endpoint reads the database, so a 429 opens no connection.
app.UseRouting();
app.UsePageOriginCors();
app.UseClientAddressLimit();
app.UseRouteTenancy();
app.UseFastEndpoints(config =>
{
    // Input that fails to bind (a malformed id, say) answers in the pipeline's 400 shape.
    config.Errors.ContentType = "application/problem+json";
    config.Errors.ProducesMetadataType = typeof(HttpValidationProblemDetails);
    config.Errors.ResponseBuilder = (failures, httpContext, status) => ProblemResponses.Validation(failures, status, httpContext);
});
app.MapHostHealth();

app.Run();

/// <summary>The API's entry point; public, so the tests can host it.</summary>
public partial class Program
{
    /// <summary>The name of the connection string the API reads from configuration.</summary>
    public const string ConnectionStringName = "Settlement";
}
