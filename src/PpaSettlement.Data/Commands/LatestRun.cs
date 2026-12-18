using Microsoft.EntityFrameworkCore;

namespace PpaSettlement.Data.Commands;

/// <summary>
/// Rule I5's latest run, in one place: the invoicing command checks the run it prices with it, and the approval
/// command the run of the draft it issues.
/// </summary>
internal static class LatestRun
{
    /// <summary>
    /// Whether the run created at <paramref name="createdAtUtc"/> is the latest of its customer's month: the month's
    /// runs are read under the context's tenant (rule T1), and the latest is the one with the greatest
    /// <c>CreatedAtUtc</c>; when two or more runs share it, none is the latest, so a run tied for the latest is not it.
    /// It reads the runs the transaction sees when it reads: at SNAPSHOT those of its view, at READ COMMITTED those
    /// committed by then.
    /// </summary>
    public static async Task<bool> IsMonthsLatestAsync(this SettlementDbContext context, Guid customerId,
        DateOnly billingMonth, DateTime createdAtUtc, CancellationToken cancellationToken)
    {
        var runs = await context.SettlementRuns.AsNoTracking()
            .Where(r => r.CustomerId == customerId && r.BillingMonth == billingMonth)
            .Select(r => new { r.Id, r.CreatedAtUtc })
            .ToListAsync(cancellationToken);
        var latest = runs.Max(r => r.CreatedAtUtc);
        return createdAtUtc == latest && runs.Count(r => r.CreatedAtUtc == latest) == 1;
    }
}
