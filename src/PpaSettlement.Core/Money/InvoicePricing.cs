using System.Collections.ObjectModel;
using PpaSettlement.Core.Energy;

namespace PpaSettlement.Core.Money;

/// <summary>
/// The money rules of SPEC.md section 5. All money is <see cref="decimal"/>: no floating-point type holds a price, an
/// amount or a tax. Every value stays inside the columns of SPEC.md section 2: a unit price fits <c>decimal(9,4)</c>,
/// so an energy times a price is exact in <see cref="decimal"/> and nothing is rounded before the floor; a tax rate is
/// from 0 to 100; and every amount, taxable amount, tax and total fits <c>decimal(18,0)</c>.
/// </summary>
public static class InvoicePricing
{
    /// <summary>The largest unit price <c>decimal(9,4)</c> holds.</summary>
    private const decimal MaxUnitPriceYenPerKwh = 99_999.9999m;

    /// <summary>The decimal places <c>decimal(9,4)</c> holds.</summary>
    private const int MaxUnitPriceDecimalPlaces = 4;

    /// <summary>The largest tax rate.</summary>
    private const int MaxTaxRatePercent = 100;

    /// <summary>The largest yen value <c>decimal(18,0)</c> holds: 18 nines.</summary>
    private const decimal MaxYen = 999_999_999_999_999_999m;

    /// <summary>
    /// Rule M1's lines for a month: two per site, in the order the totals are given, the site's <see cref="LineKind.Ppa"/>
    /// line (its PPA share) and then its <see cref="LineKind.TopUp"/> line (its top-up), each emitted even when its
    /// energy is 0. Each line carries the price of its kind and the one tax rate. The list cannot be changed.
    /// </summary>
    /// <exception cref="ArgumentNullException">The list, or a site total in it, is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException">
    /// A price is below 0, above 99,999.9999 or has more than 4 decimal places; the rate is below 0 or above 100; or a
    /// site's PPA or top-up energy is below 0 (the message names the site and the kind).
    /// </exception>
    /// <exception cref="ArgumentException">
    /// A site total has no site code (null or empty), or its PPA and top-up energy do not sum to its consumption (rule
    /// E7; the message names the site).
    /// </exception>
    public static IReadOnlyList<LineInput> LinesFor(IReadOnlyList<SiteMonthTotal> siteTotals,
        decimal ppaUnitPriceYenPerKwh, decimal topUpUnitPriceYenPerKwh, int taxRatePercent)
    {
        ArgumentNullException.ThrowIfNull(siteTotals);
        CheckUnitPrice(ppaUnitPriceYenPerKwh, nameof(ppaUnitPriceYenPerKwh));
        CheckUnitPrice(topUpUnitPriceYenPerKwh, nameof(topUpUnitPriceYenPerKwh));
        CheckTaxRate(taxRatePercent, nameof(taxRatePercent));

        var lines = new LineInput[checked(siteTotals.Count * 2)];
        for (var index = 0; index < siteTotals.Count; index++)
        {
            var site = siteTotals[index]
                ?? throw new ArgumentNullException(nameof(siteTotals), $"Site total number {index} is null.");
            if (string.IsNullOrEmpty(site.SiteCode))
            {
                throw new ArgumentException($"Site total number {index} has no site code.", nameof(siteTotals));
            }
            var ppaWh = NotBelowZero(site.PpaWh, site.SiteCode, LineKind.Ppa, nameof(siteTotals));
            var topUpWh = NotBelowZero(site.TopUpWh, site.SiteCode, LineKind.TopUp, nameof(siteTotals));
            if ((Int128)ppaWh + topUpWh != site.ConsumptionWh)
            {
                throw new ArgumentException(
                    $"Site {site.SiteCode}'s PPA and top-up energy, {ppaWh} Wh and {topUpWh} Wh, do not sum to its "
                    + $"consumption, {site.ConsumptionWh} Wh.", nameof(siteTotals));
            }
            lines[2 * index] = new LineInput(site.SiteCode, LineKind.Ppa, ppaWh, ppaUnitPriceYenPerKwh, taxRatePercent);
            lines[(2 * index) + 1] =
                new LineInput(site.SiteCode, LineKind.TopUp, topUpWh, topUpUnitPriceYenPerKwh, taxRatePercent);
        }
        return new ReadOnlyCollection<LineInput>(lines);
    }

    /// <summary>
    /// Rule M1's amount: floor(<paramref name="energyWh"/> × <paramref name="unitPriceYenPerKwh"/> / 1000) in whole
    /// yen, tax-exclusive, computed in <see cref="decimal"/> from the month's energy with nothing rounded before it.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">
    /// The energy is below 0, or its amount would not fit <c>decimal(18,0)</c>; or the price is below 0, above
    /// 99,999.9999 or has more than 4 decimal places.
    /// </exception>
    public static decimal LineAmount(long energyWh, decimal unitPriceYenPerKwh)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(energyWh);
        CheckUnitPrice(unitPriceYenPerKwh, nameof(unitPriceYenPerKwh));
        var amount = Floored(energyWh, unitPriceYenPerKwh);
        return amount > MaxYen
            ? throw new ArgumentOutOfRangeException(nameof(energyWh), energyWh,
                "The line's amount at this price would not fit decimal(18,0).")
            : amount;
    }

    /// <summary>
    /// Prices an invoice: each line's amount by rule M1 (<see cref="LineAmount"/>), in the order given; for each rate
    /// present, one tax line whose taxable amount is the sum of the line amounts at that rate and whose tax is
    /// floor(taxable × rate / 100), never computed per line or per site (rule M2); and the total, the taxable amounts
    /// plus the tax (rule M3). No line gives no tax line and a total of 0. The list is read once, and every line of that
    /// copy is checked before an invoice is made.
    /// </summary>
    /// <exception cref="ArgumentNullException">The list, or a line in it, is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException">
    /// A line's kind is not a <see cref="LineKind"/> member; its energy is below 0, or its amount would not fit
    /// <c>decimal(18,0)</c>; its unit price is below 0, above 99,999.9999 or has more than 4 decimal places; or its tax
    /// rate is below 0 or above 100. The message names the site and the kind.
    /// </exception>
    /// <exception cref="ArgumentException">
    /// A line has no site code (null or empty); one site and kind is given twice (an invoice has one line per site and
    /// kind; the message names the site and the kind); or a rate's taxable amount or the total would not fit
    /// <c>decimal(18,0)</c>.
    /// </exception>
    public static PricedInvoice Price(IReadOnlyList<LineInput> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);

        var copy = lines.ToArray();
        var given = new HashSet<(string SiteCode, LineKind Kind)>();
        var priced = new PricedLine[copy.Length];
        for (var index = 0; index < copy.Length; index++)
        {
            var line = copy[index]
                ?? throw new ArgumentNullException(nameof(lines), $"Line number {index} is null.");
            if (string.IsNullOrEmpty(line.SiteCode))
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
            if (UnitPriceRefusal(line.UnitPriceYenPerKwh) is { } price)
            {
                throw new ArgumentOutOfRangeException(nameof(lines), line.UnitPriceYenPerKwh,
                    $"{name} has a unit price {price}.");
            }
            if (TaxRateRefusal(line.TaxRatePercent) is { } rate)
            {
                throw new ArgumentOutOfRangeException(nameof(lines), line.TaxRatePercent,
                    $"{name} has a tax rate {rate}.");
            }
            if (!given.Add((line.SiteCode, line.Kind)))
            {
                throw new ArgumentException($"{name} is given twice.", nameof(lines));
            }
            var amount = Floored(line.EnergyWh, line.UnitPriceYenPerKwh);
            if (amount > MaxYen)
            {
                throw new ArgumentOutOfRangeException(nameof(lines), line.EnergyWh,
                    $"{name}'s amount would not fit decimal(18,0).");
            }
            priced[index] = new PricedLine(line.SiteCode, line.Kind, line.EnergyWh, line.UnitPriceYenPerKwh,
                line.TaxRatePercent, amount);
        }

        // Each sum is checked as it grows, so it never passes twice MaxYen and no decimal overflow can occur.
        var taxLines = new List<PricedTaxLine>();
        var totalYen = 0m;
        foreach (var rate in priced.GroupBy(l => l.TaxRatePercent).OrderBy(rate => rate.Key))
        {
            var taxable = 0m;
            foreach (var line in rate)
            {
                taxable += line.AmountYen;
                if (taxable > MaxYen)
                {
                    throw new ArgumentException(
                        $"The lines at {rate.Key}% sum to a taxable amount that would not fit decimal(18,0).",
                        nameof(lines));
                }
            }
            var tax = decimal.Floor(taxable * rate.Key / 100m);
            totalYen += taxable + tax;
            if (totalYen > MaxYen)
            {
                throw new ArgumentException("The invoice's total would not fit decimal(18,0).", nameof(lines));
            }
            taxLines.Add(new PricedTaxLine(rate.Key, taxable, tax));
        }
        return PricedInvoice.From(priced, [.. taxLines], totalYen);
    }

    /// <summary>
    /// The unrounded product floored. Exact for an energy of any long and a price inside <c>decimal(9,4)</c>: the
    /// product has at most 4 decimal places and fewer than 29 significant digits.
    /// </summary>
    private static decimal Floored(long energyWh, decimal unitPriceYenPerKwh) =>
        decimal.Floor(energyWh * unitPriceYenPerKwh / 1000m);

    private static void CheckUnitPrice(decimal unitPriceYenPerKwh, string parameter)
    {
        if (UnitPriceRefusal(unitPriceYenPerKwh) is { } why)
        {
            throw new ArgumentOutOfRangeException(parameter, unitPriceYenPerKwh, $"A unit price {why} is refused.");
        }
    }

    private static void CheckTaxRate(int taxRatePercent, string parameter)
    {
        if (TaxRateRefusal(taxRatePercent) is { } why)
        {
            throw new ArgumentOutOfRangeException(parameter, taxRatePercent, $"A tax rate {why} is refused.");
        }
    }

    /// <summary>Why a unit price is outside <c>decimal(9,4)</c> or below 0, or null when it is inside.</summary>
    private static string? UnitPriceRefusal(decimal unitPriceYenPerKwh) =>
        unitPriceYenPerKwh < 0 ? "below 0"
        : unitPriceYenPerKwh > MaxUnitPriceYenPerKwh ? "above 99,999.9999 yen per kWh"
        : DecimalPlaces(unitPriceYenPerKwh) > MaxUnitPriceDecimalPlaces ? "with more than 4 decimal places"
        : null;

    private static string? TaxRateRefusal(int taxRatePercent) =>
        taxRatePercent < 0 ? "below 0"
        : taxRatePercent > MaxTaxRatePercent ? "above 100"
        : null;

    /// <summary>The decimal places a value needs: its scale less its trailing zeros, so 18.4000 needs 1.</summary>
    private static int DecimalPlaces(decimal value)
    {
        int scale = value.Scale;
        while (scale > 0 && decimal.Round(value, scale - 1) == value)
        {
            scale--;
        }
        return scale;
    }

    private static long NotBelowZero(long energyWh, string siteCode, LineKind kind, string parameter) => energyWh < 0
        ? throw new ArgumentOutOfRangeException(parameter, energyWh,
            $"Site {siteCode}'s {kind} energy is below 0: {energyWh} Wh.")
        : energyWh;
}
