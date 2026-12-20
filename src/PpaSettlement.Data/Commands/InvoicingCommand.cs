using System.Globalization;
using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;
using PpaSettlement.Core;
using PpaSettlement.Core.Energy;
using PpaSettlement.Core.Money;
using PpaSettlement.Data.Entities;
using PpaSettlement.Data.Queries;

namespace PpaSettlement.Data.Commands;

/// <summary>
/// The invoicing command (SPEC.md section 2): a settlement run, which must be the customer's latest for the month,
/// written as a draft <c>Invoice</c> with its lines and tax lines. Returns the invoice's id. It reads the run, the
/// month's runs and invoices, and the run's allocations as one consistent view (<see cref="IReadsOneConsistentView"/>).
/// </summary>
[Writer("the invoicing command")]
public sealed record InvoicingCommand(Guid TenantId, Guid SettlementRunId)
    : ISettlementCommand<Guid>, IReadsOneConsistentView;

public sealed class InvoicingCommandValidator : CommandValidator<InvoicingCommand>
{
    public InvoicingCommandValidator() => RuleFor(c => c.SettlementRunId).NotEmpty();
}

/// <summary>
/// Prices the customer's month from the run into one draft invoice, under the command's tenant (SPEC.md sections 5
/// and 6). The run must be the tenant's (else <see cref="CommandErrorCode.NotFound"/>) and the month's latest: the run
/// with the greatest <c>CreatedAtUtc</c> of the customer's month, where two or more runs sharing that instant leave
/// none the latest (rule I5); otherwise it fails <see cref="CommandErrorCode.StaleRun"/>. The month's invoices are
/// read with whether each has an <c>Approval</c>: the draft is the one without, at most one (rule I1); the current
/// invoice is the issued one that no other issued invoice corrects, at most one (rule I1: "the last issued one in the
/// chain"). What the draft is written with:
/// <list type="bullet">
/// <item>the month's draft, if any, is deleted with its lines and tax lines (rule I4), and its number and its
/// <c>CorrectsInvoiceId</c> kept: a rebuilt draft keeps its n (section 2's <c>Invoice.Number</c>) and its target, the
/// current invoice, since the current invoice changes only when a draft is approved;</item>
/// <item>with no draft and a current invoice, the draft is a correction (rule I5): <c>CorrectsInvoiceId</c> is the
/// current invoice's id, and its n the current invoice's n plus one, the next number in the month;</item>
/// <item>with neither, n is 1 and <c>CorrectsInvoiceId</c> is null.</item>
/// </list>
/// Every draft restates the whole month from its run: each site's month totals are summed by the database from the
/// run's allocations, by the query the run route shows them with (<see cref="RunSiteSums.RunSiteSumsAsync"/>), and
/// priced by the money rules (M1-M3): two lines per site, ordered by site code ordinally, and one tax line per rate.
/// An issued invoice is only read: its rows are never written (rule I4).
/// <para>
/// The race design. The command runs at SNAPSHOT: it reads the committed state as of its first read, takes no read
/// locks, and so holds no other command, of its own tenant or another, even while it sums a run's allocations.
/// </para>
/// <para>
/// One draft per month is kept by the unique key (<c>TenantId</c>, <c>Number</c>), not by a lock. The number's n is
/// fixed by the month (the replaced draft's, or 1), so two drafts of one month would share a number: whatever the
/// timing, the second insert loses the key. Two invoicing commands of one month at once: with no earlier draft, the
/// loser's insert waits on the winner's key and then fails with a duplicate key; with one, the loser's delete of it
/// conflicts with the winner's delete (a SNAPSHOT update conflict). The frame answers either with
/// <see cref="CommandErrorCode.ConcurrentWrite"/>, and the loser writes nothing; sent again, it finds the winner's draft
/// as the month's draft and rebuilds it with the same number.
/// </para>
/// <para>
/// A correction keeps one draft per month the same way. Its n is fixed by the month's current invoice (its n plus
/// one), so two corrections of one month at once share a number: with no earlier correction draft, the loser's insert
/// waits on the winner's key and fails with a duplicate key; with one, the two deletes of it conflict. Each is answered
/// with <see cref="CommandErrorCode.ConcurrentWrite"/>, naming the <c>Invoice</c>; sent again, the loser rebuilds the
/// winner's draft with its number and its target. A correction's writes are its own tenant's draft rows and its key
/// in the unique index, at SNAPSHOT with no read lock; it reads the current invoice and writes none of its rows, so it
/// holds no command of another tenant.
/// </para>
/// <para>
/// An approval of the month's draft committed while the command reads: the command's delete of that draft meets the
/// approval (a SNAPSHOT update conflict), and the frame answers <see cref="CommandErrorCode.ConcurrentWrite"/>; sent
/// again, the command finds the draft issued and the month's current invoice, and corrects it.
/// </para>
/// <para>
/// A settlement of the same month committed while the command reads is not seen and does not wait: the draft prices
/// the run that was latest in the command's view. The newer run then makes the draft's run stale, and invoicing the
/// newer run rebuilds the draft with its number, as if the month had been invoiced first and settled after.
/// </para>
/// <para>
/// A retry after a commit whose answer was lost runs in a new transaction, whose view holds the first attempt's draft
/// as the month's draft: it deletes it and writes it again with the same number, so one draft stands, and the id
/// returned is the one written last. The command keeps no write key.
/// </para>
/// </summary>
public sealed class InvoicingCommandHandler(SettlementDbContext context, TimeProvider time)
    : IRequestHandler<InvoicingCommand, CommandResult<Guid>>
{
    public async Task<CommandResult<Guid>> Handle(InvoicingCommand request, CancellationToken cancellationToken)
    {
        var run = await context.SettlementRuns.AsNoTracking()
            .Where(r => r.Id == request.SettlementRunId)
            .Select(r => new { r.CustomerId, r.BillingMonth, r.CreatedAtUtc })
            .SingleOrDefaultAsync(cancellationToken);
        if (run is null)
        {
            return CommandError.NotFound(nameof(SettlementRun), request.SettlementRunId);
        }
        var month = run.BillingMonth.ToString("yyyy-MM", CultureInfo.InvariantCulture);

        // Rule I5: the month's latest run is the one with the greatest CreatedAtUtc; a shared greatest leaves none.
        if (!await context.IsMonthsLatestAsync(run.CustomerId, run.BillingMonth, run.CreatedAtUtc, cancellationToken))
        {
            return new CommandError(CommandErrorCode.StaleRun,
                $"The settlement run {request.SettlementRunId} is not the latest run of its customer's month {month} "
                + "(rule I5); only the month's latest run is invoiced.");
        }

        // The month's invoices (rule I1): the draft, at most one, is replaced; the current invoice, the issued one that
        // no other issued invoice corrects, is the one a new draft corrects (rule I5).
        var invoices = await context.Invoices.AsNoTracking()
            .Where(i => i.CustomerId == run.CustomerId && i.BillingMonth == run.BillingMonth)
            .Select(i => new
            {
                i.Id,
                i.Number,
                i.CorrectsInvoiceId,
                Issued = context.Approvals.Any(a => a.InvoiceId == i.Id),
            })
            .ToListAsync(cancellationToken);
        var issued = invoices.Where(i => i.Issued).ToList();
        var corrected = issued.Select(i => i.CorrectsInvoiceId).OfType<Guid>().ToHashSet();
        // Two drafts, or two issued invoices no other corrects, are data the rules do not allow: the database refuses a
        // branched chain (a second invoice correcting one, rule I5), but not a second chain begun in the month by a
        // write outside the commands. The exception goes on to the caller.
        var draft = invoices.Where(i => !i.Issued).SingleOrDefault();
        var current = issued.Where(i => !corrected.Contains(i.Id)).SingleOrDefault();

        var contract = await context.Contracts.AsNoTracking()
            .Where(c => c.CustomerId == run.CustomerId)
            .Select(c => new { c.PpaUnitPriceYenPerKwh, c.TopUpUnitPriceYenPerKwh, c.TaxRatePercent })
            .SingleOrDefaultAsync(cancellationToken)
            ?? throw new InvalidOperationException(
                $"The customer {run.CustomerId} has no contract; the reference data gives every customer one.");

        // Each site's month totals, by the query the run route shows them with, ordered by site code ordinally.
        var sites = await context.RunSiteSumsAsync(request.SettlementRunId, cancellationToken);
        var siteOf = sites.ToDictionary(s => s.Code, s => s.SiteId, StringComparer.Ordinal);

        var priced = InvoicePricing.Price(InvoicePricing.LinesFor(
            sites.Select(s => new SiteMonthTotal(s.Code, s.ConsumptionWh, s.PpaWh, s.TopUpWh)).ToList(),
            contract.PpaUnitPriceYenPerKwh, contract.TopUpUnitPriceYenPerKwh, contract.TaxRatePercent));

        string number;
        Guid? corrects;
        if (draft is not null)
        {
            // Rule I4: the command deletes its own draft, never an issued invoice, to rebuild it. The foreign keys do
            // not cascade, so the lines and tax lines go first. The rebuilt draft keeps its n and its target.
            await context.InvoiceTaxLines.Where(t => t.InvoiceId == draft.Id).ExecuteDeleteAsync(cancellationToken);
            await context.InvoiceLines.Where(l => l.InvoiceId == draft.Id).ExecuteDeleteAsync(cancellationToken);
            await context.Invoices.Where(i => i.Id == draft.Id).ExecuteDeleteAsync(cancellationToken);
            number = draft.Number;
            corrects = draft.CorrectsInvoiceId;
        }
        else
        {
            // Rule I5: a correction of the current invoice takes the next number in the month; the first invoice is 1.
            var tenantKey = await context.Tenants.Where(t => t.Id == request.TenantId).Select(t => t.Key)
                .SingleAsync(cancellationToken);
            var customerCode = await context.Customers.Where(c => c.Id == run.CustomerId).Select(c => c.Code)
                .SingleAsync(cancellationToken);
            var n = current is null ? 1 : checked(SequenceOf(current.Number) + 1);
            number = string.Create(CultureInfo.InvariantCulture,
                $"{tenantKey}-{run.BillingMonth:yyyyMM}-{customerCode}-{n}");
            corrects = current?.Id;
        }

        var invoice = new Invoice
        {
            Id = Guid.NewGuid(),
            TenantId = request.TenantId,
            CustomerId = run.CustomerId,
            SettlementRunId = request.SettlementRunId,
            BillingMonth = run.BillingMonth,
            Number = number,
            CorrectsInvoiceId = corrects,
            CreatedAtUtc = time.GetUtcNow().UtcDateTime,
            TotalYen = priced.TotalYen,
        };
        context.Invoices.Add(invoice);
        context.InvoiceLines.AddRange(priced.Lines.Select(line => new InvoiceLine
        {
            Id = Guid.NewGuid(),
            TenantId = request.TenantId,
            InvoiceId = invoice.Id,
            SiteId = siteOf[line.SiteCode],
            Kind = line.Kind,
            Description = Description(line.Kind, line.SiteCode, month),
            EnergyWh = line.EnergyWh,
            UnitPriceYenPerKwh = line.UnitPriceYenPerKwh,
            TaxRatePercent = line.TaxRatePercent,
            AmountYen = line.AmountYen,
        }));
        context.InvoiceTaxLines.AddRange(priced.TaxLines.Select(tax => new InvoiceTaxLine
        {
            Id = Guid.NewGuid(),
            TenantId = request.TenantId,
            InvoiceId = invoice.Id,
            TaxRatePercent = tax.TaxRatePercent,
            TaxableAmountYen = tax.TaxableAmountYen,
            TaxYen = tax.TaxYen,
        }));
        await context.SaveChangesAsync(cancellationToken);
        return invoice.Id;
    }

    /// <summary>
    /// The n of a number <c>&lt;tenant key&gt;-&lt;yyyyMM&gt;-&lt;customer code&gt;-&lt;n&gt;</c> (SPEC.md section 2): its last
    /// part, after the last hyphen, since a key or a code may hold hyphens and n does not. A number of another form is
    /// data the command never writes: the exception goes on to the caller.
    /// </summary>
    private static int SequenceOf(string number) =>
        int.TryParse(number.AsSpan(number.LastIndexOf('-') + 1), NumberStyles.None, CultureInfo.InvariantCulture, out var n)
            ? n
            : throw new InvalidOperationException(
                "An issued invoice's number does not end in its sequence number (SPEC.md section 2, Invoice.Number).");

    /// <summary>What a line supplied (SPEC.md section 2's example: "Electricity, PPA share, site S01, 2026-11").</summary>
    private static string Description(LineKind kind, string siteCode, string month) => kind switch
    {
        LineKind.Ppa => $"Electricity, PPA share, site {siteCode}, {month}",
        LineKind.TopUp => $"Electricity, top-up, site {siteCode}, {month}",
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "A line is PPA or top-up."),
    };
}
