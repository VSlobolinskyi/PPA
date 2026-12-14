namespace PpaSettlement.Core.Time;

/// <summary>
/// The metering and settlement interval (SPEC.md rule H1): a half-hour is identified by its start instant, in UTC,
/// at minute 0 or 30 with no seconds. JST is a whole number of half-hours from UTC, so a half-hour aligned in UTC is
/// aligned in JST too.
/// </summary>
public static class HalfHour
{
    public static readonly TimeSpan Length = TimeSpan.FromMinutes(30);

    public const int PerDay = 48;

    /// <summary>Whether <paramref name="instant"/> is in UTC and starts a half-hour: minute 0 or 30, nothing below.</summary>
    public static bool IsAligned(DateTime instant) =>
        instant.Kind == DateTimeKind.Utc && instant.Ticks % Length.Ticks == 0;
}
