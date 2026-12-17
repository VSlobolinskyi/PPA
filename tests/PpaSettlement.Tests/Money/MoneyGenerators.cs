using System.Globalization;
using FsCheck;
using FsCheck.Fluent;
using PpaSettlement.Core;
using PpaSettlement.Core.Money;
using PpaSettlement.Tests.Energy;
using FSharpGen = FsCheck.FSharp.Gen;

namespace PpaSettlement.Tests.Money;

/// <summary>
/// The money properties' generators. Each property is given its own <see cref="Arbitrary{T}"/> through
/// <c>Prop.ForAll</c>; nothing is registered for the test process.
/// </summary>
internal static class MoneyGenerators
{
    /// <summary>The largest energy a line is generated with: 10^12 Wh.</summary>
    public const long MaxEnergyWh = 1_000_000_000_000;

    /// <summary>The largest unit price <c>decimal(9,4)</c> holds, ¥99,999.9999, in ten-thousandths of a yen.</summary>
    private const int MaxPriceTenThousandths = 999_999_999;

    /// <summary>A month's energy of one kind: 0, small values, anywhere up to 10^12 Wh, and 10^12 itself.</summary>
    public static readonly Gen<long> EnergyWh = Gen.Frequency(
        (1, Gen.Constant(0L)),
        (3, Gen.Choose(1, 100_000).Select(v => (long)v)),
        (4, FSharpGen.Choose64(0, MaxEnergyWh)),
        (1, Gen.Constant(MaxEnergyWh)));

    /// <summary>
    /// A unit price at scale 4, as <c>decimal(9,4)</c> holds: 0, prices up to ¥100, anywhere up to ¥99,999.9999, and
    /// that bound itself.
    /// </summary>
    public static readonly Gen<decimal> UnitPrice = Gen.Frequency(
            (1, Gen.Constant(0)),
            (4, Gen.Choose(0, 1_000_000)),
            (3, Gen.Choose(0, MaxPriceTenThousandths)),
            (1, Gen.Constant(MaxPriceTenThousandths)))
        .Select(v => v / 10_000m);

    /// <summary>One line's energy and unit price.</summary>
    public static readonly Arbitrary<(long EnergyWh, decimal UnitPrice)> EnergyAndPrice = (
            from energyWh in EnergyWh
            from price in UnitPrice
            select (energyWh, price))
        .ToArbitrary();

    /// <summary>A tax rate: most often one of 0, 8 and 10, so lines share a rate; otherwise any from 0 to 100.</summary>
    public static readonly Gen<int> TaxRate = Gen.Frequency(
        (3, Gen.Elements(0, 8, 10)),
        (1, Gen.Choose(0, 100)));

    private static readonly string[] CodePool = ["S01", "S02", "S03", "S04", "S05", "S06", "S10", "s01"];

    /// <summary>The kinds a site's lines are of: both, as rule M1 emits them, or one of them alone.</summary>
    private static readonly Gen<LineKind[]> Kinds = Gen.Frequency(
        (4, Gen.Constant(new[] { LineKind.Ppa, LineKind.TopUp })),
        (1, Gen.Constant(new[] { LineKind.Ppa })),
        (1, Gen.Constant(new[] { LineKind.TopUp })));

    private static Gen<LineInput> Line(string siteCode, LineKind kind) =>
        from energyWh in EnergyWh
        from price in UnitPrice
        from rate in TaxRate
        select new LineInput(siteCode, kind, energyWh, price, rate);

    /// <summary>
    /// An invoice's lines: no site, or one to six distinct sites, each with lines of one or both kinds, each line at
    /// its own energy, price and rate, all given in a random order. No site and kind is given twice.
    /// </summary>
    public static readonly Arbitrary<InvoiceCase> Invoices = (
            from count in Gen.Frequency((1, Gen.Constant(0)), (8, Gen.Choose(1, 6)))
            from codes in Gen.Shuffle(CodePool)
            from kinds in Gen.ArrayOf(Kinds, count)
            from lines in Gen.CollectToArray(codes.Take(count)
                .Zip(kinds, (code, k) => k.Select(kind => Line(code, kind)))
                .SelectMany(line => line))
            from ordered in Gen.Shuffle(lines)
            select new InvoiceCase(ordered))
        .ToArbitrary();

    /// <summary>
    /// A generated month (<see cref="EnergyGenerators.Months"/>), and the PPA price, top-up price and tax rate it is
    /// invoiced at. A month's energy reaches long's range, so each price is capped where the month's whole consumption
    /// at that price, its tax at up to 100% included, still fits the 18 whole digits of <c>decimal(18,0)</c>, which
    /// pricing refuses to pass.
    /// </summary>
    public static readonly Arbitrary<(MonthCase Month, decimal PpaPrice, decimal TopUpPrice, int Rate)> PricedMonths = (
            from month in EnergyGenerators.Months.Generator
            let cap = PriceCap(month.HalfHours.Sum(h => h.Consumption.Sum(c => (decimal)c.ConsumptionWh)))
            from ppaPrice in UnitPrice
            from topUpPrice in UnitPrice
            from rate in TaxRate
            select (month, Math.Min(ppaPrice, cap), Math.Min(topUpPrice, cap), rate))
        .ToArbitrary();

    /// <summary>
    /// The largest price at scale 4, up to ¥99,999.9999, at which <paramref name="consumedWh"/> costs at most half of
    /// 18 nines in yen, so the taxable amount plus a tax of up to 100% fits 18 whole digits.
    /// </summary>
    private static decimal PriceCap(decimal consumedWh) => consumedWh == 0
        ? MaxPriceTenThousandths / 10_000m
        : Math.Min(MaxPriceTenThousandths / 10_000m,
            decimal.Floor(999_999_999_999_999_999m * 1000m / 2 / consumedWh * 10_000m) / 10_000m);
}

/// <summary>A generated invoice's lines. Its text names every line, so a failing case can be read back.</summary>
public sealed record InvoiceCase(LineInput[] Lines)
{
    public override string ToString() => Lines.Length == 0
        ? "no line"
        : string.Join("; ", Lines.Select(l => string.Create(CultureInfo.InvariantCulture,
            $"{l.SiteCode} {l.Kind} {l.EnergyWh} Wh at {l.UnitPriceYenPerKwh}, {l.TaxRatePercent}%")));
}
