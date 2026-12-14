using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace PpaSettlement.Data.Commands;

/// <summary>
/// The approval command (SPEC.md section 2): an invoice and the approver's name, written as one <c>Approval</c>, which
/// issues the invoice. Returns the approval's id.
/// </summary>
[Writer("the approval command")]
public sealed record ApprovalCommand(Guid TenantId, Guid InvoiceId, string ApprovedBy) : ISettlementCommand<Guid>;

public sealed class ApprovalCommandValidator : CommandValidator<ApprovalCommand>
{
    public ApprovalCommandValidator()
    {
        RuleFor(c => c.InvoiceId).NotEmpty();
        RuleFor(c => c.ApprovedBy).NotEmpty();
    }
}

/// <summary>
/// Finds the invoice under the command's tenant; then fails as not yet built, until the approval rules replace it.
/// </summary>
public sealed class ApprovalCommandHandler(SettlementDbContext context)
    : IRequestHandler<ApprovalCommand, CommandResult<Guid>>
{
    public async Task<CommandResult<Guid>> Handle(ApprovalCommand request, CancellationToken cancellationToken)
    {
        if (!await context.Invoices.AnyAsync(i => i.Id == request.InvoiceId, cancellationToken))
        {
            return CommandError.NotFound(nameof(Invoice), request.InvoiceId);
        }

        return new CommandError(CommandErrorCode.NotYetBuilt, "The approval command's rules are not built yet: SPEC.md section 6.");
    }
}
