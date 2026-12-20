using System.Runtime.CompilerServices;
using DotNet.Testcontainers.Configurations;
using DotNet.Testcontainers.Images;

namespace PpaSettlement.IntegrationTests.Fixtures;

/// <summary>
/// Testcontainers' process-wide settings, set once when the test assembly loads, before any fixture builds a
/// container: the one place they are set, so no two fixtures race over them.
/// </summary>
public static class TestcontainersSetup
{
    /// <summary>
    /// Ryuk, the container Testcontainers starts to remove the others if the test process dies: Testcontainers
    /// 4.17.0's own default, pinned here by digest so neither an environment variable nor a properties file replaces it.
    /// </summary>
    public const string ResourceReaperImage =
        "testcontainers/ryuk:0.14.0"
        + "@sha256:7c1a8a9a47c780ed0f983770a662f80deb115d95cce3e2daa3d12115b8cd28f0";

    [ModuleInitializer]
    internal static void PinSettings()
    {
        TestcontainersSettings.ResourceReaperEnabled = true;
        TestcontainersSettings.ResourceReaperImage = new DockerImage(ResourceReaperImage);
    }
}
