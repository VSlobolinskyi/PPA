namespace PpaSettlement.Core;

/// <summary>What an invoice line charges for (SPEC.md section 2, <c>InvoiceLine</c>).</summary>
public enum LineKind
{
    /// <summary>The site's share of the plant's output, at the PPA price.</summary>
    Ppa,

    /// <summary>The site's consumption the PPA share did not cover, at the top-up price.</summary>
    TopUp,
}
