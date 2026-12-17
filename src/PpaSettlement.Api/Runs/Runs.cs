using System.Globalization;
using FastEndpoints;
using MediatR;
using Microsoft.EntityFrameworkCore;
using PpaSettlement.Api.Pipeline;
using PpaSettlement.Data;

namespace PpaSettlement.Api.Runs;

/// <summary>One settlement run of the route's tenant, by its id. The tenant is the route's, through the context's filter.</summary>
public sealed class RunQuery : IRequest<RunItem>
{
    /// <summary>The run's id, from the route only: an <c>id</c> in the query string or a body is never read.</summary>
    [RouteParam]
    public Guid Id { get; init; }
}

/// <summary>
/// A settlement run as the route answers it: its customer, billing month (<c>yyyy-MM</c>), when it was made, the
/// month's generation and surplus as the run's row holds them, and each site's month totals, ordered by site code.
/// </summary>
public sealed record RunItem(
    Guid Id,
    Guid CustomerId,
    string BillingMonth,
    DateTime CreatedAtUtc,
    long GenerationWh,
    long SurplusWh,
    IReadOnlyList<RunSiteTotals> Sites);

/// <summary>One site's month totals in a run: the sums of its allocations over the run's half-hours.</summary>
public sealed record RunSiteTotals(string Code, long ConsumptionWh, long PpaWh, long TopUpWh);

/// <summary>
/// Reads the run through the request's <see cref="SettlementDbContext"/>, which the route's tenant scopes (rule T1), so
/// another tenant's run is as missing as an id no run has (rule T2). Each site's totals are summed by the database, in
/// one query grouping the run's allocations by site; nothing is added up here.
/// </summary>
public sealed class RunHandler(SettlementDbContext context) : IRequestHandler<RunQuery, RunItem>
{
    public async Task<RunItem> Handle(RunQuery request, CancellationToken cancellationToken)
    {
        var run = await context.SettlementRuns.AsNoTracking()
            .Where(r => r.Id == request.Id)
            .Select(r => new { r.Id, r.CustomerId, r.BillingMonth, r.CreatedAtUtc, r.GenerationWh, r.SurplusWh })
            .SingleOrDefaultAsync(cancellationToken)
            ?? throw new NotFoundException(nameof(SettlementRun), request.Id);

        var sites = await context.Allocations.AsNoTracking()
            .Where(a => a.SettlementRunId == run.Id)
            .Join(context.Sites, a => a.SiteId, s => s.Id, (a, s) => new { s.Id, s.Code, a.ConsumptionWh, a.PpaWh, a.TopUpWh })
            .GroupBy(x => new { x.Id, x.Code })
            .Select(g => new RunSiteTotals(
                g.Key.Code, g.Sum(x => x.ConsumptionWh), g.Sum(x => x.PpaWh), g.Sum(x => x.TopUpWh)))
            .ToListAsync(cancellationToken);
        // Ordered here, ordinally, as the domain orders site codes: an ORDER BY would follow the column's
        // case-insensitive collation.
        sites.Sort((x, y) => string.CompareOrdinal(x.Code, y.Code));

        return new RunItem(
            run.Id,
            run.CustomerId,
            run.BillingMonth.ToString("yyyy-MM", CultureInfo.InvariantCulture),
            run.CreatedAtUtc,
            run.GenerationWh,
            run.SurplusWh,
            sites);
    }
}

/// <summary>
/// <c>GET /t/{key}/runs/{id}</c>: 200 with the run's month totals per site and its surplus; 404 for a key no tenant
/// has, and for an id no run of the route's tenant has; 400 for an id that is not a GUID.
/// </summary>
public sealed class RunEndpoint : MediatorEndpoint<RunQuery, RunItem>
{
    public override void Configure()
    {
        // {key} is RouteTenancy.KeyParameter, the segment the tenant is resolved from.
        Get("/t/{key}/runs/{id}");
        AllowAnonymous();
    }
}
