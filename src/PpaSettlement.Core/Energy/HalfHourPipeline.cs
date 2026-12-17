namespace PpaSettlement.Core.Energy;

/// <summary>
/// One half-hour's split of the plant's output G across the contract's sites, in SPEC.md section 4's three steps:
/// entitle (rule E2 or E3), integerise (rule E4), cap (rules E5 to E7). All energy is whole Wh in <see cref="long"/>;
/// nothing is rounded but by rule E4.
/// </summary>
public static class HalfHourPipeline
{
    /// <summary>
    /// Splits <paramref name="generationWh"/> across the sites of <paramref name="rule"/>, given each site's
    /// consumption, and answers each site's a'_i, a_i and t_i, in the order given, and the surplus S.
    /// </summary>
    /// <exception cref="ArgumentException">
    /// G or a consumption is below 0; <paramref name="consumption"/> does not name each of the rule's sites exactly once;
    /// or the sites' consumption sums beyond <see cref="long"/>.
    /// </exception>
    public static HalfHourAllocation Allocate(long generationWh, IReadOnlyList<SiteConsumption> consumption,
        AllocationRule rule)
    {
        ArgumentNullException.ThrowIfNull(consumption);
        ArgumentNullException.ThrowIfNull(rule);
        ArgumentOutOfRangeException.ThrowIfNegative(generationWh);
        var totalConsumption = CheckConsumption(consumption, rule);

        var count = consumption.Count;
        var codes = new string[count];
        var floors = new long[count];
        for (var i = 0; i < count; i++)
        {
            codes[i] = consumption[i].SiteCode;
        }

        // Steps 1 and 2: entitle, then integerise by the contract's remainder mode.
        var uncapped = rule.FixedRatios is { } ratios
            ? IntegeriseFixed(generationWh, codes, ratios, floors, rule)
            : IntegeriseProportional(generationWh, codes, consumption, totalConsumption, floors, rule);

        // Step 3: cap each share at the site's consumption; what is left of G is surplus (rules E5, E6, E7).
        var shares = new SiteShare[count];
        long allocated = 0;
        for (var i = 0; i < count; i++)
        {
            var consumed = consumption[i].ConsumptionWh;
            var ppa = Math.Min(uncapped[i], consumed);
            allocated += ppa;
            shares[i] = new SiteShare(codes[i], consumed, uncapped[i], ppa, consumed - ppa);
        }
        return new HalfHourAllocation(generationWh, generationWh - allocated, shares);
    }

    /// <summary>The sites' total consumption, once each site of the rule is found exactly once with 0 Wh or more.</summary>
    private static long CheckConsumption(IReadOnlyList<SiteConsumption> consumption, AllocationRule rule)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        long total = 0;
        foreach (var site in consumption)
        {
            if (site.SiteCode is null || !rule.HasSite(site.SiteCode))
            {
                throw new ArgumentException($"Site {site.SiteCode} is not one of the contract's sites.",
                    nameof(consumption));
            }
            if (!seen.Add(site.SiteCode))
            {
                throw new ArgumentException($"Site {site.SiteCode} is given twice.", nameof(consumption));
            }
            if (site.ConsumptionWh < 0)
            {
                throw new ArgumentException($"Site {site.SiteCode}'s consumption is below 0: {site.ConsumptionWh} Wh.",
                    nameof(consumption));
            }
            if (site.ConsumptionWh > long.MaxValue - total)
            {
                throw new ArgumentException("The sites' consumption sums beyond what a long holds.", nameof(consumption));
            }
            total += site.ConsumptionWh;
        }
        var missing = rule.SiteCodes.FirstOrDefault(code => !seen.Contains(code));
        if (missing is not null)
        {
            throw new ArgumentException($"Site {missing} has no consumption.", nameof(consumption));
        }
        return total;
    }

    /// <summary>
    /// Rule E2, e_i = G × C_i / ΣC, integerised by rule E4. The products are held in <see cref="Int128"/>, so any
    /// <see cref="long"/> G and C_i whose sum fits a long are exact, and the fractional parts are compared as the
    /// exact integers (G × C_i) mod ΣC. If ΣC = 0 every e_i is 0 and all of G is left for surplus.
    /// </summary>
    private static long[] IntegeriseProportional(long generationWh, string[] codes,
        IReadOnlyList<SiteConsumption> consumption, long totalConsumption, long[] floors, AllocationRule rule)
    {
        var remainders = new Int128[codes.Length];
        long entitled = 0;
        if (totalConsumption > 0)
        {
            entitled = generationWh;
            for (var i = 0; i < codes.Length; i++)
            {
                var product = (Int128)generationWh * consumption[i].ConsumptionWh;
                floors[i] = (long)(product / totalConsumption);
                remainders[i] = product % totalConsumption;
            }
        }
        return Integerise(entitled, floors, remainders, codes, rule);
    }

    /// <summary>
    /// Rule E3, e_i = G × r_i in <see cref="decimal"/>: exact, since G is a long and each ratio has at most six
    /// decimals, so the product has at most 25 significant digits. The ratios sum to exactly 1, so Σ e_i = G.
    /// </summary>
    private static long[] IntegeriseFixed(long generationWh, string[] codes, IReadOnlyDictionary<string, decimal> ratios,
        long[] floors, AllocationRule rule)
    {
        var fractions = new decimal[codes.Length];
        for (var i = 0; i < codes.Length; i++)
        {
            var entitlement = generationWh * ratios[codes[i]];
            var floor = decimal.Floor(entitlement);
            floors[i] = (long)floor;
            fractions[i] = entitlement - floor;
        }
        return Integerise(generationWh, floors, fractions, codes, rule);
    }

    /// <summary>
    /// Rule E4: given f_i = floor(e_i) and each fractional part, hands out the k = Σ e_i − Σ f_i leftover Wh.
    /// Under <see cref="RemainderMode.LargestRemainder"/>, one each to the k largest fractional parts, ties to the lower
    /// <c>Site.Code</c> by ordinal order, whatever order the sites came in; under
    /// <see cref="RemainderMode.DesignatedSite"/>, all k to the designated site.
    /// </summary>
    private static long[] Integerise<TFraction>(long entitled, long[] floors, TFraction[] fractions, string[] codes,
        AllocationRule rule)
        where TFraction : IComparable<TFraction>
    {
        var shares = (long[])floors.Clone();
        var leftover = entitled - floors.Sum();
        if (leftover == 0)
        {
            return shares;
        }
        if (rule.Mode == RemainderMode.DesignatedSite)
        {
            shares[Array.IndexOf(codes, rule.DesignatedSiteCode)] += leftover;
            return shares;
        }
        var order = Enumerable.Range(0, codes.Length)
            .OrderByDescending(i => fractions[i])
            .ThenBy(i => codes[i], StringComparer.Ordinal);
        foreach (var i in order.Take((int)leftover))
        {
            shares[i]++;
        }
        return shares;
    }
}
