using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace PpaSettlement.Api.Features.Health;

/// <summary>
/// <c>GET /health</c>, served by ASP.NET Core's health checks: one liveness check of the host and nothing else, so a
/// request for <c>/health</c> never opens a database connection. The free database is paused when its monthly
/// allowance runs out, and is woken only by a data route; App Service's own health check calls this path every minute.
/// </summary>
public static class HostHealth
{
    /// <summary>The path App Service's health check and the deployment's smoke test call.</summary>
    public const string Path = "/health";

    /// <summary>The tag of the checks <c>/health</c> runs: liveness, whether the process can answer at all.</summary>
    public const string LiveTag = "live";

    /// <summary>The one check: the host answers. It reads nothing: no database, no other service.</summary>
    public const string HostCheckName = "host";

    /// <summary>Registers the liveness check.</summary>
    public static IServiceCollection AddHostHealth(this IServiceCollection services)
    {
        services.AddHealthChecks().AddCheck(HostCheckName, () => HealthCheckResult.Healthy(), tags: [LiveTag]);
        return services;
    }

    /// <summary>
    /// Maps <see cref="Path"/> to the liveness checks, for GET and HEAD only: a public route only reads, and any
    /// other method answers 405.
    /// </summary>
    public static IEndpointConventionBuilder MapHostHealth(this IEndpointRouteBuilder endpoints) =>
        endpoints
            .MapHealthChecks(Path, new HealthCheckOptions
            {
                Predicate = registration => registration.Tags.Contains(LiveTag),
                ResponseWriter = HealthResponseWriter.WriteAsync,
            })
            .WithMetadata(new HttpMethodMetadata([HttpMethods.Get, HttpMethods.Head]));
}

/// <summary>
/// The body of <c>/health</c>: the status in lower case (<c>healthy</c> whenever the host can answer at all) and the
/// commit its image was built from, when the image names one (none outside an image), so a deployment can tell the
/// new image is the one answering.
/// </summary>
public static class HealthResponseWriter
{
    /// <summary>The configuration key holding the build's commit; the environment variable <c>Build__Commit</c>.</summary>
    public const string CommitKey = "Build:Commit";

    /// <summary>Writes the report's status and the build's commit as JSON.</summary>
    public static Task WriteAsync(HttpContext context, HealthReport report)
    {
        var commit = context.RequestServices.GetRequiredService<IConfiguration>()[CommitKey];
        var body = new HealthResponse(
            report.Status.ToString().ToLowerInvariant(),
            string.IsNullOrWhiteSpace(commit) ? null : commit);
        return context.Response.WriteAsJsonAsync(body, context.RequestAborted);
    }
}

/// <summary>The body <c>/health</c> answers.</summary>
public sealed record HealthResponse(string Status, string? Commit);
