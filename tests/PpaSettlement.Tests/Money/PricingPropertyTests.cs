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
}
