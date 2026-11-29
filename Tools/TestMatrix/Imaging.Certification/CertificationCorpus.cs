using System.Buffers.Binary;

using NewLife.Imaging;

namespace Imaging.Certification;

/// <summary>确定性语料；全部使用整数运算，避免不同平台浮点实现造成像素差异。</summary>
internal sealed class CorpusImage
{
    public String Name { get; }
    public ImageFrame Frame { get; }
    public PixelFormat CanonicalFormat { get; }
    public Boolean HasAlpha { get; }

    public CorpusImage(String name, ImageFrame frame, PixelFormat canonicalFormat, Boolean hasAlpha = false)
    {
        Name = name;
        Frame = frame;
        CanonicalFormat = canonicalFormat;
        HasAlpha = hasAlpha;
    }
}

internal static class CertificationCorpus
{
    private static readonly Dictionary<String, CorpusImage> _images = new(StringComparer.OrdinalIgnoreCase)
    {
        ["photo"] = CreatePhoto(),
        ["screenshot"] = CreateScreenshot(),
        ["alpha"] = CreateAlpha(),
        ["noise"] = CreateNoise(),
        ["edge1x1"] = CreateEdge(),
        ["solid1x1"] = CreateSolid1x1(),
        ["odd"] = CreateOdd(),
        ["gray16"] = CreateGray16(),
        ["rgb48"] = CreateRgb48(),
        ["float"] = CreateFloat(),
        ["cmyk"] = CreateCmyk(),
        ["icon"] = CreateIcon(),
    };

    public static IReadOnlyCollection<CorpusImage> All => _images.Values;

    public static CorpusImage Get(String name) => _images.TryGetValue(name, out var image)
        ? image
        : throw new ArgumentException($"Unknown corpus: {name}");

    private static CorpusImage CreatePhoto()
    {
        const Int32 size = 256;
        var frame = ImageFrame.Create(size, size, PixelFormat.Rgba32);
        for (var y = 0; y < size; y++)
        {
            var row = frame.GetRowSpan(y);
            for (var x = 0; x < size; x++)
            {
                var n1 = Sample(x, y, 64, 11);
                var n2 = Sample(x, y, 32, 23);
                var n3 = Sample(x, y, 16, 37);
                var grain = (Int32)(Hash(x, y, 99) & 15) - 8;

                var i = x * 4;
                row[i] = Clamp(40 + n1 * 3 / 4 + grain);
                row[i + 1] = Clamp(30 + n2 * 3 / 4 + grain);
                row[i + 2] = Clamp(25 + n3 * 3 / 4 + grain);
                row[i + 3] = 255;
            }
        }

        return new CorpusImage("photo", frame, PixelFormat.Rgba32);
    }

    private static CorpusImage CreateScreenshot()
    {
        const Int32 width = 320;
        const Int32 height = 240;
        var frame = ImageFrame.Create(width, height, PixelFormat.Rgba32);
        Fill(frame, 0, 0, width, height, 244, 246, 249, 255);
        Fill(frame, 0, 0, width, 32, 32, 78, 145, 255);
        Fill(frame, 0, 32, 64, height - 32, 252, 253, 255, 255);
        for (var i = 0; i < 7; i++)
            Fill(frame, 8, 44 + i * 24, 48 - i * 3, 8, 90, 98, 112, 255);
        for (var row = 0; row < 2; row++)
        {
            for (var col = 0; col < 3; col++)
            {
                var x = 80 + col * 78;
                var y = 44 + row * 92;
                Fill(frame, x, y, 70, 80, 255, 255, 255, 255);
                Fill(frame, x, y, 70, 2, 205, 212, 224, 255);
                Fill(frame, x + 6, y + 8, 28, 8, (Byte)(40 + row * 55), (Byte)(110 + col * 40), 170, 255);
                for (var line = 0; line < 4; line++)
                    Fill(frame, x + 6, y + 24 + line * 10, 50 - line * 7, 4, 112, 118, 128, 255);
            }
        }
        for (var x = 0; x < width; x++)
        {
            var y = 220 - (Math.Abs(x - 160) * 40 / 160);
            Fill(frame, x, y, 1, 3, 220, 80, 60, 255);
        }

        return new CorpusImage("screenshot", frame, PixelFormat.Rgba32);
    }

    private static CorpusImage CreateAlpha()
    {
        const Int32 size = 128;
        var frame = ImageFrame.Create(size, size, PixelFormat.Rgba32);
        var radius = size * size / 4;
        for (var y = 0; y < size; y++)
        {
            var row = frame.GetRowSpan(y);
            for (var x = 0; x < size; x++)
            {
                var dx = x - size / 2;
                var dy = y - size / 2;
                var d = dx * dx + dy * dy;
                var alpha = Math.Clamp(255 - d * 255 / radius, 0, 255);
                var n1 = Sample(x, y, 16, 51);
                var n2 = Sample(x, y, 16, 67);

                var i = x * 4;
                row[i] = Clamp(60 + n1 * 2 / 3);
                row[i + 1] = Clamp(50 + n2 * 2 / 3);
                row[i + 2] = Clamp(70 + n1 / 2);
                row[i + 3] = (Byte)alpha;
            }
        }

        return new CorpusImage("alpha", frame, PixelFormat.Rgba32, true);
    }

    private static CorpusImage CreateNoise()
    {
        const Int32 size = 64;
        var frame = ImageFrame.Create(size, size, PixelFormat.Rgba32);
        for (var y = 0; y < size; y++)
        {
            var row = frame.GetRowSpan(y);
            for (var x = 0; x < size; x++)
            {
                var i = x * 4;
                row[i] = (Byte)Hash(x, y, 101);
                row[i + 1] = (Byte)Hash(x, y, 103);
                row[i + 2] = (Byte)Hash(x, y, 107);
                row[i + 3] = 255;
            }
        }

        return new CorpusImage("noise", frame, PixelFormat.Rgba32);
    }

    private static CorpusImage CreateEdge()
    {
        var frame = ImageFrame.Create(1, 1, PixelFormat.Rgba32);
        var row = frame.GetRowSpan(0);
        row[0] = 17;
        row[1] = 34;
        row[2] = 51;
        row[3] = 68;

        return new CorpusImage("edge1x1", frame, PixelFormat.Rgba32, true);
    }

    private static CorpusImage CreateSolid1x1()
    {
        var frame = ImageFrame.Create(1, 1, PixelFormat.Rgba32);
        var row = frame.GetRowSpan(0);
        row[0] = 17;
        row[1] = 34;
        row[2] = 51;
        row[3] = 255;

        return new CorpusImage("solid1x1", frame, PixelFormat.Rgba32);
    }

    private static CorpusImage CreateOdd()
    {
        const Int32 width = 17;
        const Int32 height = 9;
        var frame = ImageFrame.Create(width, height, PixelFormat.Rgba32);
        for (var y = 0; y < height; y++)
        {
            var row = frame.GetRowSpan(y);
            for (var x = 0; x < width; x++)
            {
                var i = x * 4;
                row[i] = (Byte)(x * 255 / (width - 1));
                row[i + 1] = (Byte)(y * 255 / (height - 1));
                row[i + 2] = (Byte)((x + y) * 255 / (width + height - 2));
                row[i + 3] = 255;
            }
        }

        return new CorpusImage("odd", frame, PixelFormat.Rgba32);
    }

    private static CorpusImage CreateGray16()
    {
        const Int32 width = 32;
        const Int32 height = 16;
        var frame = ImageFrame.Create(width, height, PixelFormat.Gray16);
        for (var y = 0; y < height; y++)
        {
            var row = frame.GetRowSpan(y);
            for (var x = 0; x < width; x++)
            {
                var value = (UInt16)((x * 65535 / (width - 1) + y * 257) & 0xFFFF);
                BinaryPrimitives.WriteUInt16LittleEndian(row.Slice(x * 2), value);
            }
        }

        return new CorpusImage("gray16", frame, PixelFormat.Gray16);
    }

    private static CorpusImage CreateRgb48()
    {
        const Int32 width = 16;
        const Int32 height = 8;
        var frame = ImageFrame.Create(width, height, PixelFormat.Rgb48);
        for (var y = 0; y < height; y++)
        {
            var row = frame.GetRowSpan(y);
            for (var x = 0; x < width; x++)
            {
                var i = x * 6;
                BinaryPrimitives.WriteUInt16LittleEndian(row.Slice(i), (UInt16)(x * 65535 / (width - 1)));
                BinaryPrimitives.WriteUInt16LittleEndian(row.Slice(i + 2), (UInt16)(y * 65535 / (height - 1)));
                BinaryPrimitives.WriteUInt16LittleEndian(row.Slice(i + 4), (UInt16)((x + y) * 65535 / (width + height - 2)));
            }
        }

        return new CorpusImage("rgb48", frame, PixelFormat.Rgb48);
    }

    private static CorpusImage CreateFloat()
    {
        const Int32 width = 16;
        const Int32 height = 8;
        var frame = ImageFrame.Create(width, height, PixelFormat.RgbFloat32);
        for (var y = 0; y < height; y++)
        {
            var row = frame.GetRowSpan(y);
            for (var x = 0; x < width; x++)
            {
                var i = x * 12;
                BinaryPrimitives.WriteSingleLittleEndian(row.Slice(i), x / (width - 1.0f));
                BinaryPrimitives.WriteSingleLittleEndian(row.Slice(i + 4), y / (height - 1.0f));
                BinaryPrimitives.WriteSingleLittleEndian(row.Slice(i + 8), (x + y) / (width + height - 2.0f));
            }
        }

        return new CorpusImage("float", frame, PixelFormat.RgbFloat32);
    }

    private static CorpusImage CreateCmyk()
    {
        const Int32 width = 16;
        const Int32 height = 8;
        var frame = ImageFrame.Create(width, height, PixelFormat.Cmyk32);
        for (var y = 0; y < height; y++)
        {
            var row = frame.GetRowSpan(y);
            for (var x = 0; x < width; x++)
            {
                var i = x * 4;
                row[i] = (Byte)(x * 255 / (width - 1));
                row[i + 1] = (Byte)(y * 255 / (height - 1));
                row[i + 2] = (Byte)((x + y) * 255 / (width + height - 2));
                row[i + 3] = 32;
            }
        }

        return new CorpusImage("cmyk", frame, PixelFormat.Cmyk32);
    }

    private static CorpusImage CreateIcon()
    {
        const Int32 size = 32;
        var frame = ImageFrame.Create(size, size, PixelFormat.Rgba32);
        for (var y = 0; y < size; y++)
        {
            var row = frame.GetRowSpan(y);
            for (var x = 0; x < size; x++)
            {
                var dx = x - size / 2;
                var dy = y - size / 2;
                var inside = dx * dx + dy * dy <= (size / 2 - 2) * (size / 2 - 2);
                var i = x * 4;
                row[i] = inside ? (Byte)220 : (Byte)0;
                row[i + 1] = inside ? (Byte)80 : (Byte)0;
                row[i + 2] = inside ? (Byte)60 : (Byte)0;
                row[i + 3] = inside ? (Byte)255 : (Byte)0;
            }
        }

        return new CorpusImage("icon", frame, PixelFormat.Rgba32, true);
    }

    private static void Fill(ImageFrame frame, Int32 x, Int32 y, Int32 width, Int32 height, Byte r, Byte g, Byte b, Byte a)
    {
        var right = Math.Min(frame.Width, x + width);
        var bottom = Math.Min(frame.Height, y + height);
        for (var row = Math.Max(0, y); row < bottom; row++)
        {
            var span = frame.GetRowSpan(row);
            for (var col = Math.Max(0, x); col < right; col++)
            {
                var i = col * 4;
                span[i] = r;
                span[i + 1] = g;
                span[i + 2] = b;
                span[i + 3] = a;
            }
        }
    }

    private static Byte Sample(Int32 x, Int32 y, Int32 scale, Int32 seed)
    {
        var gx = x / scale;
        var gy = y / scale;
        var fx = x % scale;
        var fy = y % scale;
        var a = (Int32)(Hash(gx, gy, seed) & 255);
        var b = (Int32)(Hash(gx + 1, gy, seed) & 255);
        var c = (Int32)(Hash(gx, gy + 1, seed) & 255);
        var d = (Int32)(Hash(gx + 1, gy + 1, seed) & 255);
        var top = (a * (scale - fx) + b * fx) / scale;
        var bottom = (c * (scale - fx) + d * fx) / scale;

        return (Byte)((top * (scale - fy) + bottom * fy) / scale);
    }

    private static UInt32 Hash(Int32 x, Int32 y, Int32 seed)
    {
        var value = (UInt32)(x * 374761393 + y * 668265263 + seed * 1442695041);
        value ^= value >> 16;
        value *= 0x7FEB352D;
        value ^= value >> 15;
        value *= 0x846CA68B;
        value ^= value >> 16;

        return value;
    }

    private static Byte Clamp(Int32 value) => (Byte)Math.Clamp(value, 0, 255);
}

internal static class Hashing
{
    public static String Sha256(ReadOnlySpan<Byte> data) => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(data)).ToLowerInvariant();
}
