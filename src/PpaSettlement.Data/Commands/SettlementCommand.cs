using System.Globalization;
using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;
using PpaSettlement.Core.Energy;
using PpaSettlement.Core.Time;
using PpaSettlement.Data.Entities;

namespace PpaSettlement.Data.Commands;

/// <summary>
/// The settlement command (SPEC.md section 2): one customer's billing month, written as one <c>SettlementRun</c> with
/// its intervals and allocations. Returns the run's id. It reads the month's ratios and readings as one consistent view
/// (<see cref="IReadsOneConsistentView"/>): a reading command that commits while it reads is seen whole or not at all.
/// </summary>
[Writer("the settlement command")]
public sealed record SettlementCommand(Guid TenantId, Guid CustomerId, DateOnly BillingMonth)
    : ISettlementCommand<Guid>, IReadsOneConsistentView
{
    /// <summary>
    /// A copy made with <c>with</c> is a new command: it copies the tenant, the customer and the month, and draws a new
    /// <see cref="WriteKey"/>. The key is drawn here, not left to the property's
    /// initializer: in a record with a primary constructor, only that constructor runs the initializers.
    /// </summary>
    private SettlementCommand(SettlementCommand original)
    {
        TenantId = original.TenantId;
        CustomerId = original.CustomerId;
        BillingMonth = original.BillingMonth;
        WriteKey = Guid.NewGuid();
    }

    /// <summary>
    /// The key of this command's write, drawn once when the command is built, so every attempt of one send sees the
    /// same key (<see cref="CommandTransactionBehavior{TRequest,TResponse}"/> runs each attempt on the request it was
    /// given). The run is written with this key as its id, and an attempt that finds that run writes nothing and
    /// returns its id: a retry after a commit whose answer was lost, or the same command sent again, writes no second
    /// run. Two sends of one month are two commands, two keys and two runs (several runs per month by design). No
    /// caller sets the key: one a caller chose could be another tenant's run's id, and the answer would tell that
    /// caller the id exists (rule T2).
    /// </summary>
    public Guid WriteKey { get; } = Guid.NewGuid();
}

public sealed class SettlementCommandValidator : CommandValidator<SettlementCommand>
{
    public SettlementCommandValidator()
    {
        RuleFor(c => c.CustomerId).NotEmpty();
        RuleFor(c => c.BillingMonth).Must(month => month.Day == 1 && month >= Earliest && month < After)
            .WithMessage("'{PropertyName}' must be the first day of a month from 2000 to 2099 (rule H2).");
    }

    /// <summary>
    /// The months a billing month may be: from 2000 to 2099. Wider than any data the service holds, and narrow enough
    /// to refuse <c>default(DateOnly)</c> (0001-01-01), which a caller that forgot the month sends.
    /// </summary>
    private static readonly DateOnly Earliest = new(2000, 1, 1), After = new(2100, 1, 1);
}

/// <summary>
/// Settles the customer's billing month under the command's tenant (SPEC.md section 4). It reads the contract, its
/// sites and the month's fixed ratios, and refuses ratios for some sites only or not summing to 1 with
/// <see cref="CommandErrorCode.InvalidRatios"/> (rule E3) before it reads any reading. It then reads, for the plant and
/// each site, the reading of highest version for each half-hour of the month (rule H2), and refuses a month missing any
/// with <see cref="CommandErrorCode.MissingReadings"/> (rule H3). Otherwise Core's month settlement computes the run,
/// and it writes one <c>SettlementRun</c>, one <c>SettlementInterval</c> per half-hour and one <c>Allocation</c> per
/// site per half-hour. An attempt that finds the run written with the command's <see cref="SettlementCommand.WriteKey"/>
/// writes nothing and returns its id.
/// </summary>
public sealed class SettlementCommandHandler(SettlementDbContext context, TimeProvider time)
    : IRequestHandler<SettlementCommand, CommandResult<Guid>>
{
    /// <summary>How many missing readings a <see cref="CommandErrorCode.MissingReadings"/> message names.</summary>
    private const int MissingNamed = 10;

    public async Task<CommandResult<Guid>> Handle(SettlementCommand request, CancellationToken cancellationToken)
    {
        // The run is written with the write key as its id, so finding it means an earlier attempt's commit reached the
        // server. Any run of the tenant with that id counts, whatever its customer and month: a key is one send's.
        if (await context.SettlementRuns.AnyAsync(r => r.Id == request.WriteKey, cancellationToken))
        {
            return request.WriteKey;
        }

        if (!await context.Customers.AnyAsync(c => c.Id == request.CustomerId, cancellationToken))
        {
            return CommandError.NotFound(nameof(Customer), request.CustomerId);
        }

        var month = BillingMonth.FromFirstDay(request.BillingMonth);
        var contract = await context.Contracts.AsNoTracking()
            .SingleOrDefaultAsync(c => c.CustomerId == request.CustomerId, cancellationToken)
            ?? throw new InvalidOperationException(
                $"The customer {request.CustomerId} has no contract; the reference data gives every customer one.");
        var plantCode = await context.Plants.Where(p => p.Id == contract.PlantId).Select(p => p.Code)
            .SingleAsync(cancellationToken);
        var sites = (await context.Sites.AsNoTracking()
                .Where(s => s.ContractId == contract.Id)
                .Select(s => new { s.Id, s.Code })
                .ToListAsync(cancellationToken))
            .OrderBy(s => s.Code, StringComparer.Ordinal)
            .ToList();
        var siteIds = sites.Select(s => s.Id).ToList();
        var codeOf = sites.ToDictionary(s => s.Id, s => s.Code);
        var ratios = await context.FixedRatios.AsNoTracking()
            .Where(r => siteIds.Contains(r.SiteId) && r.BillingMonth == request.BillingMonth)
            .Select(r => new { r.SiteId, r.Ratio })
            .ToListAsync(cancellationToken);

        // Rule E3, before any reading is read: a month whose ratios cannot be applied is refused whatever its readings.
        AllocationRule rule;
        try
        {
            var designated = contract.RemainderSiteId is { } designatedId
                ? codeOf.GetValueOrDefault(designatedId) ?? designatedId.ToString()
                : null;
            rule = new AllocationRule(sites.Select(s => s.Code).ToList(), contract.RemainderMode, designated,
                ratios.ToDictionary(r => codeOf[r.SiteId], r => r.Ratio, StringComparer.Ordinal));
        }
        catch (InvalidAllocationRuleException refused) when (refused.Kind == AllocationRuleRefusal.FixedRatios)
        {
            // Only the ratios' refusal is rule E3's; any other is reference data the rules do not allow, thrown on.
            return new CommandError(CommandErrorCode.InvalidRatios, $"Billing month {month}: {refused.Reason}");
        }

        // The readings in force, one query per record: of each half-hour, the reading with no higher version.
        var from = month.StartUtc;
        var to = month.EndUtc;
        var generation = await context.GenerationReadings.AsNoTracking()
            .Where(r => r.PlantId == contract.PlantId && r.IntervalStartUtc >= from && r.IntervalStartUtc < to)
            .Where(r => !context.GenerationReadings.Any(
                o => o.PlantId == r.PlantId && o.IntervalStartUtc == r.IntervalStartUtc && o.Version > r.Version))
            .Select(r => new { r.IntervalStartUtc, r.EnergyWh })
            .ToDictionaryAsync(r => r.IntervalStartUtc, r => r.EnergyWh, cancellationToken);
        var consumption = await context.ConsumptionReadings.AsNoTracking()
            .Where(r => siteIds.Contains(r.SiteId) && r.IntervalStartUtc >= from && r.IntervalStartUtc < to)
            .Where(r => !context.ConsumptionReadings.Any(
                o => o.SiteId == r.SiteId && o.IntervalStartUtc == r.IntervalStartUtc && o.Version > r.Version))
            .Select(r => new { r.SiteId, r.IntervalStartUtc, r.EnergyWh })
            .ToDictionaryAsync(r => (r.SiteId, r.IntervalStartUtc), r => r.EnergyWh, cancellationToken);

        // Rule H3, over the month's own half-hours, so a reading of another month is never settled under this one.
        var missing = new List<string>(MissingNamed);
        var missingCount = 0;
        var halfHours = new List<HalfHourReadings>(month.HalfHourCount);
        foreach (var start in month.HalfHours())
        {
            if (!generation.TryGetValue(start, out var generated))
            {
                Missing($"plant {plantCode}", start);
            }
            var used = new SiteConsumption[sites.Count];
            for (var i = 0; i < sites.Count; i++)
            {
                if (consumption.TryGetValue((sites[i].Id, start), out var wh))
                {
                    used[i] = new SiteConsumption(sites[i].Code, wh);
                }
                else
                {
                    Missing($"site {sites[i].Code}", start);
                }
            }
            halfHours.Add(new HalfHourReadings(start, generated, used));
        }
        if (missingCount > 0)
        {
            var rest = missingCount - missing.Count;
            var more = rest > 0 ? string.Create(CultureInfo.InvariantCulture, $" and {rest:N0} more") : "";
            return new CommandError(CommandErrorCode.MissingReadings, string.Create(CultureInfo.InvariantCulture,
                $"Billing month {month} has a half-hour without its reading (rule H3); missing: {string.Join(", ", missing)}{more}."));
        }

        var settled = MonthSettlement.Settle(halfHours, rule);
        var siteOf = sites.ToDictionary(s => s.Code, s => s.Id, StringComparer.Ordinal);
        var run = new SettlementRun
        {
            Id = request.WriteKey,
            TenantId = request.TenantId,
            CustomerId = request.CustomerId,
            BillingMonth = request.BillingMonth,
            CreatedAtUtc = time.GetUtcNow().UtcDateTime,
            GenerationWh = settled.GenerationWh,
            SurplusWh = settled.SurplusWh,
        };
        context.SettlementRuns.Add(run);
        context.SettlementIntervals.AddRange(settled.Intervals.Select(i => new SettlementInterval
        {
            Id = Guid.NewGuid(),
            TenantId = request.TenantId,
            SettlementRunId = run.Id,
            IntervalStartUtc = i.IntervalStartUtc,
            GenerationWh = i.GenerationWh,
            SurplusWh = i.SurplusWh,
        }));
        context.Allocations.AddRange(settled.Allocations.Select(a => new Allocation
        {
            Id = Guid.NewGuid(),
            TenantId = request.TenantId,
            SettlementRunId = run.Id,
            SiteId = siteOf[a.SiteCode],
            IntervalStartUtc = a.IntervalStartUtc,
            ConsumptionWh = a.ConsumptionWh,
            PpaWh = a.PpaWh,
            TopUpWh = a.TopUpWh,
        }));
        await context.SaveChangesAsync(cancellationToken);
        return run.Id;

        void Missing(string source, DateTime start)
        {
            missingCount++;
            if (missing.Count < MissingNamed)
            {
                missing.Add(string.Create(CultureInfo.InvariantCulture, $"{source} at {start:yyyy-MM-dd'T'HH:mm:ss'Z'}"));
            }
        }
    }
}
