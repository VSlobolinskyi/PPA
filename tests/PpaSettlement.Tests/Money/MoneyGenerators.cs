using FsCheck;
using FsCheck.Fluent;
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
}
