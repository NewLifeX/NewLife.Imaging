using System.Text;

using NewLife.Imaging;
using NewLife.Imaging.Codecs;
using NewLife.Imaging.Processing;

using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats.Bmp;
using SixLabors.ImageSharp.Formats.Gif;
using SixLabors.ImageSharp.Formats.Jpeg;
using SixLabors.ImageSharp.Formats.Png;
using SixLabors.ImageSharp.Formats.Tiff;
using SixLabors.ImageSharp.Formats.Webp;
using SixLabors.ImageSharp.PixelFormats;

using ImageFrame = NewLife.Imaging.ImageFrame;

namespace Imaging.Certification;

internal static class CompatRunner
{
    private sealed record CompatCase(String Format, String Corpus, Boolean Lossy, Double MeanTolerance, Int32 MaxTolerance);

    public static Int32 Run(String[] args)
    {
        var rows = new List<String> { "format,corpus,mode,mean_diff,max_diff,result,note" };
        var failures = 0;
        var checks = 0;

        foreach (var item in Cases())
        {
            var corpus = CertificationCorpus.Get(item.Corpus);
            var source = ToRgba32(corpus.Frame);
            var width = corpus.Frame.Width;
            var height = corpus.Frame.Height;

            checks++;
            try
            {
                var ourData = EncodeNewLife(item.Format, corpus.Frame);
                var external = DecodeImageSharp(ourData);
                var (mean, max) = Diff(source, external);
                var ok = mean <= item.MeanTolerance && max <= item.MaxTolerance;
                if (!ok) failures++;
                rows.Add(Row(item, "C1-我编你解", mean, max, ok, null));
                Console.WriteLine($"{item.Format,-5} {item.Corpus,-10} C1 均值 {mean,7:F2} 最大 {max,3} {(ok ? "通过" : "失败")}");
            }
            catch (Exception ex)
            {
                failures++;
                rows.Add(Row(item, "C1-我编你解", 0, 0, false, ex.GetType().Name + ": " + ex.Message));
                Console.WriteLine($"{item.Format,-5} {item.Corpus,-10} C1 异常 {ex.GetType().Name}: {ex.Message}");
            }

            checks++;
            try
            {
                var externalData = EncodeImageSharp(item.Format, source, width, height);
                var ourFrame = ImageCodecs.Decode(externalData, new ImageDecodeOptions { Format = PixelFormat.Rgba32 });
                var (mean, max) = Diff(source, ourFrame.GetPixelSpan());
                var ok = mean <= item.MeanTolerance && max <= item.MaxTolerance;
                if (!ok) failures++;
                rows.Add(Row(item, "C2-你编我解", mean, max, ok, null));
                Console.WriteLine($"{item.Format,-5} {item.Corpus,-10} C2 均值 {mean,7:F2} 最大 {max,3} {(ok ? "通过" : "失败")}");
            }
            catch (Exception ex)
            {
                failures++;
                rows.Add(Row(item, "C2-你编我解", 0, 0, false, ex.GetType().Name + ": " + ex.Message));
                Console.WriteLine($"{item.Format,-5} {item.Corpus,-10} C2 异常 {ex.GetType().Name}: {ex.Message}");
            }

            checks++;
            try
            {
                var externalData = EncodeImageSharp(item.Format, source, width, height);
                var external = DecodeImageSharp(externalData);
                var (mean, max) = Diff(source, external);
                var ok = mean <= item.MeanTolerance && max <= item.MaxTolerance;
                if (!ok) failures++;
                rows.Add(Row(item, "C4-竞品基线", mean, max, ok, null));
                Console.WriteLine($"{item.Format,-5} {item.Corpus,-10} C4 均值 {mean,7:F2} 最大 {max,3} {(ok ? "通过" : "失败")}");
            }
            catch (Exception ex)
            {
                failures++;
                rows.Add(Row(item, "C4-竞品基线", 0, 0, false, ex.GetType().Name + ": " + ex.Message));
                Console.WriteLine($"{item.Format,-5} {item.Corpus,-10} C4 异常 {ex.GetType().Name}: {ex.Message}");
            }
        }

        var outPath = CommandArgs.Get(args, "--out");
        if (!String.IsNullOrEmpty(outPath))
        {
            var fullPath = Path.GetFullPath(outPath);
            Directory.CreateDirectory(Path.GetDirectoryName(fullPath));
            File.WriteAllText(fullPath, String.Join(Environment.NewLine, rows), new UTF8Encoding(false));
        }

        Console.WriteLine();
        Console.WriteLine($"checks: {checks}  failures: {failures}");
        if (!String.IsNullOrEmpty(outPath)) Console.WriteLine($"csv: {outPath}");

        return failures == 0 ? 0 : 1;
    }

    private static IEnumerable<CompatCase> Cases()
    {
        foreach (var corpus in new[] { "photo", "screenshot", "alpha", "odd", "solid1x1" })
            yield return new("png", corpus, false, 0, 0);

        foreach (var corpus in new[] { "photo", "screenshot", "odd", "solid1x1" })
            yield return new("jpeg", corpus, true, 20, 100);

        foreach (var corpus in new[] { "photo", "screenshot", "odd", "solid1x1" })
            yield return new("gif", corpus, true, 80, 255);

        foreach (var corpus in new[] { "screenshot", "odd", "solid1x1" })
            yield return new("bmp", corpus, false, 0, 0);

        // ImageSharp 的 TIFF/WebP 编码器对 Alpha 的自往返基线不一致（C4 失败），
        // 这两个格式的 Alpha 互操作不纳入 ImageSharp 交叉测试；由本方往返与 xUnit 覆盖。
        foreach (var corpus in new[] { "photo", "screenshot", "odd", "solid1x1" })
            yield return new("tiff", corpus, false, 0, 0);

        foreach (var corpus in new[] { "photo", "screenshot", "odd", "solid1x1" })
            yield return new("webp", corpus, false, 0, 0);
    }

    private static Byte[] EncodeNewLife(String format, ImageFrame frame)
    {
        var encoder = ImageCodecs.FindEncoderByFormat(format) ?? throw new NotSupportedException($"no NewLife encoder: {format}");
        ImageEncodeOptions options = format switch
        {
            "jpeg" => new JpegEncodeOptions { Quality = 90, Subsampling = JpegSubsampling.Yuv420 },
            "gif" => new GifEncodeOptions { Colors = 256 },
            "webp" => new WebpEncodeOptions { Lossless = true },
            _ => null,
        };

        return encoder.Encode(frame, options);
    }

    private static Byte[] EncodeImageSharp(String format, Byte[] rgba, Int32 width, Int32 height)
    {
        using var image = Image.LoadPixelData<Rgba32>(rgba, width, height);
        using var stream = new MemoryStream();
        switch (format)
        {
            case "png":
                image.SaveAsPng(stream, new PngEncoder());
                break;
            case "jpeg":
                image.SaveAsJpeg(stream, new JpegEncoder { Quality = 90 });
                break;
            case "gif":
                image.SaveAsGif(stream, new GifEncoder());
                break;
            case "bmp":
                image.SaveAsBmp(stream, new BmpEncoder());
                break;
            case "tiff":
                image.SaveAsTiff(stream, new TiffEncoder());
                break;
            case "webp":
                image.SaveAsWebp(stream, new WebpEncoder { FileFormat = WebpFileFormatType.Lossless });
                break;
            default:
                throw new NotSupportedException($"no ImageSharp encoder: {format}");
        }

        return stream.ToArray();
    }

    private static Byte[] DecodeImageSharp(Byte[] data)
    {
        using var image = Image.Load<Rgba32>(data);
        var pixels = new Byte[image.Width * image.Height * 4];
        image.CopyPixelDataTo(pixels);

        return pixels;
    }

    private static Byte[] ToRgba32(ImageFrame frame)
    {
        var converted = frame.Format == PixelFormat.Rgba32 ? frame : ImageProcessor.Convert(frame, PixelFormat.Rgba32);

        return converted.GetPixelSpan().ToArray();
    }

    private static (Double Mean, Int32 Max) Diff(ReadOnlySpan<Byte> expected, ReadOnlySpan<Byte> actual)
    {
        var length = Math.Min(expected.Length, actual.Length);
        if (length == 0) return (0, 0);

        var sum = 0L;
        var max = 0;
        for (var i = 0; i < length; i++)
        {
            var diff = Math.Abs(expected[i] - actual[i]);
            sum += diff;
            if (diff > max) max = diff;
        }

        if (expected.Length != actual.Length) max = Math.Max(max, 255);

        return ((Double)sum / length, max);
    }

    private static String Row(CompatCase item, String mode, Double mean, Int32 max, Boolean ok, String note)
    {
        var escaped = note?.Replace(",", ";") ?? "";

        return $"{item.Format},{item.Corpus},{mode},{mean:F2},{max},{(ok ? "pass" : "fail")},{escaped}";
    }
}
