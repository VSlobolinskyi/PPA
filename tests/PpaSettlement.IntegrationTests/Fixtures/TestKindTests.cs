using PpaSettlement.Testing;

namespace PpaSettlement.IntegrationTests.Fixtures;

/// <summary>Every test of this project carries exactly one <c>Kind</c> trait (<see cref="TestKindCheck"/>).</summary>
[Trait("Kind", "unit")]
public sealed class TestKindTests
{
    [Fact]
    public void EveryTestHasOneKind()
    {
        var wrong = TestKindCheck.TestsWithoutOneKind(typeof(TestKindTests).Assembly);

        Assert.True(wrong.Count == 0,
            "Each test needs exactly one Kind trait, one of " + string.Join(", ", TestKinds.All)
            + "; these do not:" + Environment.NewLine + string.Join(Environment.NewLine, wrong));
    }
}
