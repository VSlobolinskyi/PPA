using System.Collections.ObjectModel;
using System.Globalization;

namespace PpaSettlement.Core.Energy;

/// <summary>
/// How one contract splits its plant's output in one billing month (SPEC.md section 4): the contract's sites, by
/// <c>Site.Code</c>; its remainder mode and designated site (rule E4); and the month's fixed ratios, one per site, or
/// none for a proportional month (rules E2, E3). The constructor refuses, with
/// <see cref="InvalidAllocationRuleException"/>, any configuration the rules do not allow, so a rule that exists can
/// always be applied; the exception's <see cref="InvalidAllocationRuleException.Kind"/> names the part refused,
/// <see cref="AllocationRuleRefusal.FixedRatios"/> for rule E3's.
/// </summary>
public sealed class AllocationRule
{
    private readonly HashSet<string> _codes;

    /// <param name="siteCodes">The contract's sites, by code; at least one, each code once (ordinal).</param>
    /// <param name="mode">Where the leftover Wh go once each share is rounded down.</param>
    /// <param name="designatedSiteCode">
    /// The site that takes the whole remainder: one of <paramref name="siteCodes"/> under
    /// <see cref="RemainderMode.DesignatedSite"/>, and null otherwise (section 2, <c>Contract.RemainderSiteId</c>:
    /// "set exactly when the mode is <c>DesignatedSite</c>").
    /// </param>
    /// <param name="fixedRatios">
    /// The month's fixed ratios by site code, or null or empty for a proportional month. When given, every site has
    /// one and no other code appears, they sum to exactly 1 (rule E3), and each is "between 0 and 1 inclusive" with at
    /// most six decimals, the precision section 2 stores them at (<c>FixedRatio.Ratio</c>, "ratios
    /// <c>decimal(7,6)</c>").
    /// </param>
    public AllocationRule(IReadOnlyList<string> siteCodes, RemainderMode mode, string? designatedSiteCode,
        IReadOnlyDictionary<string, decimal>? fixedRatios)
    {
        ArgumentNullException.ThrowIfNull(siteCodes);
        if (siteCodes.Count == 0)
        {
            throw new InvalidAllocationRuleException(AllocationRuleRefusal.Sites, "The contract has no site.", nameof(siteCodes));
        }
        _codes = new HashSet<string>(StringComparer.Ordinal);
        foreach (var code in siteCodes)
        {
            if (string.IsNullOrEmpty(code))
            {
                throw new InvalidAllocationRuleException(AllocationRuleRefusal.Sites, "A site has no code.", nameof(siteCodes));
            }
            if (!_codes.Add(code))
            {
                throw new InvalidAllocationRuleException(AllocationRuleRefusal.Sites, $"Site {code} is listed twice.", nameof(siteCodes));
            }
        }

        switch (mode)
        {
            case RemainderMode.LargestRemainder when designatedSiteCode is not null:
                throw new InvalidAllocationRuleException(AllocationRuleRefusal.Remainder,
                    $"A designated site ({designatedSiteCode}) is set, but the remainder mode is {mode}: it is set "
                    + $"exactly when the mode is {RemainderMode.DesignatedSite}.", nameof(designatedSiteCode));
            case RemainderMode.LargestRemainder:
                break;
            case RemainderMode.DesignatedSite when designatedSiteCode is null:
                throw new InvalidAllocationRuleException(AllocationRuleRefusal.Remainder,
                    $"The remainder mode is {mode}, but no designated site is set.", nameof(designatedSiteCode));
            case RemainderMode.DesignatedSite when !_codes.Contains(designatedSiteCode):
                throw new InvalidAllocationRuleException(AllocationRuleRefusal.Remainder,
                    $"The designated site {designatedSiteCode} is not one of the contract's sites.",
                    nameof(designatedSiteCode));
            case RemainderMode.DesignatedSite:
                break;
            default:
                throw new InvalidAllocationRuleException(AllocationRuleRefusal.Remainder, $"Unknown remainder mode {(int)mode}.", nameof(mode));
        }

        SiteCodes = new ReadOnlyCollection<string>([.. siteCodes]);
        Mode = mode;
        DesignatedSiteCode = designatedSiteCode;
        if (fixedRatios is { Count: > 0 })
        {
            var ratios = new Dictionary<string, decimal>(StringComparer.Ordinal);
            foreach (var (code, ratio) in fixedRatios)
            {
                ratios.Add(code, Normalised(ratio));
            }
            CheckRatios(ratios);
            FixedRatios = ratios.AsReadOnly();
        }
    }

    /// <summary>
    /// A ratio of at most six decimals, written with exactly six, as <c>decimal(7,6)</c> stores it (0.5 and 0.5000000
    /// both become 0.500000); a finer one is left as given, for <see cref="CheckRatios"/> to refuse and name.
    /// </summary>
    private static decimal Normalised(decimal ratio)
    {
        var rounded = decimal.Round(ratio, 6);
        return rounded == ratio ? rounded + 0.000000m : ratio;
    }

    /// <summary>The contract's sites, by code, in the order given.</summary>
    public IReadOnlyList<string> SiteCodes { get; }

    public RemainderMode Mode { get; }

    /// <summary>The site that takes the whole remainder under <see cref="RemainderMode.DesignatedSite"/>; else null.</summary>
    public string? DesignatedSiteCode { get; }

    /// <summary>
    /// The month's fixed ratios by site code, one per site, each written with six decimals; null in a proportional month.
    /// </summary>
    public IReadOnlyDictionary<string, decimal>? FixedRatios { get; }

    /// <summary>Whether <paramref name="siteCode"/> is one of the contract's sites (ordinal).</summary>
    public bool HasSite(string siteCode) => _codes.Contains(siteCode);

    private void CheckRatios(Dictionary<string, decimal> ratios)
    {
        string? problem = null;
        var missing = SiteCodes.FirstOrDefault(code => !ratios.ContainsKey(code));
        var unknown = ratios.Keys.FirstOrDefault(code => !_codes.Contains(code));
        var outOfRange = SiteCodes.FirstOrDefault(code => ratios.TryGetValue(code, out var r) && (r < 0m || r > 1m));
        var tooFine = SiteCodes.FirstOrDefault(code => ratios.TryGetValue(code, out var r) && decimal.Round(r, 6) != r);
        var sum = SumOrNull(ratios.Values);
        if (missing is not null)
        {
            problem = $"site {missing} has none, and a month has fixed ratios for every site or for none";
        }
        else if (unknown is not null)
        {
            problem = $"{unknown} is not one of the contract's sites";
        }
        else if (outOfRange is not null)
        {
            problem = $"site {outOfRange}'s ratio is not between 0 and 1 inclusive";
        }
        else if (tooFine is not null)
        {
            problem = $"site {tooFine}'s ratio has more than six decimals";
        }
        else if (sum != 1m)
        {
            problem = "they do not sum to exactly 1";
        }
        if (problem is not null)
        {
            throw new InvalidAllocationRuleException(AllocationRuleRefusal.FixedRatios,
                $"The month's fixed ratios are refused: {problem}. Ratios: {Describe(ratios, sum)}.",
                "fixedRatios");
        }
    }

    /// <summary>Each site's ratio, the contract's sites first in their order, then any other code, and the sum.</summary>
    private string Describe(Dictionary<string, decimal> ratios, decimal? sum)
    {
        var codes = SiteCodes.Concat(ratios.Keys.Where(code => !_codes.Contains(code)));
        var parts = codes.Select(code => ratios.TryGetValue(code, out var ratio)
            ? $"{code} {ratio.ToString(CultureInfo.InvariantCulture)}"
            : $"{code} none");
        var total = sum is { } value ? value.ToString(CultureInfo.InvariantCulture) : "beyond decimal's range";
        return $"{string.Join(", ", parts)} (sum {total})";
    }

    /// <summary>The ratios' sum, or null when ratios far outside 0 to 1 add up beyond <see cref="decimal"/>.</summary>
    private static decimal? SumOrNull(IEnumerable<decimal> values)
    {
        try
        {
            return values.Sum();
        }
        catch (OverflowException)
        {
            return null;
        }
    }
}
