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
    /// parameter, and, for a site's energy or a line, the site and the kind; so are a site total or a line with no site
    /// code, a line of no known kind, and a null list or item.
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

        LineInput good = new("S01", LineKind.Ppa, 1000, PpaPrice, Rate);
        var energy = PriceRefused<ArgumentOutOfRangeException>(good with { EnergyWh = -1 });
        Assert.Contains("Site S01's Ppa line has an energy below 0", energy.Message);
        var price = PriceRefused<ArgumentOutOfRangeException>(good with { UnitPriceYenPerKwh = -0.0001m });
        Assert.Contains("Site S01's Ppa line has a unit price below 0", price.Message);
        var rate = PriceRefused<ArgumentOutOfRangeException>(good with { Kind = LineKind.TopUp, TaxRatePercent = -1 });
        Assert.Contains("Site S01's TopUp line has a tax rate below 0", rate.Message);
        var kind = PriceRefused<ArgumentOutOfRangeException>(good with { Kind = (LineKind)2 });
        Assert.Contains("Site S01's line number 1 has an unknown kind 2", kind.Message);
        var code = PriceRefused<ArgumentException>(good with { SiteCode = null! });
        Assert.Contains("Line number 1 has no site code", code.Message);
        PriceRefused<ArgumentNullException>(null!);
        Assert.Equal("lines", Assert.Throws<ArgumentNullException>(() => InvoicePricing.Price(null!)).ParamName);
    }

    /// <summary>
    /// Every value stays inside SPEC.md section 2's columns, so nothing is rounded before M1's floor and every yen value
    /// fits <c>decimal(18,0)</c>: a unit price with a fifth decimal place or above ¥99,999.9999 (<c>decimal(9,4)</c>),
    /// a rate above 100, an amount, a rate's taxable amount or a total past 18 whole digits, an empty site code, and a
    /// site total whose PPA and top-up energy do not sum to its consumption (rule E7) are each refused, naming the
    /// parameter. A price with trailing zeros past the fourth place, and the largest price, are accepted.
    /// </summary>
    [Fact]
    public void LineInputOutOfRangeRefused()
    {
        Assert.Equal("unitPriceYenPerKwh", Assert.Throws<ArgumentOutOfRangeException>(
            () => InvoicePricing.LineAmount(1000, 18.40001m)).ParamName);
        Assert.Equal("unitPriceYenPerKwh", Assert.Throws<ArgumentOutOfRangeException>(
            () => InvoicePricing.LineAmount(1000, 100_000m)).ParamName);
        Assert.Equal(18m, InvoicePricing.LineAmount(1000, 18.4000m));
        Assert.Equal(18m, InvoicePricing.LineAmount(1000, 18.400000m));
        Assert.Equal(99_999m, InvoicePricing.LineAmount(1000, 99_999.9999m));

        SiteMonthTotal[] valid = [new("S01", 1500, 1000, 500)];
        Assert.Equal("ppaUnitPriceYenPerKwh", Assert.Throws<ArgumentOutOfRangeException>(
            () => InvoicePricing.LinesFor(valid, 18.40001m, TopUpPrice, Rate)).ParamName);
        Assert.Equal("taxRatePercent", Assert.Throws<ArgumentOutOfRangeException>(
            () => InvoicePricing.LinesFor(valid, PpaPrice, TopUpPrice, 101)).ParamName);
        Assert.Equal(2, InvoicePricing.LinesFor(valid, 99_999.9999m, 18.4000m, 100).Count);

        LineInput good = new("S01", LineKind.Ppa, 1000, PpaPrice, Rate);
        var scale = PriceRefused<ArgumentOutOfRangeException>(good with { UnitPriceYenPerKwh = 18.40001m });
        Assert.Contains("Site S01's Ppa line has a unit price with more than 4 decimal places", scale.Message);
        var above = PriceRefused<ArgumentOutOfRangeException>(good with { UnitPriceYenPerKwh = 100_000m });
        Assert.Contains("Site S01's Ppa line has a unit price above 99,999.9999", above.Message);
        var rate = PriceRefused<ArgumentOutOfRangeException>(good with { TaxRatePercent = 101 });
        Assert.Contains("Site S01's Ppa line has a tax rate above 100", rate.Message);
        var empty = PriceRefused<ArgumentException>(good with { SiteCode = "" });
        Assert.Contains("Line number 1 has no site code", empty.Message);

        // 18 nines of energy at ¥1,000/kWh is 18 nines of yen, the most decimal(18,0) holds; 10^18 Wh is one yen more.
        const long Nines = 999_999_999_999_999_999;
        Assert.Equal(999_999_999_999_999_999m, InvoicePricing.LineAmount(Nines, 1000m));
        Assert.Equal("energyWh", Assert.Throws<ArgumentOutOfRangeException>(
            () => InvoicePricing.LineAmount(Nines + 1, 1000m)).ParamName);
        var amount = PriceRefused<ArgumentOutOfRangeException>(
            new("S01", LineKind.Ppa, Nines + 1, 1000m, 0));
        Assert.Contains("Site S01's Ppa line's amount would not fit decimal(18,0)", amount.Message);

        var taxable = Assert.Throws<ArgumentException>(() => InvoicePricing.Price(
            [new("S01", LineKind.Ppa, Nines, 1000m, 0), new("S01", LineKind.TopUp, 1, 1000m, 0)]));
        Assert.Equal("lines", taxable.ParamName);
        Assert.Contains("The lines at 0% sum to a taxable amount that would not fit decimal(18,0)", taxable.Message);

        var total = Assert.Throws<ArgumentException>(
            () => InvoicePricing.Price([new("S01", LineKind.Ppa, Nines, 1000m, 10)]));
        Assert.Equal("lines", total.ParamName);
        Assert.Contains("The invoice's total would not fit decimal(18,0)", total.Message);

        var e7 = Assert.Throws<ArgumentException>(
            () => InvoicePricing.LinesFor([new("S01", 1501, 1000, 500)], PpaPrice, TopUpPrice, Rate));
        Assert.Equal("siteTotals", e7.ParamName);
        Assert.Contains("Site S01's PPA and top-up energy", e7.Message);
        var emptyTotal = Assert.Throws<ArgumentException>(
            () => InvoicePricing.LinesFor([new("", 1500, 1000, 500)], PpaPrice, TopUpPrice, Rate));
        Assert.Equal("siteTotals", emptyTotal.ParamName);
        Assert.Contains("has no site code", emptyTotal.Message);
    }

    /// <summary>
    /// An invoice has one line per site and kind (SPEC.md section 2, <c>InvoiceLine</c>): two lines for S01's PPA
    /// share are refused, naming the site and the kind.
    /// </summary>
    [Fact]
    public void LineGivenTwiceRefused()
    {
        LineInput[] lines =
        [
            new("S01", LineKind.Ppa, 1000, PpaPrice, Rate),
            new("S01", LineKind.TopUp, 500, TopUpPrice, Rate),
            new("S01", LineKind.Ppa, 2000, PpaPrice, Rate),
        ];

        var twice = Assert.Throws<ArgumentException>(() => InvoicePricing.Price(lines));
        Assert.Equal("lines", twice.ParamName);
        Assert.Contains("S01", twice.Message);
        Assert.Contains("Ppa", twice.Message);
        Assert.Contains("given twice", twice.Message);
    }

    /// <summary>
    /// A priced invoice's lists cannot be written, even through a cast to <see cref="IList{T}"/>: adding to them and
    /// setting an item both throw, so its tax lines and total always agree with its lines.
    /// </summary>
    [Fact]
    public void PricedInvoiceCannotBeChanged()
    {
        var invoice = InvoicePricing.Price(
            [new("S01", LineKind.Ppa, 1000, PpaPrice, Rate), new("S01", LineKind.TopUp, 500, TopUpPrice, Rate)]);

        var lines = Assert.IsAssignableFrom<IList<PricedLine>>(invoice.Lines);
        Assert.Throws<NotSupportedException>(() => lines.Add(lines[0]));
        Assert.Throws<NotSupportedException>(() => lines[1] = lines[0]);

        var taxLines = Assert.IsAssignableFrom<IList<PricedTaxLine>>(invoice.TaxLines);
        Assert.Throws<NotSupportedException>(() => taxLines.Add(taxLines[0]));
        Assert.Throws<NotSupportedException>(() => taxLines[0] = taxLines[0]);
    }

    /// <summary>
    /// Prices a valid S02 line and then <paramref name="line"/>, asserts the refusal is a <typeparamref name="T"/>
    /// naming the parameter <c>lines</c>, and returns it.
    /// </summary>
    private static T PriceRefused<T>(LineInput line)
        where T : ArgumentException
    {
        var refused = Assert.Throws<T>(
            () => InvoicePricing.Price([new("S02", LineKind.Ppa, 1000, PpaPrice, Rate), line]));
        Assert.Equal("lines", refused.ParamName);
        return refused;
    }
}
