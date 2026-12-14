using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace PpaSettlement.Data.Commands;

/// <summary>
/// A command's first step: every validator registered for it runs, and any failure ends the command with the typed
/// error <see cref="CommandErrorCode.InvalidInput"/>, naming each field and its rule, before anything is looked up or
/// written.
/// </summary>
public sealed class CommandValidationBehavior<TRequest, TResponse>(IEnumerable<IValidator<TRequest>> validators)
    : IPipelineBehavior<TRequest, TResponse>
    where TRequest : ICommand
    where TResponse : ICommandResult<TResponse>
{
    public async Task<TResponse> Handle(
        TRequest request, RequestHandlerDelegate<TResponse> next, CancellationToken cancellationToken)
    {
        var failures = new List<string>();
        foreach (var validator in validators)
        {
            var result = await validator.ValidateAsync(request, cancellationToken);
            failures.AddRange(result.Errors.Select(f => $"{f.PropertyName}: {f.ErrorMessage}"));
        }
        if (failures.Count > 0)
        {
            return TResponse.Failure(new CommandError(CommandErrorCode.InvalidInput,
                $"The {typeof(TRequest).Name} is not valid: {string.Join("; ", failures)}"));
        }
        return await next(cancellationToken);
    }
}

/// <summary>
/// A command's frame (SPEC.md section 2): the context is set to the command's tenant, so every lookup reads only that
/// tenant's records (rule T1); a tenant id that no tenant has is <see cref="CommandErrorCode.NotFound"/>; and the
/// handler runs in one database transaction, committed when it succeeds, rolled back when it returns a typed error or
/// throws (the exception goes on to the caller). A failed command writes nothing.
/// </summary>
public sealed class CommandTransactionBehavior<TRequest, TResponse>(SettlementDbContext context)
    : IPipelineBehavior<TRequest, TResponse>
    where TRequest : ICommand
    where TResponse : ICommandResult<TResponse>
{
    public async Task<TResponse> Handle(
        TRequest request, RequestHandlerDelegate<TResponse> next, CancellationToken cancellationToken)
    {
        context.CurrentTenantId = request.TenantId;

        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        if (!await context.Tenants.AnyAsync(t => t.Id == request.TenantId, cancellationToken))
        {
            await transaction.RollbackAsync(cancellationToken);
            return TResponse.Failure(CommandError.NotFound(nameof(Tenant), request.TenantId));
        }

        TResponse response;
        try
        {
            response = await next(cancellationToken);
        }
        catch
        {
            await RollBackAsync(transaction);
            throw;
        }

        if (response.Error is not null)
        {
            await RollBackAsync(transaction);
            return response;
        }
        await transaction.CommitAsync(cancellationToken);
        return response;
    }

    /// <summary>
    /// Undoes what the handler saved, and forgets what it tracked but did not save, so nothing of a failed command is
    /// written by a later save on the same context. Not cancelled: a rollback runs to its end.
    /// </summary>
    private async Task RollBackAsync(IDbContextTransaction transaction)
    {
        await transaction.RollbackAsync(CancellationToken.None);
        context.ChangeTracker.Clear();
    }
}
