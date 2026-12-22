// Regenerates SitStand's icon files from the master artwork:
//
//   dotnet run scripts/generate-icons.cs
//
// Reads   artwork/SitStand-icon.png (1024 x 1024, transparent outside the rounded square)
// Writes  src/SitStand.App/Assets/SitStand.ico      Windows exe and window icon, 16-256 px
//         src/SitStand.App/Assets/SitStand-512.png  icon shown in the About window
//         src/SitStand.App/macos/AppIcon.icns       macOS app bundle icon, 16-1024 px
//
// The outputs are committed, so this only needs running when the artwork changes. SkiaSharp is used
// here at development time only; the app itself does not reference it.
#:package SkiaSharp@3.119.4
#:property PublishAot=false

using System.Buffers.Binary;
using System.Runtime.CompilerServices;
using SkiaSharp;

var root = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(ThisFile())!, ".."));
var masterPath = Path.Combine(root, "artwork", "SitStand-icon.png");
var assets = Path.Combine(root, "src", "SitStand.App", "Assets");
var macos = Path.Combine(root, "src", "SitStand.App", "macos");

using var master = LoadMaster(masterPath);
var cache = new Dictionary<int, byte[]>();
byte[] Png(int size) => cache.TryGetValue(size, out var png) ? png : cache[size] = EncodePng(Resize(master, size));

// Windows: the sizes Explorer, the taskbar and title bars ask for at 100-300 % scaling. Small sizes are
// 32-bit bitmaps, which every Windows icon reader accepts; 256 is PNG, as Windows expects at that size.
int[] icoSizes = [16, 20, 24, 32, 40, 48, 64, 96, 128, 256];
WriteIco(Path.Combine(assets, "SitStand.ico"), icoSizes, size => size >= 256 ? (true, Png(size)) : (false, Dib(Resize(master, size))));

// Large enough to stay sharp in the About window at 300 % scaling.
File.WriteAllBytes(Path.Combine(assets, "SitStand-512.png"), Png(512));

// macOS: one PNG per slot, standard and Retina (@2x) for 16, 32, 128, 256 and 512 points.
(string Type, int Pixels)[] icnsSlots =
[
    ("icp4", 16), ("icp5", 32), ("ic11", 32), ("ic12", 64), ("ic07", 128),
    ("ic13", 256), ("ic08", 256), ("ic14", 512), ("ic09", 512), ("ic10", 1024),
];
WriteIcns(Path.Combine(macos, "AppIcon.icns"), icnsSlots.Select(s => (s.Type, Png(s.Pixels))));

Console.WriteLine("Icons regenerated from " + Path.GetRelativePath(root, masterPath));
return 0;

static string ThisFile([CallerFilePath] string path = "") => path;

static SKBitmap LoadMaster(string path)
{
    using var codec = SKCodec.Create(path) ?? throw new InvalidOperationException($"Cannot read {path}");
    if (codec.Info.Width != 1024 || codec.Info.Height != 1024)
        throw new InvalidOperationException($"{path} must be 1024 x 1024; it is {codec.Info.Width} x {codec.Info.Height}.");
    var bitmap = new SKBitmap(new SKImageInfo(1024, 1024, SKColorType.Rgba8888, SKAlphaType.Premul));
    var result = codec.GetPixels(bitmap.Info, bitmap.GetPixels());
    if (result != SKCodecResult.Success) throw new InvalidOperationException($"Cannot decode {path}: {result}");
    return bitmap;
}

// Halve with a 2 x 2 average while that doesn't go below the target, then finish with a Mitchell cubic.
// Going straight from 1024 to 16 with one filter would alias the fine lines of the desk and chair.
static SKBitmap Resize(SKBitmap source, int size)
{
    var current = source;
    while (current.Width / 2 >= size)
    {
        var half = current.Width / 2;
        var next = current.Resize(new SKImageInfo(half, half, SKColorType.Rgba8888, SKAlphaType.Premul), new SKSamplingOptions(SKFilterMode.Linear));
        if (current != source) current.Dispose();
        current = next;
    }
    if (current.Width == size) return current == source ? source.Copy() : current;

    var result = current.Resize(new SKImageInfo(size, size, SKColorType.Rgba8888, SKAlphaType.Premul), new SKSamplingOptions(SKCubicResampler.Mitchell));
    if (current != source) current.Dispose();
    return result;
}

static byte[] EncodePng(SKBitmap bitmap)
{
    using (bitmap)
    using (var image = SKImage.FromBitmap(bitmap))
    using (var data = image.Encode(SKEncodedImageFormat.Png, 100))
        return data.ToArray();
}

// A 32-bit icon bitmap: BITMAPINFOHEADER (height doubled for the mask), bottom-up BGRA with straight alpha,
// then a 1-bit AND mask that marks the fully transparent pixels.
static byte[] Dib(SKBitmap bitmap)
{
    using (bitmap)
    using (var straight = new SKBitmap(new SKImageInfo(bitmap.Width, bitmap.Height, SKColorType.Bgra8888, SKAlphaType.Unpremul)))
    {
        using (var from = bitmap.PeekPixels())
        using (var to = straight.PeekPixels())
            if (!from.ReadPixels(to)) throw new InvalidOperationException("Pixel conversion failed.");

        int w = bitmap.Width, h = bitmap.Height;
        int maskStride = (w + 31) / 32 * 4;
        var pixels = straight.GetPixelSpan();
        using var ms = new MemoryStream();
        using var bw = new BinaryWriter(ms);
        bw.Write(40); bw.Write(w); bw.Write(h * 2); bw.Write((short)1); bw.Write((short)32);
        bw.Write(0); bw.Write(w * h * 4 + maskStride * h); bw.Write(0); bw.Write(0); bw.Write(0); bw.Write(0);
        for (int y = h - 1; y >= 0; y--) bw.Write(pixels.Slice(y * straight.RowBytes, w * 4));
        var mask = new byte[maskStride];
        for (int y = h - 1; y >= 0; y--)
        {
            Array.Clear(mask);
            for (int x = 0; x < w; x++)
                if (pixels[y * straight.RowBytes + x * 4 + 3] == 0) mask[x / 8] |= (byte)(0x80 >> (x % 8));
            bw.Write(mask);
        }
        bw.Flush();
        return ms.ToArray();
    }
}

static void WriteIco(string path, int[] sizes, Func<int, (bool IsPng, byte[] Data)> image)
{
    var entries = sizes.Select(size => (Size: size, image(size).Data)).ToList();
    using var fs = File.Create(path);
    using var bw = new BinaryWriter(fs);
    bw.Write((short)0); bw.Write((short)1); bw.Write((short)entries.Count);
    var offset = 6 + 16 * entries.Count;
    foreach (var (size, data) in entries)
    {
        bw.Write((byte)(size >= 256 ? 0 : size)); bw.Write((byte)(size >= 256 ? 0 : size));
        bw.Write((byte)0); bw.Write((byte)0); bw.Write((short)1); bw.Write((short)32);
        bw.Write(data.Length); bw.Write(offset);
        offset += data.Length;
    }
    foreach (var (_, data) in entries) bw.Write(data);
}

static void WriteIcns(string path, IEnumerable<(string Type, byte[] Png)> elements)
{
    var list = elements.ToList();
    var total = 8 + list.Sum(e => 8 + e.Png.Length);
    using var fs = File.Create(path);
    WriteHeader(fs, "icns", total);
    foreach (var (type, png) in list)
    {
        WriteHeader(fs, type, 8 + png.Length);
        fs.Write(png);
    }

    // Every ICNS header is a four-character type followed by a big-endian length that includes the header.
    static void WriteHeader(Stream stream, string type, int length)
    {
        Span<byte> header = stackalloc byte[8];
        System.Text.Encoding.ASCII.GetBytes(type, header);
        BinaryPrimitives.WriteInt32BigEndian(header[4..], length);
        stream.Write(header);
    }
}
