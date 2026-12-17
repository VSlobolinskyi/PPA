using PpaSettlement.Core;
using PpaSettlement.Core.Energy;
using PpaSettlement.Core.Money;

namespace PpaSettlement.Tests.Money;

/// <summary>
/// SPEC.md section 9.3 through <see cref="InvoicePricing.LinesFor"/> and <see cref="InvoicePricing.Price"/>. Every
/// input and every expected number is a literal read from section 9.3, where it was computed by hand; none is computed
/// here.
/// </summary>
[Trait("Kind", "anchor")]
public sealed class AnchorTests
{
    /// <summary>
    /// A site's month totals from section 9.3's table. Its consumption, which the lines do not read, is the PPA share
    /// plus the top-up (rule E7).
    /// </summary>
    private static SiteMonthTotal Site(string code, long ppaWh, long topUpWh) =>
        new(code, ppaWh + topUpWh, ppaWh, topUpWh);

    /// <summary>
    /// Section 9.3: one invoice, PPA at ¥18.40/kWh and top-up at ¥24.85/kWh, tax at 10% (rules M1, M2, M3). Each line
    /// is floored once; the tax is floored once on the taxable amount, never per line.
    /// </summary>
    [Fact]
    public void AnchorInvoice()
    {
        SiteMonthTotal[] totals =
        [
            Site("S01", 12_345_678, 2_104_321),
            Site("S02", 8_765_432, 987_655),
            Site("S03", 5_432_109, 3_210_987),
        ];

        var invoice = InvoicePricing.Price(InvoicePricing.LinesFor(totals, 18.40m, 24.85m, 10));

        // The table's Amount column, in its order: S01 PPA, S01 top-up, S02 PPA, S02 top-up, S03 PPA, S03 top-up.
        Assert.Equal(
            new[] { 227_160m, 52_292m, 161_283m, 24_543m, 99_950m, 79_793m },
            invoice.Lines.Select(l => l.AmountYen));

        // "Taxable amount at 10%: ¥645,021"; "Tax, once on the total: ¥64,502".
        var tax = Assert.Single(invoice.TaxLines);
        Assert.Equal(10, tax.TaxRatePercent);
        Assert.Equal(645_021m, tax.TaxableAmountYen);
        Assert.Equal(64_502m, tax.TaxYen);

        // "Total: ¥709,523".
        Assert.Equal(709_523m, invoice.TotalYen);

        // "Per line, which the rule forbids: ... ¥64,501, one yen less."
        Assert.NotEqual(64_501m, tax.TaxYen);
    }
}
