using FluentValidation;
using MediatR;

namespace PpaSettlement.Data.Commands;

/// <summary>
/// A command of SPEC.md section 2: it takes the tenant first, and the pipeline runs it under that tenant, in one
/// database transaction (<see cref="CommandTransactionBehavior{TRequest,TResponse}"/>).
/// </summary>
public interface ISettlementCommand
{
    /// <summary>
    /// The tenant the command runs for, its first member: the context's <c>CurrentTenantId</c> while it runs, so it
    /// finds only that tenant's records (rule T1).
    /// </summary>
    Guid TenantId { get; }
}

/// <summary>A command whose success returns a <typeparamref name="T"/>, and whose failure a typed error.</summary>
public interface ISettlementCommand<T> : ISettlementCommand, IRequest<CommandResult<T>>;

/// <summary>
/// A command that reads one consistent view of what it reads: the frame
/// (<see cref="CommandTransactionBehavior{TRequest,TResponse}"/>) begins its transaction at SERIALIZABLE, so every row
/// it reads, and the gaps between them, stay as it read them until it commits. A write of another command inside what
/// it read waits for it, or one of the two is chosen as a deadlock's victim. Every other command runs at the database's
/// default, READ COMMITTED.
/// </summary>
public interface IReadsOneConsistentView;

/// <summary>
/// The writer a command is, as SPEC.md section 2 names it under each record's heading ("Writer: the reading
/// command"): a command writes only the records whose writer this is (rule R2).
/// </summary>
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class WriterAttribute(string name) : Attribute
{
    public string Name { get; } = name;
}

/// <summary>The rule every command's input shares: a tenant.</summary>
public abstract class CommandValidator<TCommand> : AbstractValidator<TCommand>
    where TCommand : ISettlementCommand
{
    protected CommandValidator() => RuleFor(c => c.TenantId).NotEmpty();
}
