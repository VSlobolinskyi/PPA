using MediatR;
using PpaSettlement.Api.Pipeline;

namespace PpaSettlement.Api.Health;

/// <summary>Whether the host is up. It reads nothing: no database, no other service.</summary>
public sealed class HealthQuery : IRequest<HealthResponse>;

/// <summary>
/// The host's answer: <c>healthy</c> whenever it can answer at all, and the commit its image was built from, when the
/// image names one (none outside an image), so a deployment can tell the new image is the one answering.
/// </summary>
public sealed record HealthResponse(string Status, string? Commit);

/// <summary>
/// Answers from the host alone and takes no database context, so a request for <c>/health</c> never opens a database
/// connection: the free database is paused when its monthly allowance runs out, and is woken only by a data route.
/// The commit comes from configuration's <see cref="CommitKey"/>, which the image sets from its build.
/// </summary>
public sealed class HealthHandler(IConfiguration configuration) : IRequestHandler<HealthQuery, HealthResponse>
{
    /// <summary>The configuration key holding the build's commit; the environment variable <c>Build__Commit</c>.</summary>
    public const string CommitKey = "Build:Commit";

    public Task<HealthResponse> Handle(HealthQuery request, CancellationToken cancellationToken)
    {
        var commit = configuration[CommitKey];
        return Task.FromResult(new HealthResponse("healthy", string.IsNullOrWhiteSpace(commit) ? null : commit));
    }
}

/// <summary><c>GET /health</c>: 200 while the host runs.</summary>
public sealed class HealthEndpoint : MediatorEndpointWithoutInput<HealthQuery, HealthResponse>
{
    public override void Configure()
    {
        Get("/health");
        AllowAnonymous();
    }
}
