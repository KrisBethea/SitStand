using System.Reflection;

namespace SitStand.Core;

/// <summary>
/// Which build of SitStand is running. Everything comes from the assembly attributes the SDK generates from
/// Directory.Build.props, so the version is written down in one place and nothing in the UI repeats it.
/// </summary>
/// <param name="Version">Semantic version without build metadata: <c>1.2.0</c>, or <c>1.2.0-dev</c> for a development build.</param>
/// <param name="Commit">The Git commit the build was made from, or null when it was built outside a Git checkout.</param>
public sealed record BuildInfo(string Version, string? Commit, string Copyright, string Description)
{
    private const int ShortCommitLength = 7;

    /// <summary>An official release has no pre-release label (<c>1.2.0</c>); every other build is a development build.</summary>
    public bool IsOfficialRelease => !Version.Contains('-');

    public string? ShortCommit => Commit is { Length: > ShortCommitLength } c ? c[..ShortCommitLength] : Commit;

    public static BuildInfo For(Assembly assembly)
    {
        var informational = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
                            ?? assembly.GetName().Version?.ToString(3)
                            ?? "0.0.0";
        var (version, commit) = ParseInformationalVersion(informational);
        return new BuildInfo(
            version,
            commit,
            assembly.GetCustomAttribute<AssemblyCopyrightAttribute>()?.Copyright ?? "",
            assembly.GetCustomAttribute<AssemblyDescriptionAttribute>()?.Description ?? "");
    }

    /// <summary>
    /// Splits an informational version such as <c>1.2.0-dev+1a2b3c4…</c> into the version and the commit.
    /// The SDK appends the commit as build metadata; if the metadata already had other parts, the commit is
    /// appended after a dot, so the last part that looks like a commit hash wins.
    /// </summary>
    public static (string Version, string? Commit) ParseInformationalVersion(string informationalVersion)
    {
        var value = informationalVersion.Trim();
        var plus = value.IndexOf('+');
        if (plus < 0) return (value, null);

        var commit = value[(plus + 1)..]
            .Split('.', StringSplitOptions.RemoveEmptyEntries)
            .LastOrDefault(IsCommitHash);
        return (value[..plus], commit);
    }

    private static bool IsCommitHash(string part) =>
        part.Length is >= ShortCommitLength and <= 64 && part.All(char.IsAsciiHexDigit);
}
