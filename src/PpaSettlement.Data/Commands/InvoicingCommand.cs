using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace PpaSettlement.Data.Commands;

/// <summary>
/// The invoicing command (SPEC.md section 2): a settlement run, which must be the customer's latest for the month,
/// written as a draft <c>Invoice</c> with its lines and tax lines. Returns the invoice's id.
/// </summary>
[Writer("the invoicing command")]
public sealed record InvoicingCommand(Guid TenantId, Guid SettlementRunId) : ISettlementCommand<Guid>;

public sealed class InvoicingCommandValidator : CommandValidator<InvoicingCommand>
{
    public InvoicingCommandValidator() => RuleFor(c => c.SettlementRunId).NotEmpty();
}

/// <summary>
/// Finds the settlement run under the command's tenant; then fails as not yet built, until the invoice rules
/// replace it.
/// </summary>
public sealed class InvoicingCommandHandler(SettlementDbContext context)
    : IRequestHandler<InvoicingCommand, CommandResult<Guid>>
{
    public async Task<CommandResult<Guid>> Handle(InvoicingCommand request, CancellationToken cancellationToken)
    {
        if (!await context.SettlementRuns.AnyAsync(r => r.Id == request.SettlementRunId, cancellationToken))
        {
            return CommandError.NotFound(nameof(SettlementRun), request.SettlementRunId);
        }

        return new CommandError(CommandErrorCode.NotYetBuilt, "The invoicing command's rules are not built yet: SPEC.md sections 5 and 6.");
    }
}
