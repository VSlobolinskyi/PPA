using Microsoft.EntityFrameworkCore;

namespace PpaSettlement.Data.Queries;

/// <summary>One site's month totals in a settlement run: the sums of its allocations over the run's half-hours.</summary>
/// <param name="SiteId">The site's id.</param>
/// <param name="Code">The site's code.</param>
/// <param name="ConsumptionWh">The site's consumption over the month.</param>
/// <param name="PpaWh">The site's PPA share over the month.</param>
/// <param name="TopUpWh">The site's top-up over the month.</param>
public sealed record RunSiteSum(Guid SiteId, string Code, long ConsumptionWh, long PpaWh, long TopUpWh);

/// <summary>
/// The one query for a run's per-site month totals, read by the run route and priced by the invoicing command, so the
/// totals a run shows are the totals its invoice prices.
/// </summary>
public static class RunSiteSums
{
    /// <summary>
    /// Each site's month totals in the run <paramref name="runId"/>, summed by the database in one query grouping the
    /// run's allocations by site, under the context's tenant (rule T1), and ordered here by site code, ordinally, as
    /// the domain orders site codes: an ORDER BY would follow the column's case-insensitive collation. A run of
    /// another tenant, or no run, gives none.
    /// </summary>
    public static async Task<List<RunSiteSum>> RunSiteSumsAsync(
        this SettlementDbContext context, Guid runId, CancellationToken cancellationToken)
    {
        var sites = await context.Allocations.AsNoTracking()
            .Where(a => a.SettlementRunId == runId)
            .Join(context.Sites, a => a.SiteId, s => s.Id, (a, s) => new { s.Id, s.Code, a.ConsumptionWh, a.PpaWh, a.TopUpWh })
            .GroupBy(x => new { x.Id, x.Code })
            .Select(g => new RunSiteSum(
                g.Key.Id, g.Key.Code, g.Sum(x => x.ConsumptionWh), g.Sum(x => x.PpaWh), g.Sum(x => x.TopUpWh)))
            .ToListAsync(cancellationToken);
        sites.Sort((x, y) => string.CompareOrdinal(x.Code, y.Code));
        return sites;
    }
}
