namespace PpaSettlement.Core;

/// <summary>
/// What an invoice line charges for (SPEC.md section 2, <c>InvoiceLine</c>). Stored as its number, so each member's
/// number is fixed here and never reused.
/// </summary>
public enum LineKind
{
    /// <summary>The site's share of the plant's output, at the PPA price.</summary>
    Ppa = 0,

    /// <summary>The site's consumption the PPA share did not cover, at the top-up price.</summary>
    TopUp = 1,
}
