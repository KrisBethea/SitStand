using System.Runtime.InteropServices;

namespace SitStand.Core;

/// <summary>
/// A short, readable description of the operating system and architecture, for the About window and bug
/// reports: "Windows 11 (build 26200) · x64", "macOS 15.2 · arm64".
/// </summary>
public static class PlatformDescription
{
    public static string Current { get; } = Describe(
        CurrentOperatingSystem(),
        Environment.OSVersion.Version,
        RuntimeInformation.OSArchitecture,
        RuntimeInformation.ProcessArchitecture,
        RuntimeInformation.OSDescription);

    /// <param name="os">Which operating system; anything other than Windows or macOS uses <paramref name="osDescription"/>.</param>
    /// <param name="version">The OS version (.NET reports the real version on both Windows and macOS).</param>
    /// <param name="processArchitecture">What this process runs as; shown only when it differs from the OS, e.g. x64 under emulation.</param>
    public static string Describe(OSPlatform os, Version version, Architecture osArchitecture,
        Architecture processArchitecture, string osDescription)
    {
        var system = os == OSPlatform.Windows ? Windows(version)
            : os == OSPlatform.OSX ? MacOS(version)
            : osDescription.Trim();

        var architecture = Name(osArchitecture);
        if (processArchitecture != osArchitecture) architecture += $", running {Name(processArchitecture)}";

        return $"{system} · {architecture}";
    }

    private static OSPlatform CurrentOperatingSystem() =>
        OperatingSystem.IsWindows() ? OSPlatform.Windows
        : OperatingSystem.IsMacOS() ? OSPlatform.OSX
        : OperatingSystem.IsLinux() ? OSPlatform.Linux
        : OSPlatform.FreeBSD;

    // Windows 11 still reports itself as version 10.0; build 22000 was the first Windows 11 build.
    private static string Windows(Version v) => v.Major == 10
        ? $"Windows {(v.Build >= 22000 ? 11 : 10)} (build {v.Build})"
        : $"Windows {v.Major}.{v.Minor} (build {v.Build})";

    private static string MacOS(Version v) => v.Build > 0 ? $"macOS {v.Major}.{v.Minor}.{v.Build}" : $"macOS {v.Major}.{v.Minor}";

    private static string Name(Architecture architecture) => architecture switch
    {
        Architecture.X64 => "x64",
        Architecture.Arm64 => "arm64",
        Architecture.X86 => "x86",
        Architecture.Arm => "arm",
        _ => architecture.ToString().ToLowerInvariant(),
    };
}
