namespace PpaSettlement.Core;

/// <summary>Where the leftover Wh of a half-hour go once each site's share is rounded down (SPEC.md rule E4).</summary>
public enum RemainderMode
{
    /// <summary>One Wh each to the largest remainders; ties go to the lowest site code.</summary>
    LargestRemainder,

    /// <summary>The whole remainder to the contract's designated site.</summary>
    DesignatedSite,
}
