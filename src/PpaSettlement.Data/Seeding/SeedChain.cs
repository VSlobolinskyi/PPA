using MediatR;
using Microsoft.Extensions.DependencyInjection;
using PpaSettlement.Core.Time;
using PpaSettlement.Data.Commands;
using PpaSettlement.Data.Entities;

namespace PpaSettlement.Data.Seeding;

/// <summary>
/// One step of the seed job done: the tenant it was for (none for the reference data), the step and its result. For a
/// scenario's chain (<see cref="ScenarioLoader"/>), <see cref="TenantKey"/> holds the scenario's name.
/// </summary>
public sealed record SeedStep(string? TenantKey, string Step, string Result);

/// <summary>
/// A step of the seed's chain failed with its command's typed error. The steps before it are committed, each by its own
/// command; the database then holds a tenant, so a later seed run on it writes nothing (SPEC.md section 2). A
/// scenario's chain (<see cref="ScenarioLoader"/>) fails with it too.
/// </summary>
public sealed class SeedStepFailedException(string tenantKey, string step, CommandError error)
    : Exception($"The seed's step {step} for {tenantKey} failed: {error}")
{
    /// <summary>The key of the tenant whose chain failed; for a scenario's chain, the scenario's name.</summary>
    public string TenantKey { get; } = tenantKey;

    public string Step { get; } = step;

    public CommandError Error { get; } = error;
}

/// <summary>
/// The seed job (SPEC.md section 2, "The seed job"): the reference data (<see cref="ReferenceDataSeed"/>), then each
/// tenant's whole chain through the four commands: a month of readings, its settlement, invoice and approval, then one
/// corrected reading and the correction's run, invoice and approval (rule I5). The seed job's console and the
/// integration tests' fixture both run it, so the shared test database holds what a deployment's seed writes.
/// <para>
/// Each command is sent on its own, through the mediator, in a scope of its own, on the context the caller registered:
/// the seed job's is on the retrying strategy of <see cref="Resilience.RetryPolicy.Seed"/>. The chain adds no
/// transaction and no execution strategy of its own around the commands: each runs in its own frame, at its own
/// isolation, and a deadlock's victim is run again from the start by that frame's retriable unit. Inside an outer
/// transaction or an outer strategy's operation, the frame's strategy would not retry, and the deadlock would be
/// answered <see cref="CommandErrorCode.ConcurrentWrite"/>.
/// </para>
/// <para>
/// The readings come from a fixed formula (<see cref="GenerationWh"/>, <see cref="ConsumptionWh"/>), whole numbers
/// only, with no random number and no clock, so every run on every machine writes the same values, and the runs and
/// invoices the pinned-run tests hold come out the same.
/// </para>
/// </summary>
public static class SeedChain
{
    /// <summary>The name the seed's approvals carry.</summary>
    public const string Approver = "Seed Approver (synthetic)";

    /// <summary>The site whose reading the chain corrects.</summary>
    public const string CorrectedSiteCode = "S02";

    /// <summary>
    /// The half-hour corrected: 12:00 JST on 2026-11-15, at the day's peak of generation. Chosen so that the plant's
    /// output covers every site's consumption at it, before and after the correction, under both tenants' rules: for
    /// tenant A G ≥ ΣC (3,744 Wh against 1,450 before and 1,200 after), and for tenant B each site's fixed-ratio share
    /// (1,873, 1,123 and 748 Wh) at least its consumption. So each site is allocated its own consumption there, and
    /// the correction moves only the corrected site's numbers and the surplus. Tenant A allocates in proportion to
    /// consumption (largest remainder), so at a half-hour where demand exceeded generation a changed consumption would
    /// move every site's share.
    /// </summary>
    public static readonly DateTime CorrectedIntervalUtc = new(2026, 11, 15, 3, 0, 0, DateTimeKind.Utc);

    /// <summary>
    /// The corrected value, at version 2: below the formula's 790 Wh, so the site stays covered after the correction
    /// (<see cref="CorrectedIntervalUtc"/>).
    /// </summary>
    public const long CorrectedWh = 540;

    /// <summary>
    /// The plant's output in the half-hour starting <paramref name="startUtc"/>: none from 18:00 to 06:00 JST, and from
    /// 06:00 a curve peaking at noon, its height varying over a five-day cycle. A whole number of Wh.
    /// </summary>
    public static long GenerationWh(DateTime startUtc)
    {
        var (day, slot) = JstDayAndSlot(startUtc);
        return slot is >= 12 and < 36 ? 2L * (slot - 11) * (36 - slot) * (8 + day % 5) : 0;
    }

    /// <summary>
    /// The consumption of the site numbered <paramref name="site"/> (0 for S01, 1 for S02, 2 for S03) in the half-hour
    /// starting <paramref name="startUtc"/>: a base load of 400, 700 or 200 Wh and up to 110 Wh more, in steps of 10
    /// that move with the half-hour, the site and the day. A whole number of Wh.
    /// </summary>
    public static long ConsumptionWh(int site, DateTime startUtc)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(site);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(site, BaseLoadWh.Length);
        var (day, slot) = JstDayAndSlot(startUtc);
        return BaseLoadWh[site] + 10L * ((slot + 7 * site + day) % 12);
    }

    private static readonly long[] BaseLoadWh = [400, 700, 200];

    /// <summary>The JST day of the month, from 0, and the half-hour of that day, from 0 (rule H1: JST is UTC+9).</summary>
    private static (int Day, int Slot) JstDayAndSlot(DateTime startUtc)
    {
        var local = startUtc + Jst.Offset;
        return (local.Day - 1, local.Hour * 2 + local.Minute / 30);
    }

    /// <summary>
    /// <see cref="RunAsync(IServiceScopeFactory, TimeSpan, Action{SeedStep}?, CancellationToken)"/>, waiting at most
    /// <see cref="ReferenceDataSeed.DefaultLockTimeout"/> for another run's lock.
    /// </summary>
    public static Task<SeedResult> RunAsync(
        IServiceScopeFactory scopes, Action<SeedStep>? onStep, CancellationToken cancellationToken) =>
        RunAsync(scopes, ReferenceDataSeed.DefaultLockTimeout, onStep, cancellationToken);

    /// <summary>
    /// The whole seed on a migrated database: the reference data, and only when that answers
    /// <see cref="SeedResult.Written"/>, each tenant's chain. A run whose reference data finds a tenant writes no chain:
    /// the reference data's lock is released at its commit, before the chain starts, so of two runs at once only the one
    /// that wrote the reference data writes the chain. <paramref name="scopes"/> gives a scope per command, holding a
    /// <see cref="SettlementDbContext"/> and the commands (<see cref="CommandRegistration.AddSettlementCommands"/>).
    /// Each step done is reported to <paramref name="onStep"/>. A command's typed error throws
    /// <see cref="SeedStepFailedException"/>, naming the step.
    /// </summary>
    public static async Task<SeedResult> RunAsync(
        IServiceScopeFactory scopes, TimeSpan lockTimeout, Action<SeedStep>? onStep, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(scopes);
        SeedResult reference;
        await using (var scope = scopes.CreateAsyncScope())
        {
            var context = scope.ServiceProvider.GetRequiredService<SettlementDbContext>();
            reference = await ReferenceDataSeed.RunAsync(context, lockTimeout, cancellationToken);
        }
        onStep?.Invoke(new SeedStep(null, "reference data", reference == SeedResult.Written
            ? "written"
            : "the database already holds a tenant; nothing written, and the chain not written"));
        if (reference != SeedResult.Written)
        {
            return reference;
        }

        var data = ReferenceDataSeed.Build();
        foreach (var tenant in data.Tenants.OrderBy(t => t.Key, StringComparer.Ordinal))
        {
            await RunTenantAsync(scopes, data, tenant, onStep, cancellationToken);
        }
        return SeedResult.Written;
    }

    /// <summary>One tenant's chain, each command sent on its own, in order.</summary>
    private static Task RunTenantAsync(IServiceScopeFactory scopes, ReferenceData data, Tenant tenant,
        Action<SeedStep>? onStep, CancellationToken cancellationToken)
    {
        var (customer, plant, sites) = TenantRows(data, tenant.Id);
        var corrected = sites.Single(s => s.Code == CorrectedSiteCode);
        return RunChainAsync(scopes, tenant.Id, tenant.Key, customer.Id, plant.Id, sites.Select(s => s.Id).ToList(),
            corrected.Id, onStep, cancellationToken);
    }

    /// <summary>
    /// A tenant's customer, plant and sites in <paramref name="data"/>, the sites in the order of their codes
    /// (ordinal): the rows its chain is sent for.
    /// </summary>
    internal static (Customer Customer, Plant Plant, List<Site> Sites) TenantRows(ReferenceData data, Guid tenantId)
    {
        var customer = data.Customers.Single(c => c.TenantId == tenantId);
        var plant = data.Plants.Single(p => p.TenantId == tenantId);
        var sites = data.Sites.Where(s => s.TenantId == tenantId).OrderBy(s => s.Code, StringComparer.Ordinal).ToList();
        return (customer, plant, sites);
    }

    /// <summary>
    /// The chain for one customer under <paramref name="tenantId"/>, each command sent on its own, in order: a month of
    /// readings, its settlement, invoice and approval, then the corrected reading of <paramref name="correctedSiteId"/>
    /// and the correction's run, invoice and approval (rule I5). <paramref name="siteIds"/> are the customer's sites in
    /// the order of their seeded codes, the first read as S01's consumption. Both the seed and a scenario
    /// (<see cref="ScenarioLoader"/>) send it; <paramref name="label"/> names the run in each step reported and in a
    /// failure: the tenant's key for the seed, the scenario's name for a scenario.
    /// </summary>
    internal static async Task RunChainAsync(IServiceScopeFactory scopes, Guid tenantId, string label, Guid customerId,
        Guid plantId, IReadOnlyList<Guid> siteIds, Guid correctedSiteId, Action<SeedStep>? onStep,
        CancellationToken cancellationToken)
    {
        var month = BillingMonth.FromFirstDay(ReferenceDataSeed.BillingMonth);

        var values = month.HalfHours()
            .SelectMany(start => siteIds
                .Select((site, i) => new ReadingValue(ReadingSource.Site, site, start, ConsumptionWh(i, start)))
                .Prepend(new ReadingValue(ReadingSource.Plant, plantId, start, GenerationWh(start))))
            .ToList();
        await SendAsync(scopes, label, "readings", new ReadingCommand(tenantId, values),
            count => $"{count} written", onStep, cancellationToken);
        var run = await SendAsync(scopes, label, "settlement",
            new SettlementCommand(tenantId, customerId, month.FirstDay), id => $"run {id}", onStep, cancellationToken);
        var invoice = await SendAsync(scopes, label, "invoicing", new InvoicingCommand(tenantId, run),
            id => $"invoice {id}", onStep, cancellationToken);
        await SendAsync(scopes, label, "approval", new ApprovalCommand(tenantId, invoice, Approver),
            id => $"approval {id}", onStep, cancellationToken);

        // Rule I5: the corrected value, a new version, then the month settled again, its correction and its approval.
        await SendAsync(scopes, label, "corrected reading",
            new ReadingCommand(tenantId, [new ReadingValue(ReadingSource.Site, correctedSiteId, CorrectedIntervalUtc, CorrectedWh)]),
            count => $"{count} written", onStep, cancellationToken);
        var correctionRun = await SendAsync(scopes, label, "settlement of the correction",
            new SettlementCommand(tenantId, customerId, month.FirstDay), id => $"run {id}", onStep, cancellationToken);
        var correction = await SendAsync(scopes, label, "invoicing of the correction",
            new InvoicingCommand(tenantId, correctionRun), id => $"invoice {id}", onStep, cancellationToken);
        await SendAsync(scopes, label, "approval of the correction",
            new ApprovalCommand(tenantId, correction, Approver), id => $"approval {id}", onStep, cancellationToken);
    }

    /// <summary>Sends one command in a scope of its own; its typed error ends the seed, naming the step.</summary>
    private static async Task<T> SendAsync<T>(IServiceScopeFactory scopes, string tenantKey, string step,
        ISettlementCommand<T> command, Func<T, string> describe, Action<SeedStep>? onStep,
        CancellationToken cancellationToken)
    {
        CommandResult<T> result;
        await using (var scope = scopes.CreateAsyncScope())
        {
            result = await scope.ServiceProvider.GetRequiredService<IMediator>().Send(command, cancellationToken);
        }
        if (result.Error is { } error)
        {
            throw new SeedStepFailedException(tenantKey, step, error);
        }
        onStep?.Invoke(new SeedStep(tenantKey, step, describe(result.Value)));
        return result.Value;
    }
}
