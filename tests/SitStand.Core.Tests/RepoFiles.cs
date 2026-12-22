namespace SitStand.Core.Tests;

/// <summary>Finds files in the repository the tests were built from, by walking up to SitStand.slnx.</summary>
internal static class RepoFiles
{
    public static string Root { get; } = FindRoot();

    public static string Path(params string[] parts) => System.IO.Path.Combine([Root, .. parts]);

    private static string FindRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
            if (File.Exists(System.IO.Path.Combine(dir.FullName, "SitStand.slnx"))) return dir.FullName;
        throw new InvalidOperationException("SitStand.slnx not found above " + AppContext.BaseDirectory);
    }
}
