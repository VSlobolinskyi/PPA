using PpaSettlement.Core;
using PpaSettlement.Core.Energy;
using PpaSettlement.Core.Money;

namespace PpaSettlement.Tests.Money;

/// <summary>A month's lines and their amounts (SPEC.md rule M1), and the guards on the caller.</summary>
[Trait("Kind", "unit")]
public sealed class PricingUnitTests
{
    private const decimal PpaPrice = 18.40m;

    private const decimal TopUpPrice = 24.85m;

    private const int Rate = 10;

    /// <summary>
    /// M1: each site has a PPA line and then a top-up line, in the order the sites are given, each emitted even when its
    /// energy is 0, and each carrying its site's energy of that kind, the price of its kind and the rate.
    /// </summary>
    [Fact]
    public void TwoLinesPerSiteEvenAtZero()
    {
        SiteMonthTotal[] totals =
        [
            new("S01", 1500, 1000, 500),
            new("S02", 700, 0, 700),
            new("S03", 300, 300, 0),
        ];

        var lines = InvoicePricing.LinesFor(totals, PpaPrice, TopUpPrice, Rate);

        LineInput[] expected =
        [
            new("S01", LineKind.Ppa, 1000, PpaPrice, Rate),
            new("S01", LineKind.TopUp, 500, TopUpPrice, Rate),
            new("S02", LineKind.Ppa, 0, PpaPrice, Rate),
            new("S02", LineKind.TopUp, 700, TopUpPrice, Rate),
            new("S03", LineKind.Ppa, 300, PpaPrice, Rate),
            new("S03", LineKind.TopUp, 0, TopUpPrice, Rate),
        ];
        Assert.Equal(expected, lines);
    }

    /// <summary>
    /// A negative energy, a negative unit price and a negative rate are each refused with an argument error naming the
    /// parameter, and, for a site's energy, the site and the kind; so is a site total with no site code.
    /// </summary>
    [Fact]
    public void NegativeLineInputRefused()
    {
        Assert.Equal("energyWh",
            Assert.Throws<ArgumentOutOfRangeException>(() => InvoicePricing.LineAmount(-1, PpaPrice)).ParamName);
        Assert.Equal("unitPriceYenPerKwh",
            Assert.Throws<ArgumentOutOfRangeException>(() => InvoicePricing.LineAmount(1000, -0.0001m)).ParamName);

        SiteMonthTotal[] valid = [new("S01", 1500, 1000, 500)];
        Assert.Equal("ppaUnitPriceYenPerKwh", Assert.Throws<ArgumentOutOfRangeException>(
            () => InvoicePricing.LinesFor(valid, -0.0001m, TopUpPrice, Rate)).ParamName);
        Assert.Equal("topUpUnitPriceYenPerKwh", Assert.Throws<ArgumentOutOfRangeException>(
            () => InvoicePricing.LinesFor(valid, PpaPrice, -0.0001m, Rate)).ParamName);
        Assert.Equal("taxRatePercent", Assert.Throws<ArgumentOutOfRangeException>(
            () => InvoicePricing.LinesFor(valid, PpaPrice, TopUpPrice, -1)).ParamName);

        var ppa = Assert.Throws<ArgumentOutOfRangeException>(() => InvoicePricing.LinesFor(
            [new("S01", 1500, 1000, 500), new("S02", 0, -1, 1)], PpaPrice, TopUpPrice, Rate));
        Assert.Equal("siteTotals", ppa.ParamName);
        Assert.Contains("Site S02's Ppa energy is below 0", ppa.Message);

        var topUp = Assert.Throws<ArgumentOutOfRangeException>(() => InvoicePricing.LinesFor(
            [new("S01", 0, 1, -1)], PpaPrice, TopUpPrice, Rate));
        Assert.Equal("siteTotals", topUp.ParamName);
        Assert.Contains("Site S01's TopUp energy is below 0", topUp.Message);

        var noCode = Assert.Throws<ArgumentException>(() => InvoicePricing.LinesFor(
            [new(null!, 1500, 1000, 500)], PpaPrice, TopUpPrice, Rate));
        Assert.Equal("siteTotals", noCode.ParamName);
        Assert.Contains("has no site code", noCode.Message);

        Assert.Equal("siteTotals", Assert.Throws<ArgumentNullException>(
            () => InvoicePricing.LinesFor([null!], PpaPrice, TopUpPrice, Rate)).ParamName);
        Assert.Equal("siteTotals", Assert.Throws<ArgumentNullException>(
            () => InvoicePricing.LinesFor(null!, PpaPrice, TopUpPrice, Rate)).ParamName);
    }
}
