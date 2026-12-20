using FastEndpoints;
using MediatR;

namespace PpaSettlement.Api.Infrastructure.Pipeline;

/// <summary>
/// The one path from a route to a handler: the endpoint binds its request and sends it through MediatR, where
/// <see cref="ValidationBehavior{TRequest,TResponse}"/> validates it before its handler runs. Every route with input
/// derives from this; a route only declares its verb and path.
/// </summary>
public abstract class MediatorEndpoint<TRequest, TResponse> : Endpoint<TRequest, TResponse>
    where TRequest : notnull, IRequest<TResponse>
    where TResponse : notnull
{
    public override async Task HandleAsync(TRequest req, CancellationToken ct)
    {
        var response = await Resolve<IMediator>().Send(req, ct);
        await Send.OkAsync(response, ct);
    }
}

/// <summary>
/// The same path for a route that takes no input: the request is made new and sent through MediatR. FastEndpoints
/// binds no request type that has no properties, so such a route binds none.
/// </summary>
public abstract class MediatorEndpointWithoutInput<TRequest, TResponse> : EndpointWithoutRequest<TResponse>
    where TRequest : IRequest<TResponse>, new()
    where TResponse : notnull
{
    public override async Task HandleAsync(CancellationToken ct)
    {
        var response = await Resolve<IMediator>().Send(new TRequest(), ct);
        await Send.OkAsync(response, ct);
    }
}
