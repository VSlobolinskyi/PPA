using System.Collections.ObjectModel;

namespace PpaSettlement.Core.Energy;

/// <summary>
/// One half-hour split across the contract's sites (SPEC.md section 4): the plant's output G, the surplus
/// S = G − Σ a_i, and each site's share, in the order the sites were given. Only
/// <see cref="HalfHourPipeline.Allocate"/> makes one, and its list cannot be changed, so S always matches its shares.
/// </summary>
public sealed class HalfHourAllocation
{
    internal HalfHourAllocation(long generationWh, long surplusWh, IList<SiteShare> sites)
    {
        GenerationWh = generationWh;
        SurplusWh = surplusWh;
        Sites = new ReadOnlyCollection<SiteShare>(sites);
    }

    /// <summary>The plant's output G in the half-hour.</summary>
    public long GenerationWh { get; }

    /// <summary>S = G − Σ a_i: the output no site received (rule E6).</summary>
    public long SurplusWh { get; }

    /// <summary>Each site's share, in the order the sites were given.</summary>
    public IReadOnlyList<SiteShare> Sites { get; }
}
