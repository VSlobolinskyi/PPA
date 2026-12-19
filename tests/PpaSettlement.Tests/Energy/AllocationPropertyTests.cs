using FsCheck;
using FsCheck.Fluent;
using FsCheck.Xunit;
using PpaSettlement.Core.Energy;

namespace PpaSettlement.Tests.Energy;

/// <summary>
/// Rules E1 to E6 of SPEC.md section 4 over generated half-hours: one to six sites, G from 0 to long's range, both
/// remainder modes, proportional and fixed-ratio months (<see cref="EnergyGenerators"/> says what each generator
/// reaches). Every quantity is a <see cref="long"/>, so "whole Wh" holds by type; the properties check the rest.
/// </summary>
[Trait("Kind", "property")]
public sealed class AllocationPropertyTests
{
    /// <summary>E1: for each half-hour, Σ a_i + S = G.</summary>
    [Property]
    public Property EnergyConservedPerHalfHour() => Prop.ForAll(EnergyGenerators.Any, c =>
    {
        var result = c.Allocate();
        return result.Sites.Sum(s => s.PpaWh) + result.SurplusWh == c.GenerationWh
            && result.GenerationWh == c.GenerationWh;
    });

    /// <summary>E1: every a_i, t_i and S is a whole number of Wh, 0 or more, and t_i = C_i − a_i.</summary>
    [Property]
    public Property AllQuantitiesWholeAndNonNegative() => Prop.ForAll(EnergyGenerators.Any, c =>
    {
        var result = c.Allocate();
        return result.SurplusWh >= 0
            && result.Sites.All(s => s.UncappedWh >= 0 && s.PpaWh >= 0 && s.TopUpWh >= 0
                && s.TopUpWh == s.ConsumptionWh - s.PpaWh);
    });

    /// <summary>
    /// E2: in a proportional month with largest remainder, before the cap, |a'_i − e_i| &lt; 1 for every site, with
    /// e_i = G × C_i / ΣC compared exactly: |a'_i × ΣC − G × C_i| &lt; ΣC. If ΣC = 0, every a'_i is 0.
    /// </summary>
    [Property]
    public Property ProportionalShareWithinOneWh() => Prop.ForAll(EnergyGenerators.ProportionalLargestRemainder, c =>
    {
        var result = c.Allocate();
        var exact = Exact.Of(c);
        return result.Sites.Select((s, i) => Int128.Abs(s.UncappedWh * exact.Denominator - exact.Numerators[i]))
            .All(distance => distance < exact.Denominator);
    });

    /// <summary>E2: a site that consumed nothing in a half-hour receives nothing (C_i = 0 gives a_i = 0).</summary>
    [Property]
    public Property NoConsumptionNoShare() => Prop.ForAll(EnergyGenerators.WithAnIdleSite, c =>
        c.Allocate().Sites.Where(s => s.ConsumptionWh == 0).All(s => s.PpaWh == 0 && s.TopUpWh == 0));

    /// <summary>
    /// E3: in a fixed-ratio month, a'_i depends only on G, the ratios, the remainder mode, the designated site and the
    /// site codes, never on any site's consumption: another consumption for the same sites gives the same a'_i.
    /// </summary>
    [Property]
    public Property FixedShareIgnoresOtherConsumption() => Prop.ForAll(EnergyGenerators.FixedWithOtherConsumption,
        pair =>
        {
            var first = pair.Case.Allocate();
            var second = (pair.Case with { Consumption = pair.Other }).Allocate();
            return first.Sites.Select(s => s.UncappedWh).SequenceEqual(second.Sites.Select(s => s.UncappedWh));
        });

    /// <summary>E4: Σ a'_i = Σ e_i exactly, under either mode, in either kind of month.</summary>
    [Property]
    public Property IntegeriseSumsExactly() => Prop.ForAll(EnergyGenerators.Any, c =>
    {
        var result = c.Allocate();
        var exact = Exact.Of(c);
        var sum = result.Sites.Aggregate(Int128.Zero, (total, s) => total + s.UncappedWh);
        return sum * exact.Denominator == exact.Numerators.Aggregate(Int128.Zero, (a, b) => a + b);
    });

    /// <summary>
    /// E4: under largest remainder every a'_i is f_i or f_i + 1, and the leftover Wh go to the largest fractional
    /// parts, ties to the lower <c>Site.Code</c> by ordinal order: no site left at f_i has a larger fractional part,
    /// or an equal one and a lower code, than a site given f_i + 1.
    /// </summary>
    [Property]
    public Property LargestRemainderWithinOne() => Prop.ForAll(EnergyGenerators.LargestRemainder, c =>
    {
        var result = c.Allocate();
        var exact = Exact.Of(c);
        var sites = result.Sites.Select((s, i) => (s.SiteCode, Extra: s.UncappedWh - exact.Floor(i),
            Fraction: exact.Fraction(i))).ToList();
        var raised = sites.Where(s => s.Extra == 1).ToList();
        var left = sites.Where(s => s.Extra == 0).ToList();
        return raised.Count + left.Count == sites.Count
            && raised.All(up => left.All(down => up.Fraction > down.Fraction
                || (up.Fraction == down.Fraction && string.CompareOrdinal(up.SiteCode, down.SiteCode) < 0)));
    });

    /// <summary>
    /// E4: under the designated-site mode every other site gets exactly f_i, and the designated site gets Σ e_i minus
    /// their sum.
    /// </summary>
    [Property]
    public Property DesignatedSiteTakesWholeRemainder() => Prop.ForAll(EnergyGenerators.DesignatedSite, c =>
    {
        var result = c.Allocate();
        var exact = Exact.Of(c);
        var others = result.Sites.Select((s, i) => (s, i)).Where(p => p.s.SiteCode != c.Rule.DesignatedSiteCode)
            .ToList();
        var designated = result.Sites.Single(s => s.SiteCode == c.Rule.DesignatedSiteCode);
        return others.All(p => p.s.UncappedWh == exact.Floor(p.i))
            && designated.UncappedWh == exact.Sum - others.Sum(p => exact.Floor(p.i));
    });

    /// <summary>
    /// E4: the result does not change with the order the sites are loaded in: the same contract, its sites listed in
    /// another order and their consumption given in another, gives each site the same a'_i, a_i and t_i, and the same S.
    /// </summary>
    [Property]
    public Property ResultIndependentOfSiteOrder() => Prop.ForAll(EnergyGenerators.Reordered, pair =>
    {
        var first = pair.Case.Allocate();
        var second = pair.Reordered.Allocate();
        var bySite = second.Sites.ToDictionary(s => s.SiteCode, StringComparer.Ordinal);
        return first.SurplusWh == second.SurplusWh && first.Sites.All(s => bySite[s.SiteCode] == s);
    });

    /// <summary>E5: 0 ≤ a_i ≤ C_i, for every site and half-hour.</summary>
    [Property]
    public Property ShareCappedAtConsumption() => Prop.ForAll(EnergyGenerators.Any, c =>
        c.Allocate().Sites.All(s => s.PpaWh >= 0 && s.PpaWh <= s.ConsumptionWh));

    /// <summary>E5: in a proportional month with largest remainder, G ≤ ΣC implies S = 0.</summary>
    [Property]
    public Property NoSurplusWhileSitesShort() => Prop.ForAll(EnergyGenerators.ProportionalShort, c =>
        c.Allocate().SurplusWh == 0);

    /// <summary>
    /// E6: under fixed ratios, what a site receives above its consumption goes straight to surplus, never to another
    /// site that is still short: each site receives min(a'_i, C_i), never more than its own a'_i, and S is the sum of
    /// the sites' excesses, Σ max(a'_i − C_i, 0).
    /// </summary>
    [Property]
    public Property FixedRatioExcessGoesToSurplus() => Prop.ForAll(EnergyGenerators.Fixed, c =>
    {
        var result = c.Allocate();
        return result.Sites.All(s => s.PpaWh == Math.Min(s.UncappedWh, s.ConsumptionWh))
            && result.SurplusWh == result.Sites.Sum(s => Math.Max(s.UncappedWh - s.ConsumptionWh, 0));
    });
}
