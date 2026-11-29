using System.Runtime.InteropServices;
using System.Runtime.Intrinsics.Arm;
using System.Runtime.Intrinsics.X86;
using System.Text.Json;
using System.Text.Json.Serialization;

using NewLife.Imaging;
using NewLife.Imaging.Codecs;
using NewLife.Imaging.Processing;

namespace Imaging.Certification;

internal sealed class Manifest
{
    public String Tool { get; set; } = "Imaging.Certification";
    public String Version { get; set; } = "1.0";
    public String Machine { get; set; }
    public String OS { get; set; }
    public String OSArchitecture { get; set; }
    public String ProcessArchitecture { get; set; }
    public String Framework { get; set; }
    public String GitCommit { get; set; }
    public String Timestamp { get; set; }
    public Boolean LittleEndian { get; set; }
    public Boolean VectorAccelerated { get; set; }
    public Boolean Avx2 { get; set; }
    public Boolean Avx512F { get; set; }
    public Boolean AdvSimd { get; set; }
    public Int32 ProcessorCount { get; set; }
    public List<ManifestEntry> Entries { get; set; } = [];
    [JsonIgnore]
    public Int32 Failures { get; set; }
}

internal sealed class ManifestEntry
{
    public String Kind { get; set; }
    public String Format { get; set; }
    public String Corpus { get; set; }
    public String Variant { get; set; }
    public String Source { get; set; }
    public Int32 Width { get; set; }
    public Int32 Height { get; set; }
    public Int32 EncodedBytes { get; set; }
    public Int32 DecodedBytes { get; set; }
    public String DataSha256 { get; set; }
    public String PixelSha256 { get; set; }
    public Boolean Exact { get; set; }
    public Double MeanDiff { get; set; }
    public Int32 MaxDiff { get; set; }
    public String Note { get; set; }

    [JsonIgnore]
    public String Key => Kind == "fixture" ? $"fixture|{Source}" : $"{Kind}|{Format}|{Corpus}|{Variant}";
}

internal sealed record ManifestCase(
    String Format,
    String Corpus,
    String Variant,
    Func<ImageEncodeOptions> Options,
    PixelFormat CanonicalFormat,
    Boolean Lossy,
    Double MeanTolerance);

internal static class ManifestRunner
{
    private static readonly JsonSerializerOptions _json = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public static Int32 Run(String[] args)
    {
        var outPath = CommandArgs.Get(args, "--out", "manifest.json");
        var assets = CommandArgs.Get(args, "--assets", Path.Combine(AppContext.BaseDirectory, "Assets"));
        var manifest = Build(assets);
        var fullPath = Path.GetFullPath(outPath);
        Directory.CreateDirectory(Path.GetDirectoryName(fullPath));
        File.WriteAllText(fullPath, JsonSerializer.Serialize(manifest, _json));

        Console.WriteLine($"manifest: {outPath}");
        Console.WriteLine($"entries : {manifest.Entries.Count}");
        Console.WriteLine($"failures: {manifest.Failures}");

        return manifest.Failures == 0 ? 0 : 1;
    }

    public static Int32 Verify(String[] args)
    {
        var baselinePath = CommandArgs.Get(args, "--baseline");
        if (baselinePath == null || !File.Exists(baselinePath))
        {
            Console.Error.WriteLine("verify 需要 --baseline <manifest.json>");
            return 2;
        }

        var currentPath = CommandArgs.Get(args, "--current");
        var strictData = CommandArgs.Has(args, "--strict-data");
        var assets = CommandArgs.Get(args, "--assets", Path.Combine(AppContext.BaseDirectory, "Assets"));
        var baseline = JsonSerializer.Deserialize<Manifest>(File.ReadAllText(baselinePath), _json);
        var current = currentPath != null
            ? JsonSerializer.Deserialize<Manifest>(File.ReadAllText(currentPath), _json)
            : Build(assets);

        if (baseline == null || current == null)
        {
            Console.Error.WriteLine("manifest 解析失败");
            return 2;
        }

        var baselineMap = baseline.Entries.ToDictionary(e => e.Key, StringComparer.Ordinal);
        var currentMap = current.Entries.ToDictionary(e => e.Key, StringComparer.Ordinal);
        var errors = 0;
        var dataDiffs = 0;

        foreach (var expected in baseline.Entries)
        {
            if (!currentMap.TryGetValue(expected.Key, out var actual))
            {
                Console.WriteLine($"[缺失] {expected.Key}");
                errors++;
                continue;
            }

            var prefix = $"{expected.Key}";
            if (expected.Width != actual.Width || expected.Height != actual.Height)
            {
                Console.WriteLine($"[尺寸] {prefix}: {expected.Width}x{expected.Height} -> {actual.Width}x{actual.Height}");
                errors++;
            }

            if (!String.Equals(expected.PixelSha256, actual.PixelSha256, StringComparison.Ordinal))
            {
                Console.WriteLine($"[像素] {prefix}: {Short(expected.PixelSha256)} -> {Short(actual.PixelSha256)}");
                errors++;
            }

            if (!String.Equals(expected.DataSha256, actual.DataSha256, StringComparison.Ordinal))
            {
                // 压缩容器（PNG/TIFF Deflate/ICO）依赖 BCL 的 zlib 实现，不同 OS 可能产生不同字节；
                // 只要解码像素一致，就不判失败，默认只作提示。
                Console.WriteLine($"[编码差异] {prefix}: {Short(expected.DataSha256)} -> {Short(actual.DataSha256)}");
                dataDiffs++;
                if (strictData) errors++;
            }
        }

        foreach (var actual in current.Entries)
        {
            if (!baselineMap.ContainsKey(actual.Key))
                Console.WriteLine($"[新增] {actual.Key}");
        }

        Console.WriteLine($"baseline: {baseline.Entries.Count} 项，current: {current.Entries.Count} 项，差异: {errors}，编码字节差异: {dataDiffs}");
        if (dataDiffs > 0 && !strictData)
            Console.WriteLine("编码字节差异默认只作提示；解码像素必须一致。需要字节级门禁时加 --strict-data。");
        Console.WriteLine($"环境: {current.ProcessArchitecture} / {current.Framework} / AVX2={current.Avx2} / AdvSimd={current.AdvSimd}");

        return errors == 0 ? 0 : 1;
    }

    public static Manifest Build(String assets)
    {
        var manifest = new Manifest
        {
            Machine = Environment.MachineName,
            OS = RuntimeInformation.OSDescription,
            OSArchitecture = RuntimeInformation.OSArchitecture.ToString(),
            ProcessArchitecture = RuntimeInformation.ProcessArchitecture.ToString(),
            Framework = RuntimeInformation.FrameworkDescription,
            GitCommit = Environment.GetEnvironmentVariable("GIT_COMMIT") ?? "unknown",
            Timestamp = DateTime.UtcNow.ToString("O"),
            LittleEndian = BitConverter.IsLittleEndian,
            VectorAccelerated = System.Numerics.Vector.IsHardwareAccelerated,
            Avx2 = Avx2.IsSupported,
            Avx512F = Avx512F.IsSupported,
            AdvSimd = AdvSimd.IsSupported,
            ProcessorCount = Environment.ProcessorCount,
        };

        foreach (var item in Cases())
        {
            var corpus = CertificationCorpus.Get(item.Corpus);
            var encoder = ImageCodecs.FindEncoderByFormat(item.Format);
            if (encoder == null)
            {
                manifest.Failures++;
                manifest.Entries.Add(new ManifestEntry
                {
                    Kind = "encode",
                    Format = item.Format,
                    Corpus = item.Corpus,
                    Variant = item.Variant,
                    Note = "encoder not found",
                });
                continue;
            }

            try
            {
                var data = encoder.Encode(corpus.Frame, item.Options?.Invoke());
                var decoded = ImageCodecs.Decode(data, new ImageDecodeOptions { Format = item.CanonicalFormat });
                var expected = corpus.Frame.Format == item.CanonicalFormat
                    ? corpus.Frame
                    : ImageProcessor.Convert(corpus.Frame, item.CanonicalFormat);
                var (mean, max) = Diff(expected.Data.Span, decoded.Data.Span);
                var exact = expected.Data.Span.SequenceEqual(decoded.Data.Span);
                var note = (String)null;

                if (!item.Lossy && !exact)
                {
                    manifest.Failures++;
                    note = "lossless mismatch";
                    Console.WriteLine($"[失败] {item.Format}/{item.Corpus}/{item.Variant}: 无损往返不一致 均值 {mean:F2} 最大 {max}");
                }
                else if (item.Lossy && mean > item.MeanTolerance)
                {
                    manifest.Failures++;
                    note = $"lossy tolerance exceeded: {mean:F2} > {item.MeanTolerance:F2}";
                    Console.WriteLine($"[失败] {item.Format}/{item.Corpus}/{item.Variant}: 有损误差 {mean:F2} 超过阈值 {item.MeanTolerance:F2}");
                }

                manifest.Entries.Add(new ManifestEntry
                {
                    Kind = "codec",
                    Format = item.Format,
                    Corpus = item.Corpus,
                    Variant = item.Variant,
                    Width = decoded.Width,
                    Height = decoded.Height,
                    EncodedBytes = data.Length,
                    DecodedBytes = decoded.Data.Length,
                    DataSha256 = Hashing.Sha256(data),
                    PixelSha256 = Hashing.Sha256(decoded.Data.Span),
                    Exact = exact,
                    MeanDiff = Math.Round(mean, 6),
                    MaxDiff = max,
                    Note = note,
                });
            }
            catch (Exception ex)
            {
                manifest.Failures++;
                manifest.Entries.Add(new ManifestEntry
                {
                    Kind = "codec",
                    Format = item.Format,
                    Corpus = item.Corpus,
                    Variant = item.Variant,
                    Note = ex.GetType().Name + ": " + ex.Message,
                });
                Console.WriteLine($"[异常] {item.Format}/{item.Corpus}/{item.Variant}: {ex.GetType().Name}: {ex.Message}");
            }
        }

        AddFixtures(manifest, assets);

        return manifest;
    }

    private static void AddFixtures(Manifest manifest, String assets)
    {
        if (String.IsNullOrEmpty(assets) || !Directory.Exists(assets)) return;

        var extensions = new HashSet<String>(StringComparer.OrdinalIgnoreCase)
        {
            ".png", ".jpg", ".jpeg", ".gif", ".bmp", ".tif", ".tiff", ".webp", ".qoi", ".pnm", ".ppm", ".pgm", ".pbm", ".ico",
        };

        foreach (var file in Directory.EnumerateFiles(assets).OrderBy(e => e, StringComparer.OrdinalIgnoreCase))
        {
            var extension = Path.GetExtension(file);
            if (!extensions.Contains(extension)) continue;

            try
            {
                var data = File.ReadAllBytes(file);
                var decoded = ImageCodecs.Decode(data, new ImageDecodeOptions { Format = PixelFormat.Rgba32 });
                manifest.Entries.Add(new ManifestEntry
                {
                    Kind = "fixture",
                    Format = extension.TrimStart('.').ToLowerInvariant(),
                    Source = Path.GetFileName(file),
                    Width = decoded.Width,
                    Height = decoded.Height,
                    EncodedBytes = data.Length,
                    DecodedBytes = decoded.Data.Length,
                    DataSha256 = Hashing.Sha256(data),
                    PixelSha256 = Hashing.Sha256(decoded.Data.Span),
                    Exact = true,
                });
            }
            catch (Exception ex)
            {
                manifest.Failures++;
                manifest.Entries.Add(new ManifestEntry
                {
                    Kind = "fixture",
                    Format = extension.TrimStart('.').ToLowerInvariant(),
                    Source = Path.GetFileName(file),
                    Note = ex.GetType().Name + ": " + ex.Message,
                });
                Console.WriteLine($"[异常] fixture {Path.GetFileName(file)}: {ex.GetType().Name}: {ex.Message}");
            }
        }
    }

    private static IEnumerable<ManifestCase> Cases()
    {
        yield return new("png", "photo", "default", () => new PngEncodeOptions(), PixelFormat.Rgba32, false, 0);
        yield return new("png", "screenshot", "default", () => new PngEncodeOptions(), PixelFormat.Rgba32, false, 0);
        yield return new("png", "alpha", "default", () => new PngEncodeOptions(), PixelFormat.Rgba32, false, 0);
        yield return new("png", "noise", "default", () => new PngEncodeOptions(), PixelFormat.Rgba32, false, 0);
        yield return new("png", "odd", "default", () => new PngEncodeOptions(), PixelFormat.Rgba32, false, 0);
        yield return new("png", "edge1x1", "default", () => new PngEncodeOptions(), PixelFormat.Rgba32, false, 0);
        yield return new("png", "gray16", "default", () => new PngEncodeOptions(), PixelFormat.Gray16, false, 0);
        yield return new("png", "rgb48", "default", () => new PngEncodeOptions(), PixelFormat.Rgb48, false, 0);
        yield return new("png", "photo", "interlaced", () => new PngEncodeOptions { Interlaced = true }, PixelFormat.Rgba32, false, 0);
        yield return new("png", "alpha", "level0", () => new PngEncodeOptions { CompressionLevel = 0 }, PixelFormat.Rgba32, false, 0);

        yield return new("jpeg", "photo", "q90-420", () => new JpegEncodeOptions { Quality = 90, Subsampling = JpegSubsampling.Yuv420 }, PixelFormat.Rgba32, true, 20);
        yield return new("jpeg", "screenshot", "q90-420", () => new JpegEncodeOptions { Quality = 90, Subsampling = JpegSubsampling.Yuv420 }, PixelFormat.Rgba32, true, 20);
        yield return new("jpeg", "odd", "q90-420", () => new JpegEncodeOptions { Quality = 90, Subsampling = JpegSubsampling.Yuv420 }, PixelFormat.Rgba32, true, 20);
        yield return new("jpeg", "solid1x1", "q90-420", () => new JpegEncodeOptions { Quality = 90, Subsampling = JpegSubsampling.Yuv420 }, PixelFormat.Rgba32, true, 20);
        yield return new("jpeg", "photo", "q95-444", () => new JpegEncodeOptions { Quality = 95, Subsampling = JpegSubsampling.Yuv444 }, PixelFormat.Rgba32, true, 12);
        yield return new("jpeg", "cmyk", "q90", () => new JpegEncodeOptions { Quality = 90 }, PixelFormat.Rgb24, true, 40);

        yield return new("gif", "screenshot", "256", () => new GifEncodeOptions { Colors = 256 }, PixelFormat.Rgba32, true, 80);
        yield return new("gif", "photo", "256", () => new GifEncodeOptions { Colors = 256 }, PixelFormat.Rgba32, true, 80);
        yield return new("gif", "alpha", "256", () => new GifEncodeOptions { Colors = 256 }, PixelFormat.Rgba32, true, 80);
        yield return new("gif", "odd", "256", () => new GifEncodeOptions { Colors = 256 }, PixelFormat.Rgba32, true, 80);
        yield return new("gif", "edge1x1", "256", () => new GifEncodeOptions { Colors = 256 }, PixelFormat.Rgba32, true, 80);

        yield return new("bmp", "screenshot", "24", null, PixelFormat.Rgba32, false, 0);
        yield return new("bmp", "odd", "24", null, PixelFormat.Rgba32, false, 0);
        yield return new("bmp", "solid1x1", "24", null, PixelFormat.Rgba32, false, 0);

        yield return new("tiff", "photo", "none", () => new TiffEncodeOptions { Compression = TiffCompression.None }, PixelFormat.Rgba32, false, 0);
        yield return new("tiff", "screenshot", "deflate", () => new TiffEncodeOptions { Compression = TiffCompression.Deflate }, PixelFormat.Rgba32, false, 0);
        yield return new("tiff", "odd", "lzw", () => new TiffEncodeOptions { Compression = TiffCompression.Lzw }, PixelFormat.Rgba32, false, 0);
        yield return new("tiff", "odd", "packbits", () => new TiffEncodeOptions { Compression = TiffCompression.PackBits }, PixelFormat.Rgba32, false, 0);
        yield return new("tiff", "gray16", "deflate", () => new TiffEncodeOptions { Compression = TiffCompression.Deflate }, PixelFormat.Gray16, false, 0);
        yield return new("tiff", "rgb48", "lzw", () => new TiffEncodeOptions { Compression = TiffCompression.Lzw }, PixelFormat.Rgb48, false, 0);
        yield return new("tiff", "float", "none", () => new TiffEncodeOptions { Compression = TiffCompression.None }, PixelFormat.RgbFloat32, false, 0);
        yield return new("tiff", "cmyk", "none", () => new TiffEncodeOptions { Compression = TiffCompression.None }, PixelFormat.Cmyk32, false, 0);

        yield return new("webp", "photo", "lossless", () => new WebpEncodeOptions { Lossless = true }, PixelFormat.Rgba32, false, 0);
        yield return new("webp", "screenshot", "lossless", () => new WebpEncodeOptions { Lossless = true }, PixelFormat.Rgba32, false, 0);
        yield return new("webp", "alpha", "lossless", () => new WebpEncodeOptions { Lossless = true }, PixelFormat.Rgba32, false, 0);
        yield return new("webp", "odd", "lossless", () => new WebpEncodeOptions { Lossless = true }, PixelFormat.Rgba32, false, 0);
        yield return new("webp", "edge1x1", "lossless", () => new WebpEncodeOptions { Lossless = true }, PixelFormat.Rgba32, false, 0);

        yield return new("qoi", "photo", "default", null, PixelFormat.Rgba32, false, 0);
        yield return new("qoi", "screenshot", "default", null, PixelFormat.Rgba32, false, 0);
        yield return new("qoi", "alpha", "default", null, PixelFormat.Rgba32, false, 0);
        yield return new("qoi", "odd", "default", null, PixelFormat.Rgba32, false, 0);
        yield return new("qoi", "edge1x1", "default", null, PixelFormat.Rgba32, false, 0);

        yield return new("pnm", "screenshot", "default", null, PixelFormat.Rgba32, false, 0);
        yield return new("pnm", "odd", "default", null, PixelFormat.Rgba32, false, 0);
        yield return new("pnm", "solid1x1", "default", null, PixelFormat.Rgba32, false, 0);

        yield return new("ico", "icon", "default", null, PixelFormat.Rgba32, false, 0);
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

    private static String Short(String hash) => hash == null ? "null" : hash[..Math.Min(12, hash.Length)];
}
