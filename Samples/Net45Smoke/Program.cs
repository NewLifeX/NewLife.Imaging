using System;
using NewLife.Imaging;
using NewLife.Imaging.Codecs;
using NewLife.Imaging.Drawing;
using NewLife.Imaging.Processing;

namespace Net45Smoke;

internal static class Program
{
    private static Int32 Main()
    {
        var frame = ImageFrame.Create(32, 24, PixelFormat.Rgba32);
        for (var y = 0; y < frame.Height; y++)
        {
            var row = frame.GetRowSpan(y);
            for (var x = 0; x < frame.Width; x++)
            {
                var offset = x * 4;
                row[offset] = (Byte)(x * 8);
                row[offset + 1] = (Byte)(y * 10);
                row[offset + 2] = (Byte)((x + y) * 4);
                row[offset + 3] = 255;
            }
        }

        var failures = 0;
        Check("PNG", () => RoundTrip(new PngCodec(), frame, true), ref failures);
        Check("JPEG", () => RoundTrip(new JpegCodec(), frame, false), ref failures);
        Check("GIF", () => RoundTrip(new GifCodec(), frame, false), ref failures);
        Check("BMP", () => RoundTrip(new BmpCodec(), frame, true), ref failures);
        Check("TIFF", () => RoundTrip(new TiffCodec(), frame, true), ref failures);
        Check("WebP", () => RoundTrip(new WebPCodec(), frame, true), ref failures);
        Check("QOI", () => RoundTrip(new QoiCodec(), frame, true), ref failures);
        Check("PNM", () => RoundTrip(new PnmCodec(), frame, true), ref failures);

        var icon = ImageFrame.Create(32, 32, PixelFormat.Rgba32);
        var iconPixels = icon.GetPixelSpan();
        for (var i = 0; i < iconPixels.Length; i++) iconPixels[i] = 128;
        Check("ICO", () => RoundTrip(new IcoCodec(), icon, true), ref failures);

        Check("Processing", () =>
        {
            var resized = ImageProcessor.Resize(frame, 16, 12);
            if (resized.Width != 16 || resized.Height != 12) throw new InvalidOperationException("resize");

            var gray = ImageProcessor.ToGrayscale(frame);
            if (gray.Format != PixelFormat.Gray8) throw new InvalidOperationException("grayscale");

            var blurred = ImageProcessor.Blur(frame, 1);
            if (blurred.Width != frame.Width) throw new InvalidOperationException("blur");
        }, ref failures);

        Check("Drawing", () =>
        {
            var canvas = new ImageCanvas(ImageFrame.Create(32, 24, PixelFormat.Rgba32));
            canvas.Clear(ImageColor.Black);
            canvas.FillRectangle(2, 2, 12, 8, ImageColor.Red);
            canvas.DrawLine(0, 0, 31, 23, ImageColor.Green);
            canvas.DrawText("A1", 2, 14, ImageColor.White, 1);
            if (canvas.GetPixel(4, 4).R < 200) throw new InvalidOperationException("fill");
            if (canvas.GetPixel(0, 0).G < 200) throw new InvalidOperationException("line");
        }, ref failures);

        Console.WriteLine("net45 smoke failures=" + failures);
        return failures == 0 ? 0 : 1;
    }

    private static void Check(String name, Action action, ref Int32 failures)
    {
        try
        {
            action();
            Console.WriteLine("[通过] " + name);
        }
        catch (Exception ex)
        {
            failures++;
            Console.Error.WriteLine("[失败] " + name + ": " + ex.GetType().Name + ": " + ex.Message);
        }
    }

    private static void RoundTrip(IImageCodecInfo info, ImageFrame source, Boolean lossless)
    {
        var encoder = info as IImageEncoder;
        var decoder = info as IImageDecoder;
        if (encoder == null || decoder == null) throw new InvalidOperationException("codec role missing");

        var data = encoder.Encode(source);
        var decoded = decoder.Decode(data, new ImageDecodeOptions { Format = PixelFormat.Rgba32 });
        if (decoded.Width != source.Width || decoded.Height != source.Height)
            throw new InvalidOperationException("size " + decoded.Width + "x" + decoded.Height);

        if (!lossless) return;

        var expected = source.GetPixelSpan();
        var actual = decoded.GetPixelSpan();
        if (expected.Length != actual.Length) throw new InvalidOperationException("buffer length mismatch");
        for (var i = 0; i < expected.Length; i++)
        {
            if (expected[i] != actual[i]) throw new InvalidOperationException("pixel mismatch at " + i);
        }
    }
}
