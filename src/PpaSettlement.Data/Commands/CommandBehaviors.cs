using System.Data;
using System.Text.RegularExpressions;
using FluentValidation;
using MediatR;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Storage;
using PpaSettlement.Data.Entities;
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
/// command that lost to another command's write (a unique key the other took first, a deadlock the strategy did not
/// run again, a SNAPSHOT update conflict with a write committed after its snapshot began, or an approval's reference to
/// a draft the other rebuilt) answers <see cref="CommandErrorCode.ConcurrentWrite"/>, never the database's own error. A command that
/// declares <see cref="IReadsOneConsistentView"/> runs its transaction at SNAPSHOT, every other at READ COMMITTED. A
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
            // attempt did. The reading, settlement and approval commands follow it. The command draws its key, and
            // no caller sets it: the lookup runs through the tenant's filter, so a key a caller chose that is another
            // tenant's row id would pass it and fail on the insert, and the answer would tell that caller the id
            // exists in another tenant (rule T2).
            return await RetriableUnit.RunAsync(
                context,
                async ct =>
                {
                    // The isolation: a command that declares IReadsOneConsistentView (the settlement and invoicing
                    // commands) runs at SNAPSHOT, every other at READ COMMITTED, named here so that it does not rest
                    // on a default, even on a connection a settlement used before. SPEC.md section 2's Settlement row:
                    // a run is "read from one consistent view of the month's fixed ratios and readings: a reading
                    // command that commits while the run reads is seen whole or not at all". Under READ COMMITTED a
                    // correction committed between the run's generation and consumption queries is seen half. At
                    // SNAPSHOT the run reads the committed state as of its first read, so a reading committed during
                    // the run is not seen; and it takes no read locks, so it holds no other command, of its own
                    // tenant or another. The invoicing command reads a run's allocations the same way, without a
                    // lock (its race design is on its handler). The database must allow it
                    // (ALLOW_SNAPSHOT_ISOLATION, set by the migration EnableSnapshotIsolation; on by default on Azure
                    // SQL Database).
                    await using var transaction = request is IReadsOneConsistentView
                        ? await context.Database.BeginTransactionAsync(IsolationLevel.Snapshot, ct)
                        : await context.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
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
        catch (Exception lost) when (ConcurrentWriteAnswer.Of(lost, context.Model, typeof(TRequest)) is { } error)
        {
            // Outside the retriable unit: a retrying strategy has already run a deadlock's victim again, as often as
            // its policy allows, before the deadlock reaches here. SPEC.md section 2: "A command whose write loses a
            // unique key to another command's write committed meanwhile (two reading commands taking one Version)
            // fails with ConcurrentWrite, naming the record, and writes nothing"; a deadlock's victim "where it is not
            // run again (a program that does not retry, or its retries spent) ... fails with ConcurrentWrite and
            // writes nothing, never with the database's own error". The attempt's transaction has already ended:
            // rolled back where the handler threw (RollBackKeepingTheCauseAsync), or by its disposal.
            return TResponse.Failure(error);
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

/// <summary>The frame's answer to a command that lost to another command's write.</summary>
internal static partial class ConcurrentWriteAnswer
{
    /// <summary>
    /// The typed error <see cref="CommandErrorCode.ConcurrentWrite"/> for a command that lost to another command's
    /// write, or none for any other failure, which goes on to the caller as itself. A deadlock (SQL Server's error
    /// 1205) is looked for in the whole chain of inner exceptions, whatever wraps it: on a host with no retrying
    /// strategy it is the <see cref="SqlException"/> itself, inside a <see cref="DbUpdateException"/>, or inside the
    /// <see cref="InvalidOperationException"/> EF Core throws when it detects a transient error it does not retry; on a
    /// retrying host, inside <see cref="RetryLimitExceededException"/> once the retries are spent. A lost unique key,
    /// error 2601 (a unique index) or 2627 (a primary key or a unique constraint), is looked for the same way: a save
    /// wraps it in a <see cref="DbUpdateException"/>, and a host may wrap that again. Neither is among EF Core's
    /// transient errors, so no strategy runs it again.
    /// <para>
    /// A SNAPSHOT update conflict (3960) names the losing command's own record, the one it writes
    /// (<see cref="OwnRecordOf"/>), never the table the error's message names. That table is where the conflict was
    /// read, not what the caller sent, as measured on SQL Server: the invoicing command whose delete of a draft meets
    /// a committed approval fails with a message naming <c>dbo.Approvals</c>, the table its foreign-key check read; two
    /// invoicing commands rebuilding one draft, the loser's message names <c>dbo.InvoiceTaxLines</c>, the table of its
    /// first delete. Each answer names the <c>Invoice</c>, the record the invoicing command writes. A command the
    /// table does not hold is answered with "a record".
    /// </para>
    /// <para>
    /// The approval's race with the draft's rebuild (SPEC.md section 2: "the one whose write comes second fails with
    /// <c>ConcurrentWrite</c>, naming the invoice"), measured in both orders. An approval that inserts after the
    /// rebuild deleted the draft fails with error 547 on the foreign key <c>Approval.InvoiceId</c>: the answer names the
    /// <c>Invoice</c>. A rebuild that deletes the draft after the approval committed fails with 3960, answered as the
    /// invoicing command's, naming the <c>Invoice</c>. A 547 on that foreign key, the one found in the model, is
    /// answered for the approval command's insert only; any other 547, from another command or on another
    /// constraint, is a bug, not a race, and goes on as itself.
    /// </para>
    /// No message names a value, an id or a tenant, and none repeats the database's own text.
    /// </summary>
    public static CommandError? Of(Exception exception, IModel model, Type command)
    {
        if (SqlErrorIn(exception, DeadlockVictim) is not null)
        {
            return new CommandError(CommandErrorCode.ConcurrentWrite,
                "The command lost a deadlock to another command's write and was not run again; nothing was written.");
        }
        if (SqlErrorIn(exception, SnapshotUpdateConflict) is not null)
        {
            var record = OwnRecordOf(command) is { } name ? $"the {name} record" : "a record";
            return new CommandError(CommandErrorCode.ConcurrentWrite,
                $"Another command's write changed what this command read after it began, and this command's write of "
                + $"{record} lost to it; nothing was written. Sent again, the command runs on what the other wrote.");
        }
        if (SqlErrorIn(exception, DuplicateKeyInIndex, DuplicateKeyInConstraint) is { } lost)
        {
            var record = RecordOf(lost, model) is { } name ? $"the {name} record" : "a record";
            return new CommandError(CommandErrorCode.ConcurrentWrite,
                $"Another command's write took a unique key of {record} first; nothing was written. "
                + "Sent again, the command runs on what the other wrote.");
        }
        if (command == typeof(ApprovalCommand)
            && SqlErrorIn(exception, ForeignKeyConflict) is { } reference && IsTheApprovalsInvoice(reference, model))
        {
            return new CommandError(CommandErrorCode.ConcurrentWrite,
                $"Another command's write changed the {nameof(Invoice)} record this command's write refers to first: "
                + "the draft was approved, or rebuilt; nothing was written. Sent again, the command runs on what the "
                + "other wrote.");
        }
        return null;
    }

    /// <summary>
    /// Whether the foreign-key error names the approval's foreign key to its invoice, by the constraint's name in the
    /// model ("... conflicted with the FOREIGN KEY constraint \"FK_...\"" for an insert, "... the REFERENCE constraint
    /// ..." for a delete).
    /// </summary>
    private static bool IsTheApprovalsInvoice(SqlError conflict, IModel model)
    {
        var named = ForeignKeyName().Match(conflict.Message);
        var reference = model.FindEntityType(typeof(Approval))?.GetForeignKeys()
            .SingleOrDefault(fk => fk.PrincipalEntityType.ClrType == typeof(Invoice));
        return named.Success && reference is not null && reference.GetConstraintName() == named.Groups["name"].Value;
    }

    /// <summary>
    /// The record each command writes, which its answer to a SNAPSHOT update conflict names: declared here, in one
    /// place, for the four commands of SPEC.md section 2. The reading command writes either reading record.
    /// </summary>
    private static readonly Dictionary<Type, string> OwnRecords = new()
    {
        [typeof(ReadingCommand)] = $"{nameof(GenerationReading)} or {nameof(ConsumptionReading)}",
        [typeof(SettlementCommand)] = nameof(SettlementRun),
        [typeof(InvoicingCommand)] = nameof(Invoice),
        [typeof(ApprovalCommand)] = nameof(Approval),
    };

    /// <summary>The record <paramref name="command"/> writes, as <see cref="OwnRecords"/> declares it; none for another type.</summary>
    internal static string? OwnRecordOf(Type command) => OwnRecords.GetValueOrDefault(command);

    /// <summary>
    /// The record whose unique index or key bears the name the error gives ("... with unique index 'IX_...'" for
    /// 2601, "Violation of ... constraint 'PK_...'" for 2627), found in the context's model. Not the failed save's
    /// first entry: when EF Core sends a save's rows as one batch, the exception's entries are the whole batch's, and
    /// the first need not be the row that lost its key. A name the model does not hold, or a message worded otherwise,
    /// gives none, and the answer says "a record": it is still the typed error, and the database's text never reaches
    /// the caller.
    /// </summary>
    private static string? RecordOf(SqlError lost, IModel model)
    {
        var named = KeyName().Match(lost.Message);
        if (named.Success)
        {
            var name = named.Groups["name"].Value;
            foreach (var entity in model.GetEntityTypes())
            {
                if (entity.GetIndexes().Any(i => i.IsUnique && i.GetDatabaseName() == name)
                    || entity.GetKeys().Any(k => k.GetName() == name))
                {
                    return entity.ClrType.Name;
                }
            }
        }
        return null;
    }

    /// <summary>
    /// The first SQL error numbered one of <paramref name="numbers"/> in <paramref name="exception"/> or any exception
    /// inside it, its inner exceptions and an <see cref="AggregateException"/>'s each walked; none when there is none.
    /// </summary>
    private static SqlError? SqlErrorIn(Exception? exception, params int[] numbers)
    {
        switch (exception)
        {
            case null:
                return null;
            case SqlException sql when sql.Errors.Cast<SqlError>().FirstOrDefault(e => numbers.Contains(e.Number)) is { } found:
                return found;
            case AggregateException all:
                foreach (var inner in all.InnerExceptions)
                {
                    if (SqlErrorIn(inner, numbers) is { } error)
                    {
                        return error;
                    }
                }
                return null;
            default:
                return SqlErrorIn(exception.InnerException, numbers);
        }
    }

    /// <summary>SQL Server's "Transaction ... was deadlocked ... and has been chosen as the deadlock victim".</summary>
    private const int DeadlockVictim = 1205;

    /// <summary>A SNAPSHOT update conflict: a write another command committed after the snapshot began.</summary>
    private const int SnapshotUpdateConflict = 3960;

    /// <summary>"Cannot insert duplicate key row in object ... with unique index ...".</summary>
    private const int DuplicateKeyInIndex = 2601;

    /// <summary>"Violation of PRIMARY KEY (or UNIQUE KEY) constraint ...".</summary>
    private const int DuplicateKeyInConstraint = 2627;

    /// <summary>"The INSERT statement conflicted with the FOREIGN KEY constraint ...", or a DELETE with the REFERENCE one.</summary>
    private const int ForeignKeyConflict = 547;

    [GeneratedRegex("(?:unique index|constraint) '(?<name>[^']+)'", RegexOptions.CultureInvariant)]
    private static partial Regex KeyName();

    [GeneratedRegex("constraint \"(?<name>[^\"]+)\"", RegexOptions.CultureInvariant)]
    private static partial Regex ForeignKeyName();
}
