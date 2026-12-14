using MediatR;
using PpaSettlement.Api.Pipeline;

namespace PpaSettlement.Api.Health;

/// <summary>Whether the host is up. It reads nothing: no database, no other service.</summary>
public sealed class HealthQuery : IRequest<HealthResponse>;

/// <summary>The host's answer: <c>healthy</c> whenever it can answer at all.</summary>
public sealed record HealthResponse(string Status);

/// <summary>
/// Answers from the host alone and takes no database context, so a request for <c>/health</c> never opens a database
/// connection: the free database is paused when its monthly allowance runs out, and is woken only by a data route.
/// </summary>
public sealed class HealthHandler : IRequestHandler<HealthQuery, HealthResponse>
{
    public Task<HealthResponse> Handle(HealthQuery request, CancellationToken cancellationToken) =>
        Task.FromResult(new HealthResponse("healthy"));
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
