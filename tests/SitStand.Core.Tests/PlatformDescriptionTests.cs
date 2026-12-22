using System.Runtime.InteropServices;
using SitStand.Core;

namespace SitStand.Core.Tests;

public class PlatformDescriptionTests
{
    [Fact]
    public void Windows_11_is_named_from_its_build_number()
    {
        // Windows 11 still reports version 10.0.
        var text = PlatformDescription.Describe(OSPlatform.Windows, new Version(10, 0, 26200), Architecture.X64, Architecture.X64, "Microsoft Windows 10.0.26200");

        Assert.Equal("Windows 11 (build 26200) · x64", text);
    }

    [Fact]
    public void Windows_10_before_build_22000()
    {
        var text = PlatformDescription.Describe(OSPlatform.Windows, new Version(10, 0, 19045), Architecture.X64, Architecture.X64, "");

        Assert.Equal("Windows 10 (build 19045) · x64", text);
    }

    [Theory]
    [InlineData(15, 2, 0, "macOS 15.2 · arm64")]
    [InlineData(14, 7, 1, "macOS 14.7.1 · arm64")]
    public void MacOS_shows_its_marketing_version(int major, int minor, int patch, string expected)
    {
        var text = PlatformDescription.Describe(OSPlatform.OSX, new Version(major, minor, patch), Architecture.Arm64, Architecture.Arm64, "Darwin 24.2.0");

        Assert.Equal(expected, text);
    }

    [Fact]
    public void An_emulated_process_shows_both_architectures()
    {
        var text = PlatformDescription.Describe(OSPlatform.Windows, new Version(10, 0, 26100), Architecture.Arm64, Architecture.X64, "");

        Assert.Equal("Windows 11 (build 26100) · arm64, running x64", text);
    }

    [Fact]
    public void Other_systems_use_the_runtime_description()
    {
        var text = PlatformDescription.Describe(OSPlatform.Linux, new Version(6, 8), Architecture.X64, Architecture.X64, " Ubuntu 24.04.1 LTS ");

        Assert.Equal("Ubuntu 24.04.1 LTS · x64", text);
    }

    [Fact]
    public void Current_names_the_system_and_architecture()
    {
        var text = PlatformDescription.Current;

        Assert.Contains(" · ", text);
        if (OperatingSystem.IsWindows()) Assert.StartsWith("Windows ", text);
        if (OperatingSystem.IsMacOS()) Assert.StartsWith("macOS ", text);
    }
}
