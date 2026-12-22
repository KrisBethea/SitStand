using System.Buffers.Binary;
using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace SitStand.Core.Tests;

/// <summary>
/// The icon files and version wiring that the Windows and macOS builds pick up. These check the files in the
/// repository; that the icon shows in Explorer and Finder is checked by hand (see README).
/// </summary>
public class AppIdentityTests
{
    private static readonly string AppDir = RepoFiles.Path("src", "SitStand.App");

    [Fact]
    public void Master_artwork_is_a_1024_pixel_png_with_transparency()
    {
        var png = File.ReadAllBytes(RepoFiles.Path("artwork", "SitStand-icon.png"));

        Assert.Equal((1024, 1024), PngSize(png));
        Assert.Equal(6, png[25]); // IHDR colour type 6: RGBA, so the corners outside the rounded square stay clear
    }

    [Fact]
    public void Windows_icon_has_every_size_from_16_to_256_and_each_image_is_valid()
    {
        var ico = File.ReadAllBytes(Path.Combine(AppDir, "Assets", "SitStand.ico"));
        Assert.Equal(0, U16(ico, 0));
        Assert.Equal(1, U16(ico, 2)); // 1 = icon, not cursor

        var sizes = new List<int>();
        var end = 6 + 16 * U16(ico, 4);
        foreach (var (size, offset, length) in IcoEntries(ico).OrderBy(e => e.Offset))
        {
            Assert.True(offset >= end, $"{size}px image overlaps the previous one");
            Assert.True(offset + length <= ico.Length, $"{size}px image runs past the end of the file");
            end = offset + length;

            var image = ico.AsSpan(offset, length);
            if (IsPng(image))
            {
                Assert.Equal((size, size), PngSize(image));
            }
            else
            {
                // 32-bit bitmap: BITMAPINFOHEADER with the height doubled for the AND mask, then pixels, then mask.
                Assert.Equal(40, BinaryPrimitives.ReadInt32LittleEndian(image));
                Assert.Equal(size, BinaryPrimitives.ReadInt32LittleEndian(image[4..]));
                Assert.Equal(size * 2, BinaryPrimitives.ReadInt32LittleEndian(image[8..]));
                Assert.Equal(32, BinaryPrimitives.ReadInt16LittleEndian(image[14..]));
                var maskStride = (size + 31) / 32 * 4;
                Assert.Equal(40 + size * size * 4 + maskStride * size, length);
            }
            sizes.Add(size);
        }

        Assert.Equal(new[] { 16, 20, 24, 32, 40, 48, 64, 96, 128, 256 }, sizes.Order());
    }

    [Fact]
    public void MacOS_icon_has_every_standard_and_retina_size()
    {
        var icns = File.ReadAllBytes(Path.Combine(AppDir, "macos", "AppIcon.icns"));
        Assert.Equal("icns", Encoding.ASCII.GetString(icns, 0, 4));
        Assert.Equal(icns.Length, BinaryPrimitives.ReadInt32BigEndian(icns.AsSpan(4)));

        var found = new Dictionary<string, (int, int)>();
        for (var at = 8; at < icns.Length;)
        {
            var type = Encoding.ASCII.GetString(icns, at, 4);
            var length = BinaryPrimitives.ReadInt32BigEndian(icns.AsSpan(at + 4));
            Assert.True(length > 8 && at + length <= icns.Length, $"{type} has a bad length");
            var image = icns.AsSpan(at + 8, length - 8);
            Assert.True(IsPng(image), $"{type} is not a PNG");
            found[type] = PngSize(image);
            at += length;
        }

        var expected = new Dictionary<string, (int, int)>
        {
            ["icp4"] = (16, 16), ["icp5"] = (32, 32), ["ic11"] = (32, 32), ["ic12"] = (64, 64),
            ["ic07"] = (128, 128), ["ic13"] = (256, 256), ["ic08"] = (256, 256), ["ic14"] = (512, 512),
            ["ic09"] = (512, 512), ["ic10"] = (1024, 1024),
        };
        Assert.Equal(expected, found);
    }

    [Fact]
    public void About_window_image_is_512_pixels()
    {
        var png = File.ReadAllBytes(Path.Combine(AppDir, "Assets", "SitStand-512.png"));

        Assert.Equal((512, 512), PngSize(png));
    }

    [Fact]
    public void Windows_exe_uses_the_generated_icon()
    {
        var project = XDocument.Load(Path.Combine(AppDir, "SitStand.App.csproj"));
        var icon = project.Descendants("ApplicationIcon").Single().Value;

        Assert.Equal(@"Assets\SitStand.ico", icon);
        Assert.True(File.Exists(Path.Combine(AppDir, icon.Replace('\\', Path.DirectorySeparatorChar))));
    }

    [Fact]
    public void MacOS_bundle_names_the_icon_and_takes_its_version_from_the_build()
    {
        var plist = PlistStrings(Path.Combine(AppDir, "macos", "Info.plist"));
        var script = File.ReadAllText(RepoFiles.Path("scripts", "bundle-macos.sh"));

        Assert.Equal("AppIcon", plist["CFBundleIconFile"]);
        Assert.True(File.Exists(Path.Combine(AppDir, "macos", "AppIcon.icns")));
        Assert.Contains("AppIcon.icns", script);

        // Placeholders: the bundle script writes VersionPrefix from Directory.Build.props over them.
        Assert.Equal("0.0.0", plist["CFBundleShortVersionString"]);
        Assert.Equal("0.0.0", plist["CFBundleVersion"]);
        Assert.Contains("-getProperty:VersionPrefix", script);
        Assert.Contains("Set :CFBundleShortVersionString $VERSION", script);
        Assert.Contains("Set :CFBundleVersion $VERSION", script);
    }

    [Fact]
    public void No_source_file_hardcodes_the_release_version()
    {
        var props = XDocument.Load(RepoFiles.Path("Directory.Build.props"));
        var version = props.Descendants("VersionPrefix").Single().Value;
        var sep = Path.DirectorySeparatorChar;

        var offenders = Directory.EnumerateFiles(RepoFiles.Path("src"), "*", SearchOption.AllDirectories)
            .Where(f => f.EndsWith(".cs") || f.EndsWith(".axaml") || f.EndsWith(".plist"))
            .Where(f => !f.Contains($"{sep}obj{sep}") && !f.Contains($"{sep}bin{sep}"))
            .Where(f => File.ReadAllText(f).Contains(version))
            .Select(f => Path.GetRelativePath(RepoFiles.Root, f));

        Assert.Empty(offenders);
    }

    private static IEnumerable<(int Size, int Offset, int Length)> IcoEntries(byte[] ico)
    {
        for (var i = 0; i < U16(ico, 4); i++)
        {
            var e = 6 + 16 * i;
            var width = ico[e] == 0 ? 256 : ico[e];
            var height = ico[e + 1] == 0 ? 256 : ico[e + 1];
            Assert.Equal(width, height);
            Assert.Equal(32, U16(ico, e + 6));
            yield return (width, BinaryPrimitives.ReadInt32LittleEndian(ico.AsSpan(e + 12)), BinaryPrimitives.ReadInt32LittleEndian(ico.AsSpan(e + 8)));
        }
    }

    private static int U16(byte[] bytes, int at) => BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(at));

    private static readonly byte[] PngSignature = [0x89, (byte)'P', (byte)'N', (byte)'G', 0x0D, 0x0A, 0x1A, 0x0A];

    private static bool IsPng(ReadOnlySpan<byte> data) => data.StartsWith(PngSignature);

    private static (int Width, int Height) PngSize(ReadOnlySpan<byte> png)
    {
        Assert.True(IsPng(png), "not a PNG");
        Assert.Equal("IHDR", Encoding.ASCII.GetString(png.Slice(12, 4)));
        return (BinaryPrimitives.ReadInt32BigEndian(png[16..]), BinaryPrimitives.ReadInt32BigEndian(png[20..]));
    }

    private static Dictionary<string, string> PlistStrings(string path)
    {
        using var reader = XmlReader.Create(path, new XmlReaderSettings { DtdProcessing = DtdProcessing.Ignore });
        var dict = XDocument.Load(reader).Root!.Element("dict")!;
        return dict.Elements("key")
            .Select(k => (Key: k.Value, Value: k.ElementsAfterSelf().First()))
            .Where(p => p.Value.Name == "string")
            .ToDictionary(p => p.Key, p => p.Value.Value);
    }
}
