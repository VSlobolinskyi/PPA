using FluentValidation;
using FluentValidation.Results;
using MediatR;

namespace PpaSettlement.Api.Pipeline;

/// <summary>
/// The one place a request is validated: before its handler runs, every FluentValidation validator registered for the
/// request runs, and any failure stops the request with a <see cref="ValidationException"/>, which the host answers as
/// 400 problem details naming each field.
/// </summary>
public sealed class ValidationBehavior<TRequest, TResponse>(IEnumerable<IValidator<TRequest>> validators)
    : IPipelineBehavior<TRequest, TResponse>
    where TRequest : notnull
{
    public async Task<TResponse> Handle(
        TRequest request, RequestHandlerDelegate<TResponse> next, CancellationToken cancellationToken)
    {
        var failures = new List<ValidationFailure>();
        var context = new ValidationContext<TRequest>(request);
        foreach (var validator in validators)
        {
            var result = await validator.ValidateAsync(context, cancellationToken);
            failures.AddRange(result.Errors);
        }
        if (failures.Count > 0)
        {
            throw new ValidationException(failures);
        }
        return await next(cancellationToken);
    }
}
