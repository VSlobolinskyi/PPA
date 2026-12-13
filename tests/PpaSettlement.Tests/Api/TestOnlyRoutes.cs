using FastEndpoints;
using FluentValidation;
using FluentValidation.Results;
using MediatR;
using PpaSettlement.Api.Pipeline;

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
