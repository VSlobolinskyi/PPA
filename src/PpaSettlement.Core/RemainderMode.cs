namespace PpaSettlement.Core;

/// <summary>
/// Where the leftover Wh of a half-hour go once each site's share is rounded down (SPEC.md rule E4). Stored as its
/// number, so each member's number is fixed here and never reused.
/// </summary>
public enum RemainderMode
{
    /// <summary>One Wh each to the largest remainders; ties go to the lowest site code.</summary>
    LargestRemainder = 0,

    /// <summary>The whole remainder to the contract's designated site.</summary>
    DesignatedSite = 1,
}
