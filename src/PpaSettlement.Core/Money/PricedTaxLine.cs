namespace PpaSettlement.Core.Money;

/// <summary>
/// The tax at one rate on an invoice (SPEC.md section 2, <c>InvoiceTaxLine</c>; rule M2). Only
/// <see cref="InvoicePricing.Price"/> makes one, and none of its values can be changed.
/// </summary>
public sealed class PricedTaxLine
{
    internal PricedTaxLine(int taxRatePercent, decimal taxableAmountYen, decimal taxYen)
    {
        TaxRatePercent = taxRatePercent;
        TaxableAmountYen = taxableAmountYen;
        TaxYen = taxYen;
    }

    /// <summary>The rate.</summary>
    public int TaxRatePercent { get; }

    /// <summary>The sum of the amounts of the invoice's lines at this rate.</summary>
    public decimal TaxableAmountYen { get; }

    /// <summary>floor(<see cref="TaxableAmountYen"/> × <see cref="TaxRatePercent"/> / 100), once for the rate.</summary>
    public decimal TaxYen { get; }
}
