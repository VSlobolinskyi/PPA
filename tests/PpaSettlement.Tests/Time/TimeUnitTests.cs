using PpaSettlement.Core.Time;

namespace PpaSettlement.Tests.Time;

/// <summary>Rule H2 on SPEC.md's own example, November 2026. Every instant is built in UTC, never from the clock.</summary>
[Trait("Kind", "unit")]
public sealed class TimeUnitTests
{
    private static readonly BillingMonth November2026 = new(2026, 11);

    [Fact]
    public void NovemberHas1440HalfHours()
    {
        var halfHours = November2026.HalfHours().ToList();

        Assert.Equal(1440, November2026.HalfHourCount);
        Assert.Equal(30 * 48, halfHours.Count);
        Assert.Equal(new DateTime(2026, 10, 31, 15, 0, 0, DateTimeKind.Utc), halfHours[0]);
        Assert.Equal(new DateTime(2026, 11, 30, 14, 30, 0, DateTimeKind.Utc), halfHours[^1]);
        Assert.All(halfHours, h => Assert.Equal(DateTimeKind.Utc, h.Kind));
    }

    [Fact]
    public void MonthBoundaryIsUtc15()
    {
        var start = new DateTime(2026, 10, 31, 15, 0, 0, DateTimeKind.Utc);
        var end = new DateTime(2026, 11, 30, 15, 0, 0, DateTimeKind.Utc);

        Assert.Equal(start, November2026.StartUtc);
        Assert.Equal(DateTimeKind.Utc, November2026.StartUtc.Kind);
        Assert.Equal(end, November2026.EndUtc);
        Assert.Equal(end, new BillingMonth(2026, 12).StartUtc);
        Assert.Equal(new DateTime(2026, 12, 31, 15, 0, 0, DateTimeKind.Utc), new BillingMonth(2027, 1).StartUtc);

        // The first nine UTC hours of 1 November are still November in JST; 14:30 UTC on 31 October is October.
        Assert.Equal(new BillingMonth(2026, 10), BillingMonth.Containing(start - HalfHour.Length));
        Assert.Equal(November2026, BillingMonth.Containing(start));
        Assert.Equal(November2026, BillingMonth.Containing(new DateTime(2026, 11, 1, 8, 30, 0, DateTimeKind.Utc)));
        Assert.Equal(November2026, BillingMonth.Containing(end - HalfHour.Length));
        Assert.Equal(new BillingMonth(2026, 12), BillingMonth.Containing(end));
        Assert.Equal(new DateOnly(2026, 11, 1), November2026.FirstDay);
        Assert.Equal(November2026, BillingMonth.FromFirstDay(new DateOnly(2026, 11, 1)));
    }

    [Fact]
    public void NonUtcInstantRefused()
    {
        var unspecified = new DateTime(2026, 11, 1, 0, 0, 0, DateTimeKind.Unspecified);
        var local = new DateTime(2026, 11, 1, 0, 0, 0, DateTimeKind.Local);

        Assert.Throws<ArgumentException>(() => BillingMonth.Containing(unspecified));
        Assert.Throws<ArgumentException>(() => BillingMonth.Containing(local));
        Assert.Throws<ArgumentException>(() => November2026.Contains(unspecified));
        Assert.False(HalfHour.IsAligned(unspecified));
        Assert.Throws<ArgumentException>(() => BillingMonth.FromFirstDay(new DateOnly(2026, 11, 2)));
    }
}
