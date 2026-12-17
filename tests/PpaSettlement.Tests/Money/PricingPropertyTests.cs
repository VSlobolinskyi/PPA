using FsCheck;
using FsCheck.Fluent;
using FsCheck.Xunit;
using PpaSettlement.Core.Money;

namespace PpaSettlement.Tests.Money;

/// <summary>
/// The money rules of SPEC.md section 5 over generated lines (<see cref="MoneyGenerators"/> says what each generator
/// reaches). The exact values are written here from the rules, never taken from the code under test.
/// </summary>
[Trait("Kind", "property")]
public sealed class PricingPropertyTests
{
    /// <summary>
    /// M1: a line's amount is a whole number of yen and 0 ≤ exact − amount &lt; 1, the exact value being
    /// EnergyWh × UnitPriceYenPerKwh / 1000, unrounded.
    /// </summary>
    [Property]
    public Property LineAmountIsFloorOfExact() => Prop.ForAll(MoneyGenerators.EnergyAndPrice, line =>
    {
        var exact = line.EnergyWh * line.UnitPrice / 1000m;
        var amount = InvoicePricing.LineAmount(line.EnergyWh, line.UnitPrice);
        return amount == decimal.Truncate(amount)
            && exact - amount >= 0m
            && exact - amount < 1m;
    });

    /// <summary>
    /// M2: exactly one tax line per distinct rate on the lines, ascending by rate, each with TaxableAmountYen the sum
    /// of the amounts of the lines at that rate and TaxYen = floor(TaxableAmountYen × rate / 100), computed once for
    /// the rate. Each priced line copies its input, in the order given, and its amount is M1's.
    /// </summary>
    [Property]
    public Property TaxOncePerRate() => Prop.ForAll(MoneyGenerators.Invoices, c =>
    {
        var invoice = InvoicePricing.Price(c.Lines);
        var rates = c.Lines.Select(l => l.TaxRatePercent).Distinct().Order();
        return invoice.Lines.Count == c.Lines.Length
            && c.Lines.Zip(invoice.Lines).All(p => p.Second.SiteCode == p.First.SiteCode
                && p.Second.Kind == p.First.Kind
                && p.Second.EnergyWh == p.First.EnergyWh
                && p.Second.UnitPriceYenPerKwh == p.First.UnitPriceYenPerKwh
                && p.Second.TaxRatePercent == p.First.TaxRatePercent
                && p.Second.AmountYen == InvoicePricing.LineAmount(p.First.EnergyWh, p.First.UnitPriceYenPerKwh))
            && invoice.TaxLines.Select(t => t.TaxRatePercent).SequenceEqual(rates)
            && invoice.TaxLines.All(t =>
            {
                var taxable = invoice.Lines.Where(l => l.TaxRatePercent == t.TaxRatePercent).Sum(l => l.AmountYen);
                return t.TaxableAmountYen == taxable
                    && t.TaxYen == decimal.Floor(taxable * t.TaxRatePercent / 100m);
            });
    });

    /// <summary>
    /// M3: TotalYen = Σ TaxableAmountYen + Σ TaxYen over the rates, which is also Σ AmountYen over the lines plus
    /// Σ TaxYen.
    /// </summary>
    [Property]
    public Property TotalEqualsLinesPlusTax() => Prop.ForAll(MoneyGenerators.Invoices, c =>
    {
        var invoice = InvoicePricing.Price(c.Lines);
        var tax = invoice.TaxLines.Sum(t => t.TaxYen);
        return invoice.TotalYen == invoice.TaxLines.Sum(t => t.TaxableAmountYen) + tax
            && invoice.TotalYen == invoice.Lines.Sum(l => l.AmountYen) + tax;
    });
}
