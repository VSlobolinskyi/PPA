using System.Globalization;
using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;
using PpaSettlement.Core;
using PpaSettlement.Core.Energy;
using PpaSettlement.Core.Money;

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
/// none the latest (rule I5); otherwise it fails <see cref="CommandErrorCode.StaleRun"/>. A month with an issued
/// invoice (one with an <c>Approval</c>) fails <see cref="CommandErrorCode.NotYetBuilt"/>: correcting an issued
/// invoice comes with the approval rules. The month's draft, if any, is deleted with its lines and tax lines (rule I4)
/// and its number kept, so a rebuilt draft keeps its n; with none, n is 1. Each site's month totals are summed by the
/// database from the run's allocations and priced by the money rules (M1-M3): two lines per site, ordered by site code
/// ordinally, and one tax line per rate.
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
        var runs = await context.SettlementRuns.AsNoTracking()
            .Where(r => r.CustomerId == run.CustomerId && r.BillingMonth == run.BillingMonth)
            .Select(r => new { r.Id, r.CreatedAtUtc })
            .ToListAsync(cancellationToken);
        var latest = runs.Max(r => r.CreatedAtUtc);
        if (run.CreatedAtUtc != latest || runs.Count(r => r.CreatedAtUtc == latest) > 1)
        {
            return new CommandError(CommandErrorCode.StaleRun,
                $"The settlement run {request.SettlementRunId} is not the latest run of its customer's month {month} "
                + "(rule I5); only the month's latest run is invoiced.");
        }

        // The month's invoices: an issued one stops the command; the draft, at most one (rule I1), is replaced.
        var invoices = await context.Invoices.AsNoTracking()
            .Where(i => i.CustomerId == run.CustomerId && i.BillingMonth == run.BillingMonth)
            .Select(i => new { i.Id, i.Number, Issued = context.Approvals.Any(a => a.InvoiceId == i.Id) })
            .ToListAsync(cancellationToken);
        if (invoices.Any(i => i.Issued))
        {
            return new CommandError(CommandErrorCode.NotYetBuilt,
                $"The customer's month {month} has an issued invoice; correcting an issued invoice comes with the "
                + "approval rules (SPEC.md rule I5), which are not built yet.");
        }
        // Two drafts of one month are data the rules do not allow: the exception goes on to the caller.
        var draft = invoices.SingleOrDefault();

        var contract = await context.Contracts.AsNoTracking()
            .Where(c => c.CustomerId == run.CustomerId)
            .Select(c => new { c.PpaUnitPriceYenPerKwh, c.TopUpUnitPriceYenPerKwh, c.TaxRatePercent })
            .SingleOrDefaultAsync(cancellationToken)
            ?? throw new InvalidOperationException(
                $"The customer {run.CustomerId} has no contract; the reference data gives every customer one.");

        // Each site's month totals, summed by the database in one query grouping the run's allocations by site, then
        // ordered here, ordinally, as the domain orders site codes: an ORDER BY would follow the column's collation.
        var sites = await context.Allocations.AsNoTracking()
            .Where(a => a.SettlementRunId == request.SettlementRunId)
            .Join(context.Sites, a => a.SiteId, s => s.Id, (a, s) => new { s.Id, s.Code, a.ConsumptionWh, a.PpaWh, a.TopUpWh })
            .GroupBy(x => new { x.Id, x.Code })
            .Select(g => new
            {
                g.Key.Id,
                g.Key.Code,
                ConsumptionWh = g.Sum(x => x.ConsumptionWh),
                PpaWh = g.Sum(x => x.PpaWh),
                TopUpWh = g.Sum(x => x.TopUpWh),
            })
            .ToListAsync(cancellationToken);
        sites.Sort((x, y) => string.CompareOrdinal(x.Code, y.Code));
        var siteOf = sites.ToDictionary(s => s.Code, s => s.Id, StringComparer.Ordinal);

        var priced = InvoicePricing.Price(InvoicePricing.LinesFor(
            sites.Select(s => new SiteMonthTotal(s.Code, s.ConsumptionWh, s.PpaWh, s.TopUpWh)).ToList(),
            contract.PpaUnitPriceYenPerKwh, contract.TopUpUnitPriceYenPerKwh, contract.TaxRatePercent));

        string number;
        if (draft is not null)
        {
            // Rule I4: the command deletes its own draft to rebuild it. The foreign keys do not cascade, so the lines
            // and tax lines go first.
            await context.InvoiceTaxLines.Where(t => t.InvoiceId == draft.Id).ExecuteDeleteAsync(cancellationToken);
            await context.InvoiceLines.Where(l => l.InvoiceId == draft.Id).ExecuteDeleteAsync(cancellationToken);
            await context.Invoices.Where(i => i.Id == draft.Id).ExecuteDeleteAsync(cancellationToken);
            number = draft.Number;
        }
        else
        {
            var tenantKey = await context.Tenants.Where(t => t.Id == request.TenantId).Select(t => t.Key)
                .SingleAsync(cancellationToken);
            var customerCode = await context.Customers.Where(c => c.Id == run.CustomerId).Select(c => c.Code)
                .SingleAsync(cancellationToken);
            number = string.Create(CultureInfo.InvariantCulture,
                $"{tenantKey}-{run.BillingMonth:yyyyMM}-{customerCode}-1");
        }

        var invoice = new Invoice
        {
            Id = Guid.NewGuid(),
            TenantId = request.TenantId,
            CustomerId = run.CustomerId,
            SettlementRunId = request.SettlementRunId,
            BillingMonth = run.BillingMonth,
            Number = number,
            CorrectsInvoiceId = null,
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

    /// <summary>What a line supplied (SPEC.md section 2's example: "Electricity, PPA share, site S01, 2026-11").</summary>
    private static string Description(LineKind kind, string siteCode, string month) => kind switch
    {
        LineKind.Ppa => $"Electricity, PPA share, site {siteCode}, {month}",
        LineKind.TopUp => $"Electricity, top-up, site {siteCode}, {month}",
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "A line is PPA or top-up."),
    };
}
