using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using PpaSettlement.Data.Resilience;

namespace PpaSettlement.Data.Commands;

/// <summary>
/// A command's first step: every validator registered for it runs, and any failure ends the command with the typed
/// error <see cref="CommandErrorCode.InvalidInput"/>, naming each field and its rule, before anything is looked up or
/// written.
/// </summary>
public sealed class CommandValidationBehavior<TRequest, TResponse>(IEnumerable<IValidator<TRequest>> validators)
    : IPipelineBehavior<TRequest, TResponse>
    where TRequest : ISettlementCommand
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
/// throws (the exception goes on to the caller). The transaction runs inside the context's execution strategy, so a
/// retrying strategy runs the whole command again after a transient failure. A failed command writes nothing. A
/// context already scoped to another tenant is refused, and the context's tenant is put back as it was once the
/// command ends, however it ends.
/// </summary>
public sealed class CommandTransactionBehavior<TRequest, TResponse>(SettlementDbContext context)
    : IPipelineBehavior<TRequest, TResponse>
    where TRequest : ISettlementCommand
    where TResponse : ICommandResult<TResponse>
{
    public async Task<TResponse> Handle(
        TRequest request, RequestHandlerDelegate<TResponse> next, CancellationToken cancellationToken)
    {
        var earlier = context.CurrentTenantId;
        if (earlier is not null && earlier != request.TenantId)
        {
            // Neither id is named: the message must not tell one tenant's caller another tenant's id.
            throw new InvalidOperationException(
                "The context is scoped to a tenant other than the command's; a command never changes a context's tenant.");
        }

        context.CurrentTenantId = request.TenantId;
        var committed = false;
        try
        {
            // One retriable unit, from the tenant check to the commit. If a commit reaches the server but its answer
            // is lost, the strategy runs the command again. The commands' convention for that: a command whose retry
            // could repeat a write carries a WriteKey, fixed when the command is built, and writes its first record
            // with that key as its id; an attempt that finds that record writes nothing and answers as the first
            // attempt did. The reading command and the settlement command follow it. The command draws its key, and
            // no caller sets it: the lookup runs through the tenant's filter, so a key a caller chose that is another
            // tenant's row id would pass it and fail on the insert, and the answer would tell that caller the id
            // exists in another tenant (rule T2).
            return await RetriableUnit.RunAsync(
                context,
                async ct =>
                {
                    await using var transaction = await context.Database.BeginTransactionAsync(ct);
                    if (!await context.Tenants.AnyAsync(t => t.Id == request.TenantId, ct))
                    {
                        return TResponse.Failure(CommandError.NotFound(nameof(Tenant), request.TenantId));
                    }

                    TResponse response;
                    try
                    {
                        response = await next(ct);
                    }
                    catch
                    {
                        await RollBackKeepingTheCauseAsync(transaction);
                        throw;
                    }

                    if (response.Error is not null)
                    {
                        await transaction.RollbackAsync(CancellationToken.None);
                        return response;
                    }
                    await transaction.CommitAsync(ct);
                    committed = true;
                    return response;
                },
                cancellationToken);
        }
        finally
        {
            // Whatever did not commit (a typed error, an exception, a commit that failed or was cancelled) leaves
            // nothing tracked for a later save on the same context to write.
            if (!committed)
            {
                context.ChangeTracker.Clear();
            }
            context.CurrentTenantId = earlier;
        }
    }

    /// <summary>
    /// Rolls back after the handler threw, so that its exception, the cause, still reaches the caller. The rollback
    /// can fail too when the transaction is already dead (a deadlock victim, a dropped connection); the server has then
    /// ended the transaction, and the rollback's own failure is dropped rather than reported over the cause.
    /// </summary>
    private static async Task RollBackKeepingTheCauseAsync(IDbContextTransaction transaction)
    {
        try
        {
            await transaction.RollbackAsync(CancellationToken.None);
        }
        catch (Exception)
        {
            // Dropped on purpose: see the summary.
        }
    }
}
