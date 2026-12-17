namespace PpaSettlement.Core.Money;

/// <summary>
/// One priced invoice line (SPEC.md section 2, <c>InvoiceLine</c>): its input as given, and its amount by rule M1.
/// Only <see cref="InvoicePricing.Price"/> makes one, and none of its values can be changed.
/// </summary>
public sealed class PricedLine
{
    internal PricedLine(string siteCode, LineKind kind, long energyWh, decimal unitPriceYenPerKwh, int taxRatePercent,
        decimal amountYen)
    {
        SiteCode = siteCode;
        Kind = kind;
        EnergyWh = energyWh;
        UnitPriceYenPerKwh = unitPriceYenPerKwh;
        TaxRatePercent = taxRatePercent;
        AmountYen = amountYen;
    }

    /// <summary>The site the line charges.</summary>
    public string SiteCode { get; }

    /// <summary>What the line charges for: the PPA share or the top-up.</summary>
    public LineKind Kind { get; }

    /// <summary>The site's month total of that kind.</summary>
    public long EnergyWh { get; }

    /// <summary>The contract's tax-exclusive price for that kind.</summary>
    public decimal UnitPriceYenPerKwh { get; }

    /// <summary>The tax rate the line is taxed at.</summary>
    public int TaxRatePercent { get; }

    /// <summary>Whole yen, tax-exclusive: floor(<see cref="EnergyWh"/> × <see cref="UnitPriceYenPerKwh"/> / 1000).</summary>
    public decimal AmountYen { get; }
}
