using System.Globalization;
using FsCheck;
using FsCheck.Fluent;
using PpaSettlement.Core;
using PpaSettlement.Core.Energy;
using FSharpGen = FsCheck.FSharp.Gen;

namespace PpaSettlement.Tests.Energy;

/// <summary>
/// One generated half-hour: a contract's rule for the month, the plant's output G, and each site's consumption, in
/// the order the sites are given. Its text names every input, so a failing case can be read back.
/// </summary>
public sealed record AllocationCase(AllocationRule Rule, long GenerationWh, SiteConsumption[] Consumption)
{
    public long TotalConsumptionWh => Consumption.Sum(c => c.ConsumptionWh);

    public HalfHourAllocation Allocate() => HalfHourPipeline.Allocate(GenerationWh, Consumption, Rule);

    public override string ToString()
    {
        var ratios = Rule.FixedRatios is { } fixedRatios
            ? string.Join(", ", fixedRatios.Select(r => $"{r.Key} {r.Value.ToString(CultureInfo.InvariantCulture)}"))
            : "none";
        var sites = string.Join(", ", Consumption.Select(c => $"{c.SiteCode} {c.ConsumptionWh}"));
        return $"G {GenerationWh}; C [{sites}]; {Rule.Mode}, designated {Rule.DesignatedSiteCode ?? "none"}; "
            + $"ratios [{ratios}]";
    }
}

/// <summary>
/// The energy properties' generators. Each property is given its own <see cref="Arbitrary{T}"/> through
/// <c>Prop.ForAll</c>; nothing is registered for the test process, which the property tests share with the host's.
/// </summary>
internal static class EnergyGenerators
{
    public const int MaxSites = 6;

    private const long Million = 1_000_000;

    /// <summary>
    /// Codes whose ordinal order differs from a culture's ("B" &lt; "Z" &lt; "a" ordinally; "a" &lt; "B" in most
    /// cultures) and from numeric order ("S10" &lt; "S2"), so a tie broken by anything but ordinal order shows.
    /// </summary>
    private static readonly string[] CodePool = ["S01", "S02", "S03", "S1", "S10", "S2", "a", "B", "b", "Z", "s01"];

    /// <summary>One to six distinct site codes, in a random order.</summary>
    private static readonly Gen<string[]> SiteCodes =
        from count in Gen.Choose(1, MaxSites)
        from shuffled in Gen.Shuffle(CodePool)
        select shuffled.Take(count).ToArray();

    /// <summary>
    /// Consumption for <paramref name="count"/> sites whose sum fits a long, from one of five shapes: all 0 (ΣC = 0);
    /// small values from 0 to 10, which repeat and so tie; one value shared by every site (ties), sometimes with some
    /// sites at 0; each site from 0, small or large; and each up to long's range divided by the site count.
    /// </summary>
    private static Gen<long[]> Consumptions(int count)
    {
        var bound = long.MaxValue / count;
        var small = Gen.Choose(0, 10).Select(v => (long)v);
        var any = Gen.Frequency(
            (2, Gen.Constant(0L)),
            (3, Gen.Choose(1, 1000).Select(v => (long)v)),
            (1, FSharpGen.Choose64(0, bound)));
        var equal =
            from value in Gen.Frequency((3, Gen.Choose(1, 1000).Select(v => (long)v)), (1, FSharpGen.Choose64(1, bound)))
            from zeros in Gen.ArrayOf(Gen.Frequency((3, Gen.Constant(false)), (1, Gen.Constant(true))), count)
            select zeros.Select(zero => zero ? 0L : value).ToArray();
        return Gen.Frequency(
            (1, Gen.Constant(new long[count])),
            (3, Gen.ArrayOf(small, count)),
            (3, equal),
            (3, Gen.ArrayOf(any, count)),
            (2, Gen.ArrayOf(FSharpGen.Choose64(0, bound), count)));
    }

    /// <summary>
    /// G against ΣC: 0; exactly ΣC; anywhere below it; one to three Wh below it; one to three Wh above it; anywhere
    /// above it; and anywhere in long's range. A case that would leave long's range falls back to ΣC.
    /// </summary>
    private static Gen<long> Generation(long total)
    {
        var room = long.MaxValue - total;
        return Gen.Frequency(
            (1, Gen.Constant(0L)),
            (2, Gen.Constant(total)),
            (3, FSharpGen.Choose64(0, total)),
            (2, Gen.Choose(1, 3).Select(d => Math.Max(0, total - d))),
            (2, Gen.Choose(1, 3).Select(d => d <= room ? total + d : total)),
            (3, room > 0 ? FSharpGen.Choose64(1, room).Select(d => total + d) : Gen.Constant(total)),
            (1, FSharpGen.Choose64(0, long.MaxValue)));
    }

    /// <summary>G from 0 up to ΣC, with ΣC itself often: a half-hour in which every site is short or exactly met.</summary>
    private static Gen<long> GenerationUpToConsumption(long total) =>
        Gen.Frequency((3, FSharpGen.Choose64(0, total)), (1, Gen.Constant(total)), (1, Gen.Constant(0L)));

    /// <summary>
    /// Ratios of six decimals summing to exactly 1: a million millionths cut at random points, so ratios of 0 and of 1
    /// occur when cuts meet or fall on an end.
    /// </summary>
    private static Gen<decimal[]> Ratios(int count)
    {
        var cut = Gen.Frequency(
            (6, Gen.Choose(0, (int)Million)),
            (1, Gen.Constant(0)),
            (1, Gen.Constant((int)Million)));
        return Gen.ArrayOf(cut, count - 1).Select(cuts =>
        {
            long[] bounds = [0, .. cuts.Select(c => (long)c).Order(), Million];
            return bounds.Zip(bounds.Skip(1)).Select(p => (p.Second - p.First) / (decimal)Million).ToArray();
        });
    }

    /// <summary>A rule for the codes: either remainder mode, the designated site at any position in the order given.</summary>
    private static Gen<AllocationRule> Rules(string[] codes, bool fixedRatios) =>
        from mode in Gen.Elements(RemainderMode.LargestRemainder, RemainderMode.DesignatedSite)
        from designated in Gen.Choose(0, codes.Length - 1)
        from ratios in fixedRatios ? Ratios(codes.Length) : Gen.Constant(Array.Empty<decimal>())
        select new AllocationRule(codes, mode, mode == RemainderMode.DesignatedSite ? codes[designated] : null,
            fixedRatios ? codes.Zip(ratios).ToDictionary(p => p.First, p => p.Second) : null);

    private static Gen<AllocationCase> Cases(bool fixedRatios, Func<AllocationRule, bool>? keep = null,
        Func<long, Gen<long>>? generation = null) =>
        from codes in SiteCodes
        from rule in Rules(codes, fixedRatios).Where(r => keep?.Invoke(r) ?? true)
        from consumption in Consumptions(codes.Length)
        from generationWh in (generation ?? Generation)(consumption.Sum())
        select new AllocationCase(rule, generationWh,
            [.. codes.Zip(consumption, (code, wh) => new SiteConsumption(code, wh))]);

    private static readonly Gen<AllocationCase> ProportionalCases = Cases(fixedRatios: false);

    private static readonly Gen<AllocationCase> FixedCases = Cases(fixedRatios: true);

    private static readonly Gen<AllocationCase> AnyCases = Gen.OneOf(ProportionalCases, FixedCases);

    /// <summary>Any half-hour: proportional or fixed, either remainder mode.</summary>
    public static readonly Arbitrary<AllocationCase> Any = AnyCases.ToArbitrary();

    /// <summary>A proportional month under largest remainder.</summary>
    public static readonly Arbitrary<AllocationCase> ProportionalLargestRemainder = Cases(false,
            r => r.Mode == RemainderMode.LargestRemainder)
        .ToArbitrary();

    /// <summary>A fixed-ratio month, either remainder mode.</summary>
    public static readonly Arbitrary<AllocationCase> Fixed = FixedCases.ToArbitrary();

    /// <summary>Any half-hour under <see cref="RemainderMode.LargestRemainder"/>.</summary>
    public static readonly Arbitrary<AllocationCase> LargestRemainder = Gen.OneOf(
            Cases(false, r => r.Mode == RemainderMode.LargestRemainder),
            Cases(true, r => r.Mode == RemainderMode.LargestRemainder))
        .ToArbitrary();

    /// <summary>Any half-hour under <see cref="RemainderMode.DesignatedSite"/>.</summary>
    public static readonly Arbitrary<AllocationCase> DesignatedSite = Gen.OneOf(
            Cases(false, r => r.Mode == RemainderMode.DesignatedSite),
            Cases(true, r => r.Mode == RemainderMode.DesignatedSite))
        .ToArbitrary();

    /// <summary>A proportional month under largest remainder, with G at most ΣC.</summary>
    public static readonly Arbitrary<AllocationCase> ProportionalShort = Cases(false,
            r => r.Mode == RemainderMode.LargestRemainder, GenerationUpToConsumption)
        .ToArbitrary();

    /// <summary>Any half-hour with one site, picked at random, set to consume nothing.</summary>
    public static readonly Arbitrary<AllocationCase> WithAnIdleSite = (
            from c in AnyCases
            from idle in Gen.Choose(0, c.Consumption.Length - 1)
            select c with
            {
                Consumption = [.. c.Consumption.Select((s, i) => i == idle ? s with { ConsumptionWh = 0 } : s)],
            })
        .ToArbitrary();

    /// <summary>A fixed-ratio half-hour, and a second consumption for the same sites, generated on its own.</summary>
    public static readonly Arbitrary<(AllocationCase Case, SiteConsumption[] Other)> FixedWithOtherConsumption = (
            from c in FixedCases
            from other in Consumptions(c.Consumption.Length)
            select (c, c.Consumption.Zip(other, (s, wh) => s with { ConsumptionWh = wh }).ToArray()))
        .ToArbitrary();

    /// <summary>
    /// A proportional half-hour of two sites or more that all consume the same: every remainder is equal, so whenever
    /// G is not a multiple of the site count some sites, but not all, take a leftover Wh, by code alone.
    /// </summary>
    private static readonly Gen<AllocationCase> TiedCases =
        from c in ProportionalCases.Where(c => c.Consumption.Length >= 2)
        from consumed in Gen.Choose(1, 1000)
        from generationWh in Gen.Choose(0, 100_000)
        select c with
        {
            GenerationWh = generationWh,
            Consumption = [.. c.Consumption.Select(s => s with { ConsumptionWh = consumed })],
        };

    /// <summary>
    /// Any half-hour, half of them tied (<see cref="TiedCases"/>), and the same contract with its sites and their
    /// consumption given in another order.
    /// </summary>
    public static readonly Arbitrary<(AllocationCase Case, AllocationCase Reordered)> Reordered = (
            from c in Gen.OneOf(AnyCases, TiedCases)
            from sites in Gen.Shuffle(c.Consumption)
            from codes in Gen.Shuffle(c.Rule.SiteCodes.ToArray())
            select (c, c with
            {
                Rule = new AllocationRule(codes, c.Rule.Mode, c.Rule.DesignatedSiteCode, c.Rule.FixedRatios),
                Consumption = sites,
            }))
        .ToArbitrary();

    private static readonly DateTime FirstStart = new(2000, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    /// <summary>
    /// A month's half-hours under any rule: one to 48 consecutive half-hours, or a whole 30-day month of 1,440,
    /// starting at any half-hour from 2000 on. Each value is bounded so every month total fits a long: a consumption
    /// up to long's range over eight times the count, G from 0 up to ΣC and past it by as much again.
    /// </summary>
    public static readonly Arbitrary<MonthCase> Months = (
            from codes in SiteCodes
            from fixedRatios in Gen.Elements(false, true)
            from rule in Rules(codes, fixedRatios)
            from count in Gen.Frequency((6, Gen.Choose(1, 48)), (1, Gen.Constant(30 * 48)))
            from first in Gen.Choose(0, 400_000)
            from halfHours in Gen.ArrayOf(MonthHalfHour(codes, long.MaxValue / count / 8), count)
            select new MonthCase(rule, [.. halfHours.Select((h, i) => h with
            {
                IntervalStartUtc = FirstStart + (first + i) * TimeSpan.FromMinutes(30),
            })]))
        .ToArbitrary();

    /// <summary>One half-hour of a month, its start set by <see cref="Months"/>; each consumption at most the bound.</summary>
    private static Gen<HalfHourReadings> MonthHalfHour(string[] codes, long bound) =>
        from consumption in Gen.ArrayOf(Gen.Frequency(
            (2, Gen.Constant(0L)),
            (4, Gen.Choose(0, 1000).Select(v => Math.Min(v, bound))),
            (2, FSharpGen.Choose64(0, bound))), codes.Length)
        let total = consumption.Sum()
        from generationWh in Gen.Frequency(
            (1, Gen.Constant(0L)),
            (2, FSharpGen.Choose64(0, total)),
            (1, Gen.Constant(total)),
            (2, FSharpGen.Choose64(total, total + bound)))
        select new HalfHourReadings(default, generationWh,
            [.. codes.Zip(consumption, (code, wh) => new SiteConsumption(code, wh))]);
}

/// <summary>A generated month: a contract's rule and its half-hours. Its text names the rule and the size.</summary>
public sealed record MonthCase(AllocationRule Rule, HalfHourReadings[] HalfHours)
{
    public MonthSettlement Settle() => MonthSettlement.Settle(HalfHours, Rule);

    public override string ToString() =>
        $"{HalfHours.Length} half-hours from {HalfHours[0].IntervalStartUtc:o}; sites "
        + $"{string.Join(", ", Rule.SiteCodes)}; {Rule.Mode}; fixed ratios {(Rule.FixedRatios is null ? "none" : "set")}";
}

/// <summary>
/// Each site's exact entitlement e_i as a fraction over one denominator, computed from SPEC.md section 4's formulas
/// in whole numbers: proportional, e_i = G × C_i / ΣC (0 when ΣC = 0); fixed, e_i = G × (r_i × 10^6) / 10^6. From it,
/// f_i = floor(e_i) and the fractional part's numerator.
/// </summary>
internal sealed record Exact(Int128[] Numerators, Int128 Denominator)
{
    public static Exact Of(AllocationCase c)
    {
        if (c.Rule.FixedRatios is { } ratios)
        {
            return new Exact(
                [.. c.Consumption.Select(s => (Int128)c.GenerationWh * (long)(ratios[s.SiteCode] * 1_000_000m))],
                1_000_000);
        }
        var total = c.TotalConsumptionWh;
        return total == 0
            ? new Exact([.. c.Consumption.Select(_ => Int128.Zero)], 1)
            : new Exact([.. c.Consumption.Select(s => (Int128)c.GenerationWh * s.ConsumptionWh)], total);
    }

    public long Floor(int i) => (long)(Numerators[i] / Denominator);

    public Int128 Fraction(int i) => Numerators[i] % Denominator;

    /// <summary>Σ e_i, a whole number of Wh: G, or 0 in a proportional half-hour with no consumption.</summary>
    public long Sum => (long)(Numerators.Aggregate(Int128.Zero, (a, b) => a + b) / Denominator);
}
