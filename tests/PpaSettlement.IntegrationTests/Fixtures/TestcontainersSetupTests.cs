using DotNet.Testcontainers.Configurations;

namespace PpaSettlement.IntegrationTests.Fixtures;

[Trait("Kind", "unit")]
public sealed class TestcontainersSetupTests
{
    /// <summary>The module initializer has pinned Ryuk by digest before any test runs; no container is started.</summary>
    [Fact]
    public void ResourceReaperIsPinnedByDigest()
    {
        Assert.True(TestcontainersSettings.ResourceReaperEnabled);
        Assert.Equal(TestcontainersSetup.ResourceReaperImage, TestcontainersSettings.ResourceReaperImage.FullName);
    }
}
