namespace PpaSettlement.Testing;

/// <summary>The repository's root: the folder that holds <c>PpaSettlement.slnx</c>, found from the test assembly up.</summary>
public static class RepositoryRoot
{
    public static string Find()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "PpaSettlement.slnx")))
            {
                return dir.FullName;
            }
        }
        throw new DirectoryNotFoundException(
            $"No folder holding PpaSettlement.slnx above {AppContext.BaseDirectory}");
    }
}
