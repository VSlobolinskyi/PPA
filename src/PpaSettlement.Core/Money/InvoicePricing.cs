using System.Collections.ObjectModel;
using PpaSettlement.Core.Energy;

namespace PpaSettlement.Core.Money;

/// <summary>
/// The money rules of SPEC.md section 5. All money is <see cref="decimal"/>: no floating-point type holds a price, an
/// amount or a tax.
/// </summary>
public static class InvoicePricing
{
    /// <summary>
    /// Rule M1's lines for a month: two per site, in the order the totals are given, the site's <see cref="LineKind.Ppa"/>
    /// line (its PPA share) and then its <see cref="LineKind.TopUp"/> line (its top-up), each emitted even when its
    /// energy is 0. Each line carries the price of its kind and the one tax rate. The list cannot be changed.
    /// </summary>
    /// <exception cref="ArgumentNullException">The list, or a site total in it, is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException">
    /// A price or the rate is below 0, or a site's PPA or top-up energy is below 0 (the message names the site and the
    /// kind).
    /// </exception>
    /// <exception cref="ArgumentException">A site total has no site code.</exception>
    public static IReadOnlyList<LineInput> LinesFor(IReadOnlyList<SiteMonthTotal> siteTotals,
        decimal ppaUnitPriceYenPerKwh, decimal topUpUnitPriceYenPerKwh, int taxRatePercent)
    {
        ArgumentNullException.ThrowIfNull(siteTotals);
        ArgumentOutOfRangeException.ThrowIfNegative(ppaUnitPriceYenPerKwh);
        ArgumentOutOfRangeException.ThrowIfNegative(topUpUnitPriceYenPerKwh);
        ArgumentOutOfRangeException.ThrowIfNegative(taxRatePercent);

        var lines = new LineInput[checked(siteTotals.Count * 2)];
        for (var index = 0; index < siteTotals.Count; index++)
        {
            var site = siteTotals[index]
                ?? throw new ArgumentNullException(nameof(siteTotals), $"Site total number {index} is null.");
            if (site.SiteCode is null)
            {
                throw new ArgumentException($"Site total number {index} has no site code.", nameof(siteTotals));
            }
            lines[2 * index] = new LineInput(site.SiteCode, LineKind.Ppa,
                NotBelowZero(site.PpaWh, site.SiteCode, LineKind.Ppa, nameof(siteTotals)), ppaUnitPriceYenPerKwh,
                taxRatePercent);
            lines[(2 * index) + 1] = new LineInput(site.SiteCode, LineKind.TopUp,
                NotBelowZero(site.TopUpWh, site.SiteCode, LineKind.TopUp, nameof(siteTotals)), topUpUnitPriceYenPerKwh,
                taxRatePercent);
        }
        return new ReadOnlyCollection<LineInput>(lines);
    }

    /// <summary>
    /// Rule M1's amount: floor(<paramref name="energyWh"/> × <paramref name="unitPriceYenPerKwh"/> / 1000) in whole
    /// yen, tax-exclusive, computed in <see cref="decimal"/> from the month's energy with nothing rounded before it.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The energy or the price is below 0.</exception>
    public static decimal LineAmount(long energyWh, decimal unitPriceYenPerKwh)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(energyWh);
        ArgumentOutOfRangeException.ThrowIfNegative(unitPriceYenPerKwh);
        return decimal.Floor(energyWh * unitPriceYenPerKwh / 1000m);
    }

    private static long NotBelowZero(long energyWh, string siteCode, LineKind kind, string parameter) => energyWh < 0
        ? throw new ArgumentOutOfRangeException(parameter, energyWh,
            $"Site {siteCode}'s {kind} energy is below 0: {energyWh} Wh.")
        : energyWh;
}
