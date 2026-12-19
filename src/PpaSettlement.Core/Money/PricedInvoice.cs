using System.Collections.ObjectModel;

namespace PpaSettlement.Core.Money;

/// <summary>
/// An invoice priced by SPEC.md section 5: its lines (rule M1), one tax line per rate present (rule M2) and its total
/// (rule M3). Only <see cref="InvoicePricing.Price"/> makes one, and its lists cannot be changed, so its tax lines and
/// total always agree with its lines.
/// </summary>
public sealed class PricedInvoice
{
    private PricedInvoice(PricedLine[] lines, PricedTaxLine[] taxLines, decimal totalYen)
    {
        Lines = new ReadOnlyCollection<PricedLine>(lines);
        TaxLines = new ReadOnlyCollection<PricedTaxLine>(taxLines);
        TotalYen = totalYen;
    }

    /// <summary>One per line given, in that order, each with its amount (<c>InvoiceLine</c>).</summary>
    public IReadOnlyList<PricedLine> Lines { get; }

    /// <summary>One per rate present on the lines, ascending by rate (<c>InvoiceTaxLine</c>).</summary>
    public IReadOnlyList<PricedTaxLine> TaxLines { get; }

    /// <summary>The taxable amounts plus the tax, over all rates (<c>Invoice.TotalYen</c>).</summary>
    public decimal TotalYen { get; }

    /// <summary>Wraps arrays the caller made for this invoice alone and does not keep.</summary>
    internal static PricedInvoice From(PricedLine[] lines, PricedTaxLine[] taxLines, decimal totalYen) =>
        new(lines, taxLines, totalYen);
}
