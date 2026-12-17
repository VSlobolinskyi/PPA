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

    /// <summary>
    /// Prices an invoice: each line's amount by rule M1 (<see cref="LineAmount"/>), in the order given; for each rate
    /// present, one tax line whose taxable amount is the sum of the line amounts at that rate and whose tax is
    /// floor(taxable × rate / 100), never computed per line or per site (rule M2); and the total, the taxable amounts
    /// plus the tax (rule M3). No line gives no tax line and a total of 0. Every line is checked before any is priced.
    /// </summary>
    /// <exception cref="ArgumentNullException">The list, or a line in it, is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException">
    /// A line's energy, unit price or tax rate is below 0, or its kind is not a <see cref="LineKind"/> member; the
    /// message names the site and the kind.
    /// </exception>
    /// <exception cref="ArgumentException">
    /// A line has no site code, or one site and kind is given twice (an invoice has one line per site and kind); the
    /// message names the site and the kind.
    /// </exception>
    public static PricedInvoice Price(IReadOnlyList<LineInput> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);

        var given = new HashSet<(string SiteCode, LineKind Kind)>();
        for (var index = 0; index < lines.Count; index++)
        {
            var line = lines[index]
                ?? throw new ArgumentNullException(nameof(lines), $"Line number {index} is null.");
            if (line.SiteCode is null)
            {
                throw new ArgumentException($"Line number {index} has no site code.", nameof(lines));
            }
            if (!Enum.IsDefined(line.Kind))
            {
                throw new ArgumentOutOfRangeException(nameof(lines), line.Kind,
                    $"Site {line.SiteCode}'s line number {index} has an unknown kind {(int)line.Kind}.");
            }
            var name = $"Site {line.SiteCode}'s {line.Kind} line";
            if (line.EnergyWh < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(lines), line.EnergyWh,
                    $"{name} has an energy below 0: {line.EnergyWh} Wh.");
            }
            if (line.UnitPriceYenPerKwh < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(lines), line.UnitPriceYenPerKwh,
                    $"{name} has a unit price below 0.");
            }
            if (line.TaxRatePercent < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(lines), line.TaxRatePercent,
                    $"{name} has a tax rate below 0.");
            }
            if (!given.Add((line.SiteCode, line.Kind)))
            {
                throw new ArgumentException($"{name} is given twice.", nameof(lines));
            }
        }

        var priced = lines
            .Select(l => new PricedLine(l.SiteCode, l.Kind, l.EnergyWh, l.UnitPriceYenPerKwh, l.TaxRatePercent,
                LineAmount(l.EnergyWh, l.UnitPriceYenPerKwh)))
            .ToArray();
        var taxLines = priced
            .GroupBy(l => l.TaxRatePercent)
            .OrderBy(rate => rate.Key)
            .Select(rate =>
            {
                var taxable = rate.Sum(l => l.AmountYen);
                return new PricedTaxLine(rate.Key, taxable, decimal.Floor(taxable * rate.Key / 100m));
            })
            .ToArray();
        var totalYen = taxLines.Sum(t => t.TaxableAmountYen) + taxLines.Sum(t => t.TaxYen);
        return PricedInvoice.From(priced, taxLines, totalYen);
    }

    private static long NotBelowZero(long energyWh, string siteCode, LineKind kind, string parameter) => energyWh < 0
        ? throw new ArgumentOutOfRangeException(parameter, energyWh,
            $"Site {siteCode}'s {kind} energy is below 0: {energyWh} Wh.")
        : energyWh;
}
