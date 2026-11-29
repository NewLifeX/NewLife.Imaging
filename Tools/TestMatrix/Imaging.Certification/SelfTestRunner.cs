using System.Buffers;

using NewLife.Imaging;
using NewLife.Imaging.Codecs;
using NewLife.Imaging.Drawing;
using NewLife.Imaging.Processing;

namespace Imaging.Certification;

internal static class SelfTestRunner
{
    public static Int32 Run(String[] args)
    {
        var assets = CommandArgs.Get(args, "--assets", Path.Combine(AppContext.BaseDirectory, "Assets"));
        var checks = 0;
        var failures = 0;

        void Check(String name, Action action)
        {
            checks++;
            try
            {
                action();
                Console.WriteLine($"[通过] {name}");
            }
            catch (Exception ex)
            {
                failures++;
                Console.WriteLine($"[失败] {name}: {ex.GetType().Name}: {ex.Message}");
            }
        }

        Check("编解码往返（全部格式）", () =>
        {
            var manifest = ManifestRunner.Build(assets);
            if (manifest.Failures > 0) throw new InvalidOperationException($"manifest failures={manifest.Failures}");
        });

        Check("格式识别", () =>
        {
            var frame = CertificationCorpus.Get("odd").Frame;
            foreach (var format in new[] { "png", "jpeg", "gif", "bmp", "tiff", "webp", "qoi", "pnm" })
            {
                var encoder = ImageCodecs.FindEncoderByFormat(format) ?? throw new InvalidOperationException($"no encoder: {format}");
                var data = encoder.Encode(frame, new ImageEncodeOptions { Quality = 90 });
                var decoder = ImageCodecs.FindByData(data) ?? throw new InvalidOperationException($"not detected: {format}");
                if (decoder.Name.Length == 0) throw new InvalidOperationException($"empty decoder name: {format}");
            }
        });

        Check("异步解码与编码", () =>
        {
            var frame = CertificationCorpus.Get("photo").Frame;
            var data = new PngCodec().Encode(frame);
            using var input = new MemoryStream(data);
            var decoded = new PngCodec().DecodeAsync(input).GetAwaiter().GetResult();
            if (decoded.Width != frame.Width || decoded.Height != frame.Height) throw new InvalidOperationException("decode size mismatch");

            using var output = new MemoryStream();
            new PngCodec().EncodeAsync(frame, output).GetAwaiter().GetResult();
            if (output.Length == 0) throw new InvalidOperationException("encode produced no data");
        });

        Check("流式编码与解码", () =>
        {
            var frame = CertificationCorpus.Get("screenshot").Frame;
            using var stream = new MemoryStream();
            new JpegCodec().Encode(frame, stream, 90);
            if (stream.Length == 0) throw new InvalidOperationException("stream encode produced no data");

            var decoded = ImageCodecs.Decode(stream.ToArray(), PixelFormat.Rgba32);
            if (decoded.Width != frame.Width || decoded.Height != frame.Height) throw new InvalidOperationException("stream decode size mismatch");
        });

        Check("TryEncode 与 DecodeOwned", () =>
        {
            var frame = CertificationCorpus.Get("odd").Frame;
            var data = new PngCodec().Encode(frame);
            var buffer = new Byte[data.Length + 1024];
            if (!new PngCodec().TryEncode(frame, buffer, out var written) || written != data.Length) throw new InvalidOperationException("TryEncode failed");

            using var lease = ImageCodecs.DecodeOwned(data, new ImageDecodeOptions { Format = PixelFormat.Rgba32 });
            if (lease.Frame.Width != frame.Width || lease.IsDisposed) throw new InvalidOperationException("DecodeOwned failed");
        });

        Check("池化帧租约", () =>
        {
            using var lease = ImageMemory.RentFrame(16, 8, PixelFormat.Rgba32);
            if (lease.Frame.Stride < 64) throw new InvalidOperationException("unexpected stride");
            lease.Frame.GetRowSpan(0)[0] = 1;
            lease.Frame.GetRowSpan(7)[63] = 2;
        });

        Check("像素处理", () =>
        {
            var source = CertificationCorpus.Get("photo").Frame;

            var resized = ImageProcessor.Resize(source, 64, 48);
            if (resized.Width != 64 || resized.Height != 48) throw new InvalidOperationException("resize");

            var cropped = ImageProcessor.Crop(source, 8, 6, 32, 24);
            if (cropped.Width != 32 || cropped.Height != 24) throw new InvalidOperationException("crop");

            var rotated = ImageProcessor.Rotate(source, 90);
            if (rotated.Width != source.Height || rotated.Height != source.Width) throw new InvalidOperationException("rotate");

            var flipped = ImageProcessor.Flip(source, true, false);
            var x0 = flipped.GetPixelSpan()[0];
            var x1 = source.GetRowSpan(0)[(source.Width - 1) * 4];
            if (x0 != x1) throw new InvalidOperationException("flip");

            var gray = ImageProcessor.ToGrayscale(source);
            if (gray.Format != PixelFormat.Gray8) throw new InvalidOperationException("grayscale");

            var blurred = ImageProcessor.Blur(source, 2);
            if (blurred.Width != source.Width) throw new InvalidOperationException("blur");

            var histogram = ImageProcessor.Histogram(source);
            if (histogram.Total != source.Width * source.Height) throw new InvalidOperationException("histogram");

            var quantized = ImageProcessor.Quantize(source, 32, false);
            if (quantized.Width != source.Width) throw new InvalidOperationException("quantize");

            var adjusted = ImageProcessor.AdjustGamma(source, 2.2);
            if (adjusted.Width != source.Width) throw new InvalidOperationException("gamma");
        });

        Check("Alpha 合成", () =>
        {
            var destination = ImageFrame.Create(8, 8, PixelFormat.Rgba32);
            var source = ImageFrame.Create(4, 4, PixelFormat.Rgba32);
            for (var y = 0; y < 4; y++)
            {
                var row = source.GetRowSpan(y);
                for (var x = 0; x < 4; x++)
                {
                    row[x * 4] = 255;
                    row[x * 4 + 1] = 0;
                    row[x * 4 + 2] = 0;
                    row[x * 4 + 3] = 128;
                }
            }

            var result = ImageProcessor.Composite(destination, source, 2, 2);
            var span = result.GetPixelSpan();
            if (span[(2 * 8 + 2) * 4] == 0) throw new InvalidOperationException("composite did not change destination");
        });

        Check("画布绘制", () =>
        {
            var frame = ImageFrame.Create(64, 48, PixelFormat.Rgba32);
            var canvas = new ImageCanvas(frame);
            canvas.Clear(ImageColor.Black);
            canvas.FillRectangle(4, 4, 20, 10, ImageColor.Red);
            canvas.DrawLine(0, 0, 63, 47, ImageColor.Green);
            canvas.FillCircle(40, 30, 6, ImageColor.Blue);
            canvas.FillLinearGradient(0, 20, 64, 8, ImageColor.White, ImageColor.Black);
            canvas.DrawText("A0", 2, 2, ImageColor.White, 1);

            if (canvas.GetPixel(6, 6).R < 200) throw new InvalidOperationException("fill rectangle");
            if (canvas.GetPixel(40, 30).B < 200) throw new InvalidOperationException("fill circle");
            if (canvas.GetPixel(0, 0).G < 200) throw new InvalidOperationException("line");
        });

        Check("GIF 动画多帧", () =>
        {
            var first = ImageFrame.Create(8, 8, PixelFormat.Rgba32);
            var second = ImageFrame.Create(8, 8, PixelFormat.Rgba32);
            first.GetPixelSpan().Fill(255);
            second.GetPixelSpan().Fill(0);

            var data = new GifCodec().EncodeAnimation([first, second], 100, 0);
            using var reader = new GifCodec().OpenFrames(data);
            if (reader.FrameCount != 2) throw new InvalidOperationException($"frame count={reader.FrameCount}");
            var frame = reader.DecodeFrame(0);
            if (frame.Width != 8 || frame.Height != 8) throw new InvalidOperationException("frame size");
        });

        Check("APNG 动画多帧", () =>
        {
            var codec = new PngCodec();
            var buffer = new ArrayBufferWriter<Byte>();
            using (var writer = codec.CreateWriter(buffer, new PngEncodeOptions { LoopCount = 2 }))
            {
                writer.WriteFrame(CertificationCorpus.Get("odd").Frame);
                writer.WriteFrame(CertificationCorpus.Get("solid1x1").Frame);
                writer.Commit();
            }

            using var reader = codec.OpenFrames(buffer.WrittenSpan.ToArray());
            if (reader.FrameCount != 2) throw new InvalidOperationException($"frame count={reader.FrameCount}");
        });

        Console.WriteLine();
        Console.WriteLine($"checks: {checks}  failures: {failures}");

        return failures == 0 ? 0 : 1;
    }
}
