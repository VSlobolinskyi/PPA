namespace PpaSettlement.Core.Energy;

/// <summary>
/// A contract's allocation configuration for a month that the energy rules refuse (SPEC.md rule E3, and section 2's
/// <c>Contract</c> and <c>FixedRatio</c>): fixed ratios for some sites only, ratios that do not sum to exactly 1, a
/// ratio outside 0 to 1 or finer than six decimals, a designated site that does not match the remainder mode, or a
/// site list that is empty or repeats a code. Its own type, so a caller can tell a refused configuration from any other
/// <see cref="ArgumentException"/>.
/// </summary>
public sealed class InvalidAllocationRuleException : ArgumentException
{
    public InvalidAllocationRuleException(string message)
        : base(message)
    {
    }

    public InvalidAllocationRuleException(string message, string? paramName)
        : base(message, paramName)
    {
    }
}
