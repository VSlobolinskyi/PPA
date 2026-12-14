using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace PpaSettlement.Data.Commands;

/// <summary>
/// The settlement command (SPEC.md section 2): one customer's billing month, written as one <c>SettlementRun</c> with
/// its intervals and allocations. Returns the run's id.
/// </summary>
[Writer("the settlement command")]
public sealed record SettlementCommand(Guid TenantId, Guid CustomerId, DateOnly BillingMonth) : ICommand<Guid>;

public sealed class SettlementCommandValidator : CommandValidator<SettlementCommand>
{
    public SettlementCommandValidator()
    {
        RuleFor(c => c.CustomerId).NotEmpty();
        RuleFor(c => c.BillingMonth).Must(month => month.Day == 1)
            .WithMessage("'{PropertyName}' must be the first day of a month (rule H2).");
    }
}

/// <summary>
/// Finds the customer under the command's tenant; then fails as not yet built, until the settlement rules replace
/// it.
/// </summary>
public sealed class SettlementCommandHandler(SettlementDbContext context)
    : IRequestHandler<SettlementCommand, CommandResult<Guid>>
{
    public async Task<CommandResult<Guid>> Handle(SettlementCommand request, CancellationToken cancellationToken)
    {
        if (!await context.Customers.AnyAsync(c => c.Id == request.CustomerId, cancellationToken))
        {
            return CommandError.NotFound(nameof(Customer), request.CustomerId);
        }

        return new CommandError(CommandErrorCode.NotYetBuilt, "The settlement command's rules are not built yet: SPEC.md section 4.");
    }
}
