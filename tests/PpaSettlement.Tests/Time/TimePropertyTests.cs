using FsCheck;
using FsCheck.Fluent;
using FsCheck.Xunit;
using PpaSettlement.Core.Time;

namespace PpaSettlement.Tests.Time;

/// <summary>Rules H1 and H2 over generated months and instants, from 2000 to 2099, all built in UTC.</summary>
[Trait("Kind", "property")]
public sealed class TimePropertyTests
{
    private const int FirstYear = 2000, Years = 100;

    private static readonly DateTime FirstInstant = new(FirstYear, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    /// <summary>Any month of the range.</summary>
    private static readonly Arbitrary<BillingMonth> Months =
        Gen.Choose(0, Years * 12 - 1).Select(i => new BillingMonth(FirstYear + i / 12, i % 12 + 1)).ToArbitrary();

    /// <summary>Any half-hour start of the range, in UTC.</summary>
    private static readonly Arbitrary<DateTime> HalfHourStarts =
        Gen.Choose(0, (Years - 1) * 365 * HalfHour.PerDay).Select(i => FirstInstant + i * HalfHour.Length).ToArbitrary();

    /// <summary>
    /// H1: every half-hour of a month starts at a UTC instant at minute 0 or 30 with no seconds, one half-hour after
    /// the last, from the month's start to its end, 48 to each day.
    /// </summary>
    [Property]
    public Property IntervalsAlignToHalfHours() => Prop.ForAll(Months, month =>
    {
        var halfHours = month.HalfHours().ToList();
        return halfHours.All(h => h.Kind == DateTimeKind.Utc && h.Minute is 0 or 30 && h.Second == 0
                && HalfHour.IsAligned(h))
            && halfHours.Zip(halfHours.Skip(1)).All(p => p.Second - p.First == HalfHour.Length)
            && halfHours[0] == month.StartUtc
            && halfHours[^1] + HalfHour.Length == month.EndUtc
            && halfHours.Count == month.Days * 48;
    });

    /// <summary>
    /// H2: a half-hour belongs to exactly one billing month, the month of its JST date: it is among that month's
    /// half-hours, and neither the month before nor the month after holds it.
    /// </summary>
    [Property]
    public Property EachIntervalInOneMonth() => Prop.ForAll(HalfHourStarts, start =>
    {
        var month = BillingMonth.Containing(start);
        var jst = start + TimeSpan.FromHours(9);
        BillingMonth[] neighbours = [month.Previous, month, month.Next];
        return month.Year == jst.Year && month.Month == jst.Month
            && neighbours.Count(m => m.Contains(start)) == 1
            && neighbours.Count(m => m.HalfHours().Contains(start)) == 1
            && month.HalfHours().Contains(start);
    });
}
