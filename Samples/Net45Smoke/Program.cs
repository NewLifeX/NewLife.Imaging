using System;
using NewLife.Imaging;
using NewLife.Imaging.Codecs;

namespace Net45Smoke;

internal static class Program
{
    private static Int32 Main()
    {
        var frame = ImageFrame.Create(16, 8, PixelFormat.Rgba32);
        for (var y = 0; y < frame.Height; y++)
        {
            var row = frame.GetRowSpan(y);
            for (var x = 0; x < frame.Width; x++)
            {
                var offset = x * 4;
                row[offset] = (Byte)(x * 16);
                row[offset + 1] = (Byte)(y * 32);
                row[offset + 2] = 128;
                row[offset + 3] = 255;
            }
        }

        var png = new PngCodec().Encode(frame);
        var decoded = ImageCodecs.Decode(png, PixelFormat.Rgba32);

        if (decoded.Width != frame.Width || decoded.Height != frame.Height) return Fail("size mismatch");

        var source = frame.GetPixelSpan();
        var target = decoded.GetPixelSpan();
        if (source.Length != target.Length) return Fail("buffer length mismatch");
        for (var i = 0; i < source.Length; i++)
        {
            if (source[i] != target[i]) return Fail("pixel mismatch at " + i);
        }

        Console.WriteLine("net45 smoke passed: PNG {0}x{1}, {2} bytes", decoded.Width, decoded.Height, png.Length);
        return 0;
    }

    private static Int32 Fail(String message)
    {
        Console.Error.WriteLine("net45 smoke failed: " + message);
        return 1;
    }
}
