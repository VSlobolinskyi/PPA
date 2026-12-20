using FastEndpoints;
using FluentValidation;
using FluentValidation.Results;
using MediatR;
using Microsoft.AspNetCore.Http;
using PpaSettlement.Api.Infrastructure.Pipeline;

namespace PpaSettlement.Tests.Api;

// Routes that exist only in this test project, so the pipeline is proven without a data route in the API. FastEndpoints
// finds them because this assembly is loaded in the test host; the API itself maps none of them.

/// <summary>A request with one field its validator requires.</summary>
public sealed class ProbeRequest : IRequest<ProbeResponse>
{
    public string? Name { get; init; }
}

public sealed record ProbeResponse(string Name);

/// <summary>Requires <see cref="ProbeRequest.Name"/>, and counts how often it runs.</summary>
public sealed class ProbeValidator : AbstractValidator<ProbeRequest>
{
    private int _runs;

    public ProbeValidator() => RuleFor(r => r.Name).NotEmpty();

    public int Runs => Volatile.Read(ref _runs);

    public override ValidationResult Validate(FluentValidation.ValidationContext<ProbeRequest> context)
    {
        Interlocked.Increment(ref _runs);
        return base.Validate(context);
    }

    public override Task<ValidationResult> ValidateAsync(
        FluentValidation.ValidationContext<ProbeRequest> context, CancellationToken cancellation = default)
    {
        Interlocked.Increment(ref _runs);
        return base.ValidateAsync(context, cancellation);
    }
}

/// <summary>Answers with the name, and counts how often it runs.</summary>
public sealed class ProbeHandler : IRequestHandler<ProbeRequest, ProbeResponse>
{
    private int _runs;

    public int Runs => Volatile.Read(ref _runs);

    public Task<ProbeResponse> Handle(ProbeRequest request, CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref _runs);
        return Task.FromResult(new ProbeResponse(request.Name!));
    }
}

/// <summary><c>GET /test-only/probe?name=...</c></summary>
public sealed class ProbeEndpoint : MediatorEndpoint<ProbeRequest, ProbeResponse>
{
    public override void Configure()
    {
        Get("/test-only/probe");
        AllowAnonymous();
    }
}

/// <summary>A request with two fields, each required by a validator of its own.</summary>
public sealed class PairRequest : IRequest<ProbeResponse>
{
    public string? Name { get; init; }

    public string? Site { get; init; }
}

public sealed class PairNameValidator : AbstractValidator<PairRequest>
{
    public PairNameValidator() => RuleFor(r => r.Name).NotEmpty();
}

public sealed class PairSiteValidator : AbstractValidator<PairRequest>
{
    public PairSiteValidator() => RuleFor(r => r.Site).NotEmpty();
}

public sealed class PairHandler : IRequestHandler<PairRequest, ProbeResponse>
{
    public Task<ProbeResponse> Handle(PairRequest request, CancellationToken cancellationToken) =>
        Task.FromResult(new ProbeResponse(request.Name!));
}

/// <summary><c>GET /test-only/pair?name=...&amp;site=...</c></summary>
public sealed class PairEndpoint : MediatorEndpoint<PairRequest, ProbeResponse>
{
    public override void Configure()
    {
        Get("/test-only/pair");
        AllowAnonymous();
    }
}

/// <summary>A request whose handler meets a request the server refuses as malformed.</summary>
public sealed class MalformedQuery : IRequest<ProbeResponse>;

/// <summary>Throws what the server throws for a request body over its limit.</summary>
public sealed class MalformedHandler : IRequestHandler<MalformedQuery, ProbeResponse>
{
    public Task<ProbeResponse> Handle(MalformedQuery request, CancellationToken cancellationToken) =>
        throw new BadHttpRequestException("Request body too large.", StatusCodes.Status413PayloadTooLarge);
}

/// <summary><c>GET /test-only/malformed</c></summary>
public sealed class MalformedEndpoint : MediatorEndpointWithoutInput<MalformedQuery, ProbeResponse>
{
    public override void Configure()
    {
        Get("/test-only/malformed");
        AllowAnonymous();
    }
}

/// <summary>A request naming something by a route parameter called <c>key</c>, outside any tenant route.</summary>
public sealed class LookupRequest : IRequest<ProbeResponse>
{
    public string? Key { get; init; }
}

/// <summary>Answers with the key, and reads nothing.</summary>
public sealed class LookupHandler : IRequestHandler<LookupRequest, ProbeResponse>
{
    public Task<ProbeResponse> Handle(LookupRequest request, CancellationToken cancellationToken) =>
        Task.FromResult(new ProbeResponse(request.Key!));
}

/// <summary><c>GET /lookup/{key}</c>: a <c>{key}</c> that is not a tenant's.</summary>
public sealed class LookupEndpoint : MediatorEndpoint<LookupRequest, ProbeResponse>
{
    public override void Configure()
    {
        Get("/lookup/{key}");
        AllowAnonymous();
    }
}

/// <summary>A request for one record by its id.</summary>
public sealed class RecordRequest : IRequest<RecordResponse>
{
    public Guid Id { get; init; }
}

public sealed record RecordResponse(Guid Id);

/// <summary>Finds no record, whatever the id.</summary>
public sealed class RecordHandler : IRequestHandler<RecordRequest, RecordResponse>
{
    public Task<RecordResponse> Handle(RecordRequest request, CancellationToken cancellationToken) =>
        throw new NotFoundException("Invoice", request.Id);
}

/// <summary><c>GET /test-only/records/{id}</c></summary>
public sealed class RecordEndpoint : MediatorEndpoint<RecordRequest, RecordResponse>
{
    public override void Configure()
    {
        Get("/test-only/records/{id}");
        AllowAnonymous();
    }
}

/// <summary><c>GET /test-only/fail</c>: throws an exception no handler expects, which the host answers with 500.</summary>
public sealed class FailEndpoint : EndpointWithoutRequest
{
    public override void Configure()
    {
        Get("/test-only/fail");
        AllowAnonymous();
    }

    public override Task HandleAsync(CancellationToken ct) =>
        throw new InvalidOperationException("A failure no handler expects.");
}
