using System.Globalization;
using FastEndpoints;
using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;
using PpaSettlement.Api.Features.Invoices;
using PpaSettlement.Api.Infrastructure.Pipeline;
using PpaSettlement.Data;
using PpaSettlement.Data.Entities;

namespace PpaSettlement.Api.Features.CustomerInvoices;

/// <summary>
/// One customer's invoices of one billing month. The tenant is the route's, through the context's filter.
/// </summary>
public sealed class CustomerInvoicesQuery : IRequest<IReadOnlyList<CustomerInvoiceItem>>
{
    /// <summary>The customer's id, from the route only: an <c>id</c> in the query string or a body is never read.</summary>
    [RouteParam]
    public Guid Id { get; init; }

    /// <summary>
    /// The billing month, <c>yyyy-MM</c>, from the query string only: a <c>month</c> in a route value, a JSON body or a
    /// form is never read.
    /// </summary>
    [QueryParam]
    public string? Month { get; init; }
}

/// <summary>
/// One invoice as the list answers it: its row's id, number, run, time made and total, its status (draft, issued or
/// superseded), its issue date once issued, and the invoice it corrects.
/// </summary>
/// <param name="IssueDate">
/// The JST date of the approval's <c>ApprovedAtUtc</c> (rule I3), never its UTC date; <c>null</c> for a draft.
/// </param>
/// <param name="CorrectsInvoiceId">The issued invoice this one corrects (rule I5), or <c>null</c>.</param>
public sealed record CustomerInvoiceItem(
    Guid Id,
    string Number,
    string Status,
    DateOnly? IssueDate,
    Guid? CorrectsInvoiceId,
    Guid SettlementRunId,
    DateTime CreatedAtUtc,
    decimal TotalYen);

/// <summary>The month is required, and must be a month written <c>yyyy-MM</c>, such as <c>2026-11</c>.</summary>
public sealed class CustomerInvoicesQueryValidator : AbstractValidator<CustomerInvoicesQuery>
{
    public CustomerInvoicesQueryValidator() =>
        RuleFor(q => q.Month)
            .Cascade(CascadeMode.Stop)
            .NotEmpty()
            .Must(month => TryParseMonth(month, out _))
            .WithMessage("'{PropertyName}' must be a month written yyyy-MM, such as 2026-11 (rule H2).");

    /// <summary>
    /// The first day of the month <paramref name="month"/> names, written exactly <c>yyyy-MM</c> (rule H2: a billing
    /// month's record is its first day).
    /// </summary>
    public static bool TryParseMonth(string? month, out DateOnly firstDay) =>
        DateOnly.TryParseExact(month, "yyyy-MM", CultureInfo.InvariantCulture, DateTimeStyles.None, out firstDay);
}

/// <summary>
/// Reads the customer and its invoices of the month through the request's <see cref="SettlementDbContext"/>, which the
/// route's tenant scopes (rule T1), so another tenant's customer is as missing as an id no customer has (rule T2). The
/// customer, its invoices of the month, each one's approval time (a left join, as the invoice route reads it) and
/// whether an issued invoice corrects it are read in one query, sent as one SQL statement (<c>AsSingleQuery</c>); the
/// issued corrections and each invoice's status come from the helpers the invoice route uses. Under READ_COMMITTED_SNAPSHOT, which Azure SQL Database has on by default and the test database has on,
/// a statement at READ COMMITTED reads one snapshot, so a draft the invoicing command rebuilds meanwhile is listed as it
/// was before the rebuild or after it, and the chain's statuses come from one moment; a database with it off, under
/// locking READ COMMITTED, gives no such promise. A customer with no invoice of the month answers an empty list. The
/// invoices are ordered by when they were made, oldest first, after reading, so a month's chain is listed in the order
/// it was made, and by number ordinally where two were made at the same instant: not by number alone, whose last part
/// is an unpadded count, so ordinal order would put <c>-10</c> before <c>-2</c>.
/// </summary>
public sealed class CustomerInvoicesHandler(SettlementDbContext context)
    : IRequestHandler<CustomerInvoicesQuery, IReadOnlyList<CustomerInvoiceItem>>
{
    public async Task<IReadOnlyList<CustomerInvoiceItem>> Handle(
        CustomerInvoicesQuery request, CancellationToken cancellationToken)
    {
        // The validator has run, so the month parses; if it does not, validation was skipped, and nothing is read.
        if (!CustomerInvoicesQueryValidator.TryParseMonth(request.Month, out var firstDay))
        {
            throw new InvalidOperationException("The month was not validated before the handler ran.");
        }

        var issuedCorrections = InvoiceStatus.IssuedCorrections(context);
        var customer = await context.Customers.AsNoTracking()
            .Where(c => c.Id == request.Id)
            .Select(c => new
            {
                Invoices = (
                    from i in context.Invoices
                    from a in context.Approvals.Where(a => a.InvoiceId == i.Id).DefaultIfEmpty()
                    where i.CustomerId == c.Id && i.BillingMonth == firstDay
                    select new
                    {
                        i.Id,
                        i.Number,
                        ApprovedAtUtc = a == null ? (DateTime?)null : a.ApprovedAtUtc,
                        i.CorrectsInvoiceId,
                        CorrectedByIssued = issuedCorrections.Any(x => x.CorrectsInvoiceId == i.Id),
                        i.SettlementRunId,
                        i.CreatedAtUtc,
                        i.TotalYen,
                    })
                    .ToList(),
            })
            .AsSingleQuery()
            .SingleOrDefaultAsync(cancellationToken)
            ?? throw new NotFoundException(nameof(Customer), request.Id);

        return customer.Invoices
            .OrderBy(i => i.CreatedAtUtc)
            .ThenBy(i => i.Number, StringComparer.Ordinal)
            .Select(i => new CustomerInvoiceItem(
                i.Id,
                i.Number,
                InvoiceStatus.Of(i.ApprovedAtUtc is not null, i.CorrectedByIssued),
                i.ApprovedAtUtc is { } approvedAtUtc ? InvoiceStatus.IssueDate(approvedAtUtc) : null,
                i.CorrectsInvoiceId,
                i.SettlementRunId,
                i.CreatedAtUtc,
                i.TotalYen))
            .ToList();
    }
}

/// <summary>
/// <c>GET /t/{key}/customers/{id}/invoices?month=yyyy-MM</c>: 200 with the customer's invoices of the month, an empty
/// list when it has none; 404 for a key no tenant has, and for an id no customer of the route's tenant has; 400 for
/// an id that is not a GUID, and for a month that is missing or not <c>yyyy-MM</c>.
/// </summary>
public sealed class CustomerInvoicesEndpoint : MediatorEndpoint<CustomerInvoicesQuery, IReadOnlyList<CustomerInvoiceItem>>
{
    public override void Configure()
    {
        // Below /t/{key}/, the data routes' group, which applies the per-address limit; {key} is
        // RouteTenancy.KeyParameter, the segment the tenant is resolved from.
        Get("/customers/{id}/invoices");
        Group<DataRoutes>();
        AllowAnonymous();
        // Route values and the query string only: no JSON body and no form is read.
        RequestBinder(new RequestBinder<CustomerInvoicesQuery>(BindingSource.RouteValues | BindingSource.QueryParams));
    }
}
