using System.Globalization;
using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;
using PpaSettlement.Data.Entities;

namespace PpaSettlement.Data.Commands;

/// <summary>
/// The approval command (SPEC.md section 2): an invoice and the approver's name, written as one <c>Approval</c>, which
/// issues the invoice. Returns the approval's id.
/// </summary>
[Writer("the approval command")]
public sealed record ApprovalCommand(Guid TenantId, Guid InvoiceId, string ApprovedBy) : ISettlementCommand<Guid>
{
    /// <summary>
    /// A copy made with <c>with</c> is a new command: it copies the tenant, the invoice and the name, and draws a new
    /// <see cref="WriteKey"/>. The key is drawn here, not left to the property's initializer: in a record with a
    /// primary constructor, only that constructor runs the initializers.
    /// </summary>
    private ApprovalCommand(ApprovalCommand original)
    {
        TenantId = original.TenantId;
        InvoiceId = original.InvoiceId;
        ApprovedBy = original.ApprovedBy;
        WriteKey = Guid.NewGuid();
    }

    /// <summary>
    /// The key of this command's write, drawn once when the command is built, so every attempt of one send sees the
    /// same key. The approval is written with this key as its id, and an attempt that finds that approval writes
    /// nothing and returns its id: a retry after a commit whose answer was lost answers as the first attempt did, never
    /// <see cref="CommandErrorCode.AlreadyApproved"/>. No caller sets the key: one a caller chose could be another
    /// tenant's approval's id, and the answer would tell that caller the id exists (rule T2).
    /// </summary>
    public Guid WriteKey { get; } = Guid.NewGuid();
}

/// <summary>
/// The approval command's input (SPEC.md rule I3): an invoice id, and the approver's name, 1 to 200 characters and not
/// only white space. A character here is a UTF-16 code unit (<see cref="string.Length"/>, as <c>nvarchar</c> counts),
/// and white space is what <see cref="string.IsNullOrWhiteSpace"/> finds, the ideographic space U+3000 among it. The
/// column has no length (<c>nvarchar(max)</c>), so this is the name's only bound.
/// </summary>
public sealed class ApprovalCommandValidator : CommandValidator<ApprovalCommand>
{
    /// <summary>The longest approver's name, in UTF-16 code units (SPEC.md rule I3).</summary>
    public const int ApprovedByMaxLength = 200;

    public ApprovalCommandValidator()
    {
        RuleFor(c => c.InvoiceId).NotEmpty();
        RuleFor(c => c.ApprovedBy)
            .Must(name => !string.IsNullOrWhiteSpace(name))
            .WithMessage("'{PropertyName}' must not be empty or only white space (rule I3).")
            .Must(name => name is null || name.Length <= ApprovedByMaxLength)
            .WithMessage($"'{{PropertyName}}' must be at most {ApprovedByMaxLength} characters (rule I3).");
    }
}

/// <summary>
/// Issues a draft invoice under the command's tenant (SPEC.md rule I3). After the validator's check of the name
/// (<see cref="CommandErrorCode.InvalidInput"/>), the checks run in rule I3's order, and the first that fails answers:
/// <list type="number">
/// <item>the command's own approval, found by its <see cref="ApprovalCommand.WriteKey"/>: a retry after a commit whose
/// answer was lost writes nothing and returns that approval's id;</item>
/// <item>the invoice in the tenant, else <see cref="CommandErrorCode.NotFound"/> (another tenant's invoice is as
/// missing, rule T2);</item>
/// <item>its approval, else <see cref="CommandErrorCode.AlreadyApproved"/>, naming the invoice's number;</item>
/// <item>its run, the latest of its customer's month, else <see cref="CommandErrorCode.StaleRun"/>, naming the run: the
/// greatest <c>CreatedAtUtc</c> of the month, a run tied for it not being the latest (rule I5);</item>
/// <item>its qualified items, none empty, else <see cref="CommandErrorCode.MissingItems"/>, naming each empty one (rule
/// I2). They are read with the invoice, in one query, which under READ_COMMITTED_SNAPSHOT sees the whole draft or none
/// of it; a draft rebuilt after that read is gone, and the insert below says so.</item>
/// </list>
/// Then one <c>Approval</c>: the key as its id, the invoice, the name as given and the current UTC time.
/// <para>
/// The run is the latest when the approval reads it: at READ COMMITTED, with no range lock, a settlement committed
/// after that read is not seen and does not wait, and the approval issues a draft whose run is then no longer the
/// latest; the newer run makes the issued invoice one to correct (rule I5).
/// </para>
/// <para>
/// The lock scope. Its reads are by key (the approval by id, the invoice by id with its tenant, its customer, its lines
/// and its tax lines, its approval by the invoice, the run by id, the month's runs by customer and month), and its one
/// write inserts one <c>Approvals</c> row, locking that row and its key in the unique index on <c>InvoiceId</c>: no
/// range lock, and no lock on another tenant's rows.
/// </para>
/// <para>
/// The races. Two approvals of one draft at once: both may pass the approval check, and the second insert loses the
/// unique key on <c>InvoiceId</c>, which the frame answers with <see cref="CommandErrorCode.ConcurrentWrite"/> naming
/// the <c>Approval</c> record; sent again, the loser answers <see cref="CommandErrorCode.AlreadyApproved"/>. An
/// approval and an invoicing command that rebuilds the same draft meet at the approval's foreign key to the invoice:
/// the one whose write comes second fails, and the frame answers <see cref="CommandErrorCode.ConcurrentWrite"/> naming
/// the <c>Invoice</c>: an approval after the rebuild, the invoice its insert refers to; a rebuild after the approval,
/// its own record. Sent again, an approval whose draft was rebuilt finds no such invoice.
/// </para>
/// </summary>
public sealed class ApprovalCommandHandler(SettlementDbContext context, TimeProvider time)
    : IRequestHandler<ApprovalCommand, CommandResult<Guid>>
{
    public async Task<CommandResult<Guid>> Handle(ApprovalCommand request, CancellationToken cancellationToken)
    {
        // 1. The command's own retry: the first attempt's commit reached the server.
        if (await context.Approvals.AsNoTracking().AnyAsync(a => a.Id == request.WriteKey, cancellationToken))
        {
            return request.WriteKey;
        }

        // 2. The invoice, under the tenant, with what the fifth check looks at.
        var invoice = await (
            from i in context.Invoices.AsNoTracking()
            join seller in context.Tenants on i.TenantId equals seller.Id
            join buyer in context.Customers on i.CustomerId equals buyer.Id
            where i.Id == request.InvoiceId
            select new
            {
                i.Number,
                i.SettlementRunId,
                SellerName = seller.LegalName,
                seller.RegistrationNumber,
                BuyerName = buyer.Name,
                Lines = context.InvoiceLines
                    .Where(l => l.InvoiceId == i.Id)
                    .Select(l => new
                    {
                        l.Description,
                        l.TaxRatePercent,
                        HasTaxLine = context.InvoiceTaxLines
                            .Any(t => t.InvoiceId == i.Id && t.TaxRatePercent == l.TaxRatePercent),
                    })
                    .ToList(),
            }).SingleOrDefaultAsync(cancellationToken);
        if (invoice is null)
        {
            return CommandError.NotFound(nameof(Invoice), request.InvoiceId);
        }

        // 3. Its approval: an issued invoice is approved once.
        if (await context.Approvals.AsNoTracking().AnyAsync(a => a.InvoiceId == request.InvoiceId, cancellationToken))
        {
            return new CommandError(CommandErrorCode.AlreadyApproved,
                $"The invoice {invoice.Number} already has an approval (rule I3); an invoice is issued once.");
        }

        // 4. Its run: the latest of its customer's month when this reads it (rule I5).
        var run = await context.SettlementRuns.AsNoTracking()
            .Where(r => r.Id == invoice.SettlementRunId)
            .Select(r => new { r.CustomerId, r.BillingMonth, r.CreatedAtUtc })
            .SingleAsync(cancellationToken);
        if (!await context.IsMonthsLatestAsync(run.CustomerId, run.BillingMonth, run.CreatedAtUtc, cancellationToken))
        {
            var month = run.BillingMonth.ToString("yyyy-MM", CultureInfo.InvariantCulture);
            return new CommandError(CommandErrorCode.StaleRun,
                $"The invoice {invoice.Number} is priced from the settlement run {invoice.SettlementRunId}, which is not "
                + $"the latest run of its customer's month {month} (rule I5); only a draft of the month's latest run is "
                + "issued.");
        }

        // 5. Its qualified items (rule I2). The period is the billing month, which every invoice has.
        var empty = new List<string>();
        if (string.IsNullOrWhiteSpace(invoice.SellerName))
        {
            empty.Add("the seller's name");
        }
        if (string.IsNullOrWhiteSpace(invoice.RegistrationNumber))
        {
            empty.Add("the seller's registration number");
        }
        if (string.IsNullOrWhiteSpace(invoice.BuyerName))
        {
            empty.Add("the buyer's name");
        }
        if (invoice.Lines.Count == 0)
        {
            empty.Add("the lines");
        }
        if (invoice.Lines.Any(l => string.IsNullOrWhiteSpace(l.Description)))
        {
            empty.Add("a line's description");
        }
        empty.AddRange(invoice.Lines.Where(l => !l.HasTaxLine).Select(l => l.TaxRatePercent).Distinct().Order()
            .Select(rate => string.Create(CultureInfo.InvariantCulture, $"the tax at {rate}%")));
        if (empty.Count > 0)
        {
            return new CommandError(CommandErrorCode.MissingItems,
                $"The invoice {invoice.Number} cannot be issued with a qualified item empty (rule I2); empty: "
                + $"{string.Join(", ", empty)}.");
        }

        // 6. The approval, which issues the invoice.
        context.Approvals.Add(new Approval
        {
            Id = request.WriteKey,
            TenantId = request.TenantId,
            InvoiceId = request.InvoiceId,
            ApprovedBy = request.ApprovedBy,
            ApprovedAtUtc = time.GetUtcNow().UtcDateTime,
        });
        await context.SaveChangesAsync(cancellationToken);
        return request.WriteKey;
    }
}
