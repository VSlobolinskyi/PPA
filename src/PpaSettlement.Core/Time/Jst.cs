namespace PpaSettlement.Core.Time;

/// <summary>
/// Japan Standard Time: UTC+9 all year, with no daylight saving (SPEC.md rule H1). The offset is fixed here, never read
/// from the machine's time zone, so every JST day has exactly 48 half-hours.
/// </summary>
public static class Jst
{
    public static readonly TimeSpan Offset = TimeSpan.FromHours(9);
}
