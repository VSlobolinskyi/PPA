namespace PpaSettlement.Core.Energy;

/// <summary>What part of a contract's allocation configuration <see cref="AllocationRule"/> refused.</summary>
public enum AllocationRuleRefusal
{
    /// <summary>The site list: empty, a site with no code, or a code listed twice.</summary>
    Sites,

    /// <summary>The remainder mode and the designated site: an unknown mode, or a designated site that does not fit it.</summary>
    Remainder,

    /// <summary>
    /// The month's fixed ratios (rule E3): ratios for some sites only, a code that is not the contract's, a ratio
    /// outside 0 to 1 or finer than six decimals, or ratios that do not sum to exactly 1.
    /// </summary>
    FixedRatios,
}

/// <summary>
/// A contract's allocation configuration for a month that the energy rules refuse (SPEC.md rule E3, and section 2's
/// <c>Contract</c> and <c>FixedRatio</c>): fixed ratios for some sites only, ratios that do not sum to exactly 1, a
/// ratio outside 0 to 1 or finer than six decimals, a designated site that does not match the remainder mode, or a
/// site list that is empty or repeats a code. Its own type, so a caller can tell a refused configuration from any other
/// <see cref="ArgumentException"/>, and <see cref="Kind"/> tells a refusal of the ratios, rule E3's, from the others.
/// </summary>
public sealed class InvalidAllocationRuleException : ArgumentException
{
    public InvalidAllocationRuleException(AllocationRuleRefusal kind, string reason, string? paramName)
        : base(reason, paramName)
    {
        Kind = kind;
        Reason = reason;
    }

    /// <summary>What part of the configuration was refused.</summary>
    public AllocationRuleRefusal Kind { get; }

    /// <summary>Why, as a sentence: the message without the parameter's name that <see cref="ArgumentException"/> adds.</summary>
    public string Reason { get; }
}
