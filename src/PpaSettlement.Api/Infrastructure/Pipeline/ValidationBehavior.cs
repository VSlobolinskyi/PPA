using FluentValidation;
using FluentValidation.Results;
using MediatR;

namespace PpaSettlement.Api.Infrastructure.Pipeline;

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
        var all = validators as IValidator<TRequest>[] ?? validators.ToArray();
        if (all.Length == 0)
        {
            return await next(cancellationToken);
        }

        var failures = new List<ValidationFailure>();
        foreach (var validator in all)
        {
            // A context of its own per validator: a result's Errors is its context's list, so a shared context would
            // hand each later validator's result the earlier failures again.
            var result = await validator.ValidateAsync(new ValidationContext<TRequest>(request), cancellationToken);
            failures.AddRange(result.Errors);
        }
        if (failures.Count > 0)
        {
            throw new ValidationException(failures);
        }
        return await next(cancellationToken);
    }
}
