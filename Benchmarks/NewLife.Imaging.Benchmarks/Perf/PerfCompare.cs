using System.Diagnostics;
using System.Globalization;
using System.Text;

using SixLabors.ImageSharp.Formats.Png;

namespace NewLife.Imaging.Benchmarks;

/// <summary>单次测量结果</summary>
public readonly struct PerfSample
{
    /// <summary>耗时中位数（毫秒）</summary>
    public Double Ms { get; }

    /// <summary>分配字节中位数</summary>
    public Double AllocBytes { get; }

    /// <summary>实例化</summary>
    public PerfSample(Double ms, Double allocBytes)
    {
        Ms = ms;
        AllocBytes = allocBytes;
    }
}

/// <summary>编解码性能对比测试台</summary>
/// <remarks>
/// 用法：dotnet run -c Release --project Benchmarks/NewLife.Imaging.Benchmarks -- compare [--corpus photo] [--formats png,jpeg] [--libs NewLife,ImageSharp]
/// 与 BenchmarkDotNet 的区别：固定语料、统一输入、逐格式输出对比表，结果落盘 CSV 便于报告引用。
/// </remarks>
public static class PerfCompare
{
    private static Object _holdDisposable;
    private static Byte[] _holdBytes;

    /// <summary>运行对比测试</summary>
    public static Int32 Run(String[] args)
    {
        if (args.Length > 0 && args[0].Equals("profile", StringComparison.OrdinalIgnoreCase)) return Profile(args[1..]);
        if (args.Length > 0 && args[0].Equals("verify", StringComparison.OrdinalIgnoreCase)) return Verify(args[1..]);

        var corpora = GetArg(args, "--corpus")?.Split(',', StringSplitOptions.RemoveEmptyEntries) ?? ["photo"];
        var formats = ParseFormats(GetArg(args, "--formats"));
        var libs = ParseLibs(GetArg(args, "--libs"));
        var outDir = GetArg(args, "--out") ?? "BenchmarkDotNet.Artifacts";

        if (GetArg(args, "--png-filter") is String filter)
            PerfInputs.PngFilter = Enum.Parse<PngFilterMethod>(filter, true);
        if (GetArg(args, "--png-compression") is String compression)
            PerfInputs.PngCompression = Enum.Parse<PngCompressionLevel>(compression, true);
        var dumpInput = GetArg(args, "--dump-input");

        Console.WriteLine($"# NewLife.Imaging 编解码对比  {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
        Console.WriteLine();
        Console.WriteLine($"运行时：{Environment.Version}，CPU：{Environment.ProcessorCount} 核，GC：{(System.Runtime.GCSettings.IsServerGC ? "Server" : "Workstation")}");
        Console.WriteLine();

        Directory.CreateDirectory(outDir);
        var csv = new StringBuilder();
        csv.AppendLine("corpus,format,library,op,median_ms,alloc_bytes,output_bytes,mean_diff,max_diff,note");

        foreach (var corpusName in corpora)
        {
            var image = BuildCorpus(corpusName);
            if (image == null)
            {
                Console.WriteLine($"[跳过] 未知语料：{corpusName}");
                continue;
            }

            Console.WriteLine($"## 语料 {image.Name} {image.Width}×{image.Height}");
            Console.WriteLine();

            foreach (var format in formats)
            {
                if (!String.IsNullOrEmpty(dumpInput))
                {
                    var bytes = PerfInputs.Encode(image, format);
                    var file = Path.Combine(dumpInput, $"{image.Name}-{format}.bin");
                    Directory.CreateDirectory(dumpInput);
                    File.WriteAllBytes(file, bytes);
                    Console.WriteLine($"落盘 {file}（{bytes.Length:N0} B）");
                    continue;
                }

                RunFormat(image, format, libs, csv);
            }
        }

        var path = Path.Combine(outDir, $"perf-compare-{DateTime.Now:yyyyMMdd-HHmmss}.csv");
        File.WriteAllText(path, csv.ToString(), new UTF8Encoding(false));
        Console.WriteLine();
        Console.WriteLine($"CSV 已写入：{path}");

        return 0;
    }

    /// <summary>采样剖析模式：循环解码指定格式，供 dotnet-trace 采集热点</summary>
    private static Int32 Profile(String[] args)
    {
        var image = BuildCorpus(GetArg(args, "--corpus") ?? "photo");
        var format = ParseFormats(GetArg(args, "--formats"))[0];
        var seconds = Int32.TryParse(GetArg(args, "--seconds"), out var value) ? value : 10;
        var libs = ParseLibs(GetArg(args, "--libs"));
        var lib = libs[0];
        var encode = (GetArg(args, "--op") ?? "decode").Equals("encode", StringComparison.OrdinalIgnoreCase);
        var input = PerfInputs.Encode(image, format);

        Console.WriteLine($"剖析 {lib.Name} {(encode ? "编码" : "解码")} {format}，{image.Name} {image.Width}×{image.Height}，{seconds} 秒");

        var end = DateTime.UtcNow.AddSeconds(seconds);
        var count = 0L;
        if (encode) lib.Prepare(image);
        while (DateTime.UtcNow < end)
        {
            if (encode)
            {
                _holdBytes = lib.Encode(format);
            }
            else
            {
                var result = lib.Decode(input);
                (result as IDisposable)?.Dispose();
            }
            count++;
        }
        if (encode) lib.Release();

        Console.WriteLine($"完成 {count} 次{(encode ? "编码" : "解码")}，平均 {seconds * 1000.0 / count:F2} ms/次");

        return 0;
    }

    /// <summary>校验模式：把各库解码结果与源像素直接比较，定位解码差异来源</summary>
    private static Int32 Verify(String[] args)
    {
        var image = BuildCorpus(GetArg(args, "--corpus") ?? "photo");
        var format = ParseFormats(GetArg(args, "--formats"))[0];
        var libs = ParseLibs(GetArg(args, "--libs"));
        var input = PerfInputs.Encode(image, format);

        Console.WriteLine($"校验 {format} · {image.Name} {image.Width}×{image.Height} · 输入 {input.Length:N0} B");
        foreach (var lib in libs)
        {
            if (!lib.CanDecode(format)) continue;

            var rgba = lib.DecodeToRgba(input);
            var (mean, max) = Diff(image.Rgba, rgba);
            Console.WriteLine($"{lib.Name,-12} 与源图差异 均值 {mean:F2} 最大 {max}");
        }

        return 0;
    }

    private static void RunFormat(PerfImage image, PerfFormat format, List<IPerfCodec> libs, StringBuilder csv)
    {
        Byte[] input;
        try
        {
            input = PerfInputs.Encode(image, format);
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[跳过] {format} 输入生成失败：{ex.Message}");
            return;
        }

        Console.WriteLine($"### {FormatName(format)} · 输入 {input.Length:N0} B");
        Console.WriteLine();
        Console.WriteLine("| 库 | 解码 ms | 解码分配 | 解码偏差 | 编码 ms | 编码分配 | 输出 B | 体积比 | 质量偏差 |");
        Console.WriteLine("|---|---:|---:|---:|---:|---:|---:|---:|---:|");

        // 解码参考：以 NewLife 解码结果为基准（无损格式应完全一致）
        var reference = default(Byte[]);
        try
        {
            reference = new NewLifeCodec().DecodeToRgba(input);
        }
        catch (Exception ex)
        {
            Console.WriteLine($"| NewLife 参考解码失败 | {Escape(ex.Message)} | | | | | | | |");
        }

        var rows = new List<Row>();
        foreach (var lib in libs)
        {
            var row = new Row { Library = lib.Name };

            if (lib.CanDecode(format))
            {
                try
                {
                    var sample = Measure(() =>
                    {
                        _holdDisposable = lib.Decode(input);
                        return _holdDisposable;
                    });
                    row.DecodeMs = sample.Ms;
                    row.DecodeAlloc = sample.AllocBytes;

                    var rgba = lib.DecodeToRgba(input);
                    if (rgba != null)
                    {
                        var (mean, max) = reference != null ? Diff(reference, rgba) : (0, 0);
                        row.DecodeDiff = mean;
                        row.DecodeMaxDiff = max;
                    }
                }
                catch (Exception ex)
                {
                    row.DecodeError = ex.GetType().Name + ": " + ex.Message;
                }
            }

            if (lib.CanEncode(format))
            {
                try
                {
                    lib.Prepare(image);
                    var sample = Measure(() =>
                    {
                        _holdBytes = lib.Encode(format);
                        return _holdBytes;
                    });
                    row.EncodeMs = sample.Ms;
                    row.EncodeAlloc = sample.AllocBytes;
                    row.OutputBytes = _holdBytes.Length;

                    var decoded = new NewLifeCodec().DecodeToRgba(_holdBytes);
                    var (mean, max) = Diff(image.Rgba, decoded);
                    row.EncodeDiff = mean;
                    row.EncodeMaxDiff = max;
                }
                catch (Exception ex)
                {
                    row.EncodeError = ex.GetType().Name + ": " + ex.Message;
                }
                finally
                {
                    lib.Release();
                }
            }

            rows.Add(row);
            WriteRow(row, image, format, input, csv);
        }

        Console.WriteLine();
    }

    private static void WriteRow(Row row, PerfImage image, PerfFormat format, Byte[] input, StringBuilder csv)
    {
        var sb = new StringBuilder();
        sb.Append("| ").Append(row.Library).Append(" | ");
        sb.Append(row.DecodeMs > 0 ? row.DecodeMs.ToString("N2") : row.DecodeError != null ? "✗" : "—").Append(" | ");
        sb.Append(row.DecodeMs > 0 ? Alloc(row.DecodeAlloc) : "").Append(" | ");
        sb.Append(row.DecodeMs > 0 ? $"{row.DecodeDiff:F1}/{row.DecodeMaxDiff}" : row.DecodeError != null ? Escape(row.DecodeError) : "").Append(" | ");
        sb.Append(row.EncodeMs > 0 ? row.EncodeMs.ToString("N2") : row.EncodeError != null ? "✗" : "—").Append(" | ");
        sb.Append(row.EncodeMs > 0 ? Alloc(row.EncodeAlloc) : "").Append(" | ");
        sb.Append(row.OutputBytes > 0 ? row.OutputBytes.ToString("N0") : "").Append(" | ");
        sb.Append(row.OutputBytes > 0 ? ((Double)row.OutputBytes / input.Length).ToString("F2") : "").Append(" | ");
        sb.Append(row.EncodeMs > 0 ? $"{row.EncodeDiff:F1}/{row.EncodeMaxDiff}" : row.EncodeError != null ? Escape(row.EncodeError) : "").Append(" |");
        Console.WriteLine(sb.ToString());

        csv.Append(image.Name).Append(',').Append(format).Append(',').Append(row.Library).Append(',')
            .Append("decode,").Append(row.DecodeMs.ToString("F3", CultureInfo.InvariantCulture)).Append(',')
            .Append(row.DecodeAlloc.ToString("F0", CultureInfo.InvariantCulture)).Append(',')
            .Append(",,").Append(row.DecodeDiff.ToString("F2", CultureInfo.InvariantCulture)).Append(',')
            .Append(row.DecodeMaxDiff).Append(',').Append(EscapeCsv(row.DecodeError)).AppendLine();
        csv.Append(image.Name).Append(',').Append(format).Append(',').Append(row.Library).Append(',')
            .Append("encode,").Append(row.EncodeMs.ToString("F3", CultureInfo.InvariantCulture)).Append(',')
            .Append(row.EncodeAlloc.ToString("F0", CultureInfo.InvariantCulture)).Append(',')
            .Append(row.OutputBytes).Append(',').Append(row.EncodeDiff.ToString("F2", CultureInfo.InvariantCulture)).Append(',')
            .Append(row.EncodeMaxDiff).Append(',').Append(EscapeCsv(row.EncodeError)).AppendLine();
    }

    #region 测量
    /// <summary>测量单次操作：预热后按耗时自适应 5~20 次取值，重复两批取较快的一批，降低机器噪声影响</summary>
    private static PerfSample Measure(Func<Object> op)
    {
        for (var i = 0; i < 2; i++)
        {
            var warm = op();
            (warm as IDisposable)?.Dispose();
        }

        var first = MeasureBatch(op);
        var second = MeasureBatch(op);

        return first.Ms <= second.Ms ? first : second;
    }

    private static PerfSample MeasureBatch(Func<Object> op)
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();

        var estimate = TimeOnce(op);
        var iterations = (Int32)Math.Clamp(300 / Math.Max(0.5, estimate), 5, 20);
        var times = new Double[iterations];
        var allocs = new Double[iterations];
        for (var i = 0; i < iterations; i++)
        {
            var before = GC.GetAllocatedBytesForCurrentThread();
            var start = Stopwatch.GetTimestamp();
            var result = op();
            var end = Stopwatch.GetTimestamp();
            var after = GC.GetAllocatedBytesForCurrentThread();
            (result as IDisposable)?.Dispose();

            times[i] = (end - start) * 1000.0 / Stopwatch.Frequency;
            allocs[i] = after - before;
        }

        return new PerfSample(Median(times), Median(allocs));
    }

    private static Double TimeOnce(Func<Object> op)
    {
        var start = Stopwatch.GetTimestamp();
        var result = op();
        var end = Stopwatch.GetTimestamp();
        (result as IDisposable)?.Dispose();

        return (end - start) * 1000.0 / Stopwatch.Frequency;
    }

    private static Double Median(Double[] values)
    {
        var copy = (Double[])values.Clone();
        Array.Sort(copy);
        return copy.Length % 2 == 1 ? copy[copy.Length / 2] : (copy[copy.Length / 2 - 1] + copy[copy.Length / 2]) / 2;
    }
    #endregion

    #region 辅助
    private static PerfImage BuildCorpus(String name) => name.ToLowerInvariant() switch
    {
        "photo" => PerfCorpus.Photo(),
        "photo256" => PerfCorpus.Photo(256),
        "photo512" => PerfCorpus.Photo(512),
        "photo2048" => PerfCorpus.Photo(2048),
        "screenshot" => PerfCorpus.Screenshot(),
        "alpha" => PerfCorpus.Alpha(),
        "noise" => PerfCorpus.Noise(),
        _ => null,
    };

    private static List<PerfFormat> ParseFormats(String value)
    {
        if (String.IsNullOrEmpty(value)) return [.. Enum.GetValues<PerfFormat>()];

        var list = new List<PerfFormat>();
        foreach (var item in value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            foreach (var format in Enum.GetValues<PerfFormat>())
            {
                if (format.ToString().Equals(item, StringComparison.OrdinalIgnoreCase))
                    list.Add(format);
            }
        }

        return list.Count > 0 ? list : [.. Enum.GetValues<PerfFormat>()];
    }

    private static List<IPerfCodec> ParseLibs(String value)
    {
        var all = new List<IPerfCodec>
        {
            new NewLifeCodec(),
            new ImageSharpCodec(),
            new SdcbCodec(),
            new SkiaCodec(),
            new StbCodec(),
            new MagickCodec(),
        };

        // GDI+ 只有 Windows 上有实现，其它平台不注册
        if (OperatingSystem.IsWindows()) all.Add(new DrawingCodec());

        if (String.IsNullOrEmpty(value)) return all;

        var names = value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return [.. all.Where(e => names.Any(n => e.Name.Equals(n, StringComparison.OrdinalIgnoreCase)))];
    }

    private static String GetArg(String[] args, String name)
    {
        for (var i = 0; i < args.Length; i++)
        {
            if (args[i].Equals(name, StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length) return args[i + 1];
            if (args[i].StartsWith(name + "=", StringComparison.OrdinalIgnoreCase)) return args[i][(name.Length + 1)..];
        }

        return null;
    }

    private static String FormatName(PerfFormat format) => format switch
    {
        PerfFormat.Png => "PNG",
        PerfFormat.Jpeg => "JPEG",
        PerfFormat.Gif => "GIF",
        PerfFormat.Bmp => "BMP",
        PerfFormat.WebpLossless => "WebP 无损",
        PerfFormat.WebpLossy => "WebP 有损",
        PerfFormat.Tiff => "TIFF",
        PerfFormat.Qoi => "QOI",
        PerfFormat.Pnm => "PNM",
        _ => format.ToString(),
    };

    private static String Alloc(Double bytes) => bytes >= 1024 * 1024
        ? $"{bytes / 1024 / 1024:N2} MB"
        : bytes >= 1024 ? $"{bytes / 1024:N1} KB" : $"{bytes:N0} B";

    private static String Escape(String value) => value.Replace("|", "\\|").Replace("\r", " ").Replace("\n", " ");

    private static String EscapeCsv(String value) => value == null ? "" : "\"" + value.Replace("\"", "\"\"") + "\"";

    /// <summary>逐通道平均绝对误差与最大误差</summary>
    private static (Double Mean, Int32 Max) Diff(Byte[] a, Byte[] b)
    {
        if (a == null || b == null || a.Length != b.Length) return (-1, -1);

        Int64 sum = 0;
        var max = 0;
        for (var i = 0; i < a.Length; i++)
        {
            var d = Math.Abs(a[i] - b[i]);
            sum += d;
            if (d > max) max = d;
        }

        return ((Double)sum / a.Length, max);
    }

    private sealed class Row
    {
        public String Library;
        public Double DecodeMs;
        public Double DecodeAlloc;
        public Double DecodeDiff;
        public Int32 DecodeMaxDiff;
        public String DecodeError;
        public Double EncodeMs;
        public Double EncodeAlloc;
        public Int32 OutputBytes;
        public Double EncodeDiff;
        public Int32 EncodeMaxDiff;
        public String EncodeError;
    }
    #endregion
}
