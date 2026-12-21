using System.Globalization;
using FastEndpoints;
using MediatR;
using Microsoft.EntityFrameworkCore;
using PpaSettlement.Api.Infrastructure.Pipeline;
using PpaSettlement.Core.Time;
using PpaSettlement.Data;
using PpaSettlement.Data.Entities;

namespace PpaSettlement.Api.Features.Invoices;

/// <summary>One invoice of the route's tenant, by its id. The tenant is the route's, through the context's filter.</summary>
public sealed class InvoiceQuery : IRequest<InvoiceItem>
{
    /// <summary>The invoice's id, from the route only: an <c>id</c> in the query string or a body is never read.</summary>
    [RouteParam]
    public Guid Id { get; init; }
}

/// <summary>
/// An invoice as the route answers it: its row (number, billing month as <c>yyyy-MM</c>, the id of the customer it
/// bills, the run it prices, when it was made, its total), its status, its issue date and approval once issued, its
/// place in the correction chain (the invoice it corrects, and the issued invoice that corrects it), the items of rule
/// I2 (the seller, the period, the buyer; each line's description and each rate's taxable amount and tax are in its
/// lines and tax lines), its lines ordered by site code and kind, and its tax lines by rate.
/// </summary>
/// <param name="IssueDate">
/// The JST date of the approval's <c>ApprovedAtUtc</c> (rule I3), never its UTC date; <c>null</c> for a draft.
/// </param>
/// <param name="Approval">Who issued the invoice and when; <c>null</c> for a draft.</param>
/// <param name="CorrectsInvoiceId">The issued invoice this one corrects (rule I5), or <c>null</c>.</param>
/// <param name="CorrectedByInvoiceId">
/// The issued invoice that corrects this one, which makes it superseded, or <c>null</c>: a correction still a draft is
/// not counted.
/// </param>
public sealed record InvoiceItem(
    Guid Id,
    string Number,
    string Status,
    DateOnly? IssueDate,
    InvoiceApproval? Approval,
    Guid? CorrectsInvoiceId,
    Guid? CorrectedByInvoiceId,
    string BillingMonth,
    Guid CustomerId,
    Guid SettlementRunId,
    DateTime CreatedAtUtc,
    decimal TotalYen,
    InvoiceSeller Seller,
    InvoicePeriod Period,
    InvoiceBuyer Buyer,
    IReadOnlyList<InvoiceLineItem> Lines,
    IReadOnlyList<InvoiceTaxLineItem> TaxLines);

/// <summary>An issued invoice's approval: the approver's name as given, and the instant, in UTC (rule I3).</summary>
public sealed record InvoiceApproval(string ApprovedBy, DateTime ApprovedAtUtc);

/// <summary>The seller: the route's tenant's legal name and registration number (rule I2, item 1).</summary>
public sealed record InvoiceSeller(string LegalName, string RegistrationNumber);

/// <summary>The date of supply as a period: the billing month's first and last day (rule I2, item 2).</summary>
public sealed record InvoicePeriod(DateOnly From, DateOnly To);

/// <summary>The buyer: the invoice's customer's name (rule I2, item 6).</summary>
public sealed record InvoiceBuyer(string Name);

/// <summary>
/// One line of an invoice: its site's code, its kind by name (<c>Ppa</c> or <c>TopUp</c>), what it supplied (rule I2,
/// item 3), its energy, unit price, tax rate and amount.
/// </summary>
public sealed record InvoiceLineItem(
    string SiteCode,
    string Kind,
    string Description,
    long EnergyWh,
    decimal UnitPriceYenPerKwh,
    int TaxRatePercent,
    decimal AmountYen);

/// <summary>An invoice's tax at one rate: the rate, the taxable amount and the tax (rule I2, items 4 and 5).</summary>
public sealed record InvoiceTaxLineItem(int TaxRatePercent, decimal TaxableAmountYen, decimal TaxYen);

/// <summary>
/// An invoice's status, derived, never stored (SPEC.md section 2, <c>Invoice</c>): draft without an <c>Approval</c>,
/// issued with one, superseded when another issued invoice corrects it. Both invoice routes derive it here.
/// </summary>
public static class InvoiceStatus
{
    public const string Draft = "draft";

    public const string Issued = "issued";

    public const string Superseded = "superseded";

    /// <summary>
    /// The status of an invoice that has, or has not, an approval, and that an issued invoice does, or does not,
    /// correct. A correction still a draft leaves the invoice it corrects issued.
    /// </summary>
    public static string Of(bool approved, bool correctedByIssued) =>
        !approved ? Draft : correctedByIssued ? Superseded : Issued;

    /// <summary>The issue date of an invoice approved at <paramref name="approvedAtUtc"/>: that instant's JST date.</summary>
    public static DateOnly IssueDate(DateTime approvedAtUtc) => DateOnly.FromDateTime(approvedAtUtc + Jst.Offset);

    /// <summary>
    /// The invoices that supersede the one they correct: each issued invoice (one with an <c>Approval</c>) that names
    /// an invoice in its <c>CorrectsInvoiceId</c>. A correction still a draft is not among them. Both invoice routes
    /// read "corrected by an issued invoice" from this one query, composed into their own, so each answer stays one
    /// statement; the context's tenant filter scopes it as it scopes the rest.
    /// </summary>
    public static IQueryable<Invoice> IssuedCorrections(SettlementDbContext context) =>
        context.Invoices.Where(x => x.CorrectsInvoiceId != null && context.Approvals.Any(a => a.InvoiceId == x.Id));
}

/// <summary>
/// Reads the invoice through the request's <see cref="SettlementDbContext"/>, which the route's tenant scopes (rule T1),
/// so another tenant's invoice is as missing as an id no invoice has (rule T2). The invoice, its seller and buyer, its
/// lines, its tax lines, its approval (a left join, as the list route reads it) and the issued invoice that corrects
/// it, if any, are read in one query, sent as one SQL statement (<c>AsSingleQuery</c>); the filter scopes each of these
/// reads, so a correction is looked for in the route's tenant only. Rule I5 leaves an invoice at most one correction,
/// and the database holds it: a unique index on <c>CorrectsInvoiceId</c> refuses a second invoice naming the same one,
/// so the read finds one at most. Its order, the one made first, then the lower number, only names one row whatever
/// the database's plan. The invoicing command deletes and rebuilds a month's draft, and the approval command issues
/// one. Under READ_COMMITTED_SNAPSHOT, which Azure SQL Database has on by default and the test database has on, a
/// statement at READ COMMITTED reads one snapshot, so the answer is the draft before a rebuild or after it, never a
/// header from one and lines from the other, and its status, issue date and correction come from the same moment; a
/// database with it off, under locking READ COMMITTED, could answer a header without its lines. The lines are ordered
/// by site code ordinally after reading, as the run route orders its sites.
/// </summary>
public sealed class InvoiceHandler(SettlementDbContext context) : IRequestHandler<InvoiceQuery, InvoiceItem>
{
    public async Task<InvoiceItem> Handle(InvoiceQuery request, CancellationToken cancellationToken)
    {
        var issuedCorrections = InvoiceStatus.IssuedCorrections(context);
        var invoice = await (
                from i in context.Invoices.AsNoTracking()
                join t in context.Tenants on i.TenantId equals t.Id
                join c in context.Customers on i.CustomerId equals c.Id
                from a in context.Approvals.Where(a => a.InvoiceId == i.Id).DefaultIfEmpty()
                where i.Id == request.Id
                select new
                {
                    i.Id,
                    i.Number,
                    i.BillingMonth,
                    i.CustomerId,
                    i.SettlementRunId,
                    i.CreatedAtUtc,
                    i.TotalYen,
                    i.CorrectsInvoiceId,
                    Approval = a == null ? null : new InvoiceApproval(a.ApprovedBy, a.ApprovedAtUtc),
                    CorrectedByInvoiceId = issuedCorrections
                        .Where(x => x.CorrectsInvoiceId == i.Id)
                        .OrderBy(x => x.CreatedAtUtc)
                        .ThenBy(x => x.Number)
                        .Select(x => (Guid?)x.Id)
                        .FirstOrDefault(),
                    t.LegalName,
                    t.RegistrationNumber,
                    BuyerName = c.Name,
                    Lines = (
                        from l in context.InvoiceLines
                        join s in context.Sites on l.SiteId equals s.Id
                        where l.InvoiceId == i.Id
                        select new { SiteCode = s.Code, l.Kind, l.Description, l.EnergyWh, l.UnitPriceYenPerKwh, l.TaxRatePercent, l.AmountYen })
                        .ToList(),
                    TaxLines = context.InvoiceTaxLines
                        .Where(x => x.InvoiceId == i.Id)
                        .Select(x => new InvoiceTaxLineItem(x.TaxRatePercent, x.TaxableAmountYen, x.TaxYen))
                        .ToList(),
                })
            .AsSingleQuery()
            .SingleOrDefaultAsync(cancellationToken)
            ?? throw new NotFoundException(nameof(Invoice), request.Id);

        var month = BillingMonth.FromFirstDay(invoice.BillingMonth);
        return new InvoiceItem(
            invoice.Id,
            invoice.Number,
            InvoiceStatus.Of(invoice.Approval is not null, invoice.CorrectedByInvoiceId is not null),
            invoice.Approval is { } approval ? InvoiceStatus.IssueDate(approval.ApprovedAtUtc) : null,
            invoice.Approval,
            invoice.CorrectsInvoiceId,
            invoice.CorrectedByInvoiceId,
            invoice.BillingMonth.ToString("yyyy-MM", CultureInfo.InvariantCulture),
            invoice.CustomerId,
            invoice.SettlementRunId,
            invoice.CreatedAtUtc,
            invoice.TotalYen,
            new InvoiceSeller(invoice.LegalName, invoice.RegistrationNumber),
            new InvoicePeriod(month.FirstDay, new DateOnly(month.Year, month.Month, month.Days)),
            new InvoiceBuyer(invoice.BuyerName),
            invoice.Lines
                .OrderBy(l => l.SiteCode, StringComparer.Ordinal)
                .ThenBy(l => l.Kind)
                .Select(l => new InvoiceLineItem(
                    l.SiteCode, l.Kind.ToString(), l.Description, l.EnergyWh, l.UnitPriceYenPerKwh, l.TaxRatePercent, l.AmountYen))
                .ToList(),
            invoice.TaxLines.OrderBy(x => x.TaxRatePercent).ToList());
    }
}

/// <summary>
/// <c>GET /t/{key}/invoices/{id}</c>: 200 with the invoice's items, lines, tax lines, status, issue date, approval and
/// correction chain; 404 for a key no tenant has, and for an id no invoice of the route's tenant has; 400 for an id
/// that is not a GUID.
/// </summary>
public sealed class InvoiceEndpoint : MediatorEndpoint<InvoiceQuery, InvoiceItem>
{
    public override void Configure()
    {
        // Below /t/{key}/, the data routes' group, which applies the per-address limit; {key} is
        // RouteTenancy.KeyParameter, the segment the tenant is resolved from.
        Get("/invoices/{id}");
        Group<DataRoutes>();
        AllowAnonymous();
        // Route values and the query string only: no JSON body and no form is read.
        RequestBinder(new RequestBinder<InvoiceQuery>(BindingSource.RouteValues | BindingSource.QueryParams));
    }
}
