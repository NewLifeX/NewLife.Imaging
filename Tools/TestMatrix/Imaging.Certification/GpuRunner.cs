using System.Diagnostics;
using System.Reflection;
using System.Text.Json;

using NewLife.Imaging;
using NewLife.Imaging.Codecs;
using NewLife.Imaging.Processing;

namespace Imaging.Certification;

/// <summary>GPU 加速认证：探测 OpenCL/nvJPEG，比较 GPU 与 CPU 结果并输出机器可读状态</summary>
internal static class GpuRunner
{
    public static Int32 Run(String[] args)
    {
        var outPath = CommandArgs.Get(args, "--out");
        var old = ImageProcessor.GpuEnabled;
        var result = new GpuResult
        {
            Machine = Environment.MachineName,
            OS = System.Runtime.InteropServices.RuntimeInformation.OSDescription,
            Architecture = System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture.ToString(),
            Framework = System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription,
        };

        try
        {
            ImageProcessor.GpuEnabled = true;
            result.GpuHardware = GetHardwareName();
            (result.OpenClAvailable, result.OpenClDevice) = GetOpenClInfo();
            result.NvJpegAvailable = ProbeNvJpeg();

            var available = result.OpenClAvailable || result.NvJpegAvailable;
            ImageFrame source = null;
            if (available) source = CreateImage(1280, 1024);

            if (result.OpenClAvailable)
            {
                var cpuBlur = Measure(() =>
                {
                    ImageProcessor.GpuEnabled = false;
                    return ImageProcessor.GaussianBlur(source, 1.2);
                });
                var gpuBlur = Measure(() =>
                {
                    ImageProcessor.GpuEnabled = true;
                    return ImageProcessor.GaussianBlur(source, 1.2);
                });

                var blurSame = cpuBlur.Frame.ToArray().AsSpan().SequenceEqual(gpuBlur.Frame.ToArray());
                result.Checks.Add(new GpuCheck
                {
                    Name = "gaussian-blur",
                    Pass = blurSame,
                    CpuMs = Math.Round(cpuBlur.Elapsed.TotalMilliseconds, 2),
                    GpuMs = Math.Round(gpuBlur.Elapsed.TotalMilliseconds, 2),
                    Detail = blurSame ? "GPU 与 CPU 逐字节一致" : "GPU 与 CPU 像素不一致",
                });
            }

            if (result.NvJpegAvailable)
            {
                var jpeg = new JpegCodec().Encode(source, 90);
                // 预热 JIT 与 nvJPEG/CUDA 初始化，避免把首次调用开销算进耗时。
                _ = ImageCodecs.Decode(jpeg, new ImageDecodeOptions { Format = PixelFormat.Rgba32 });
                _ = ImageCodecs.Decode(jpeg, new ImageDecodeOptions { Format = PixelFormat.Rgba32, UseGpu = true });
                var cpuJpeg = Measure(() => ImageCodecs.Decode(jpeg, new ImageDecodeOptions { Format = PixelFormat.Rgba32 }));
                var gpuJpeg = Measure(() => ImageCodecs.Decode(jpeg, new ImageDecodeOptions { Format = PixelFormat.Rgba32, UseGpu = true }));

                var a = cpuJpeg.Frame.ToArray();
                var b = gpuJpeg.Frame.ToArray();
                var sameSize = cpuJpeg.Frame.Width == gpuJpeg.Frame.Width && cpuJpeg.Frame.Height == gpuJpeg.Frame.Height && a.Length == b.Length;
                var mean = 0D;
                var max = 0;
                if (sameSize)
                {
                    Int64 sum = 0;
                    for (var i = 0; i < a.Length; i++)
                    {
                        var diff = Math.Abs(a[i] - b[i]);
                        sum += diff;
                        if (diff > max) max = diff;
                    }

                    mean = (Double)sum / a.Length;
                }

                result.Checks.Add(new GpuCheck
                {
                    Name = "jpeg-decode",
                    Pass = sameSize && mean <= 3,
                    CpuMs = Math.Round(cpuJpeg.Elapsed.TotalMilliseconds, 2),
                    GpuMs = Math.Round(gpuJpeg.Elapsed.TotalMilliseconds, 2),
                    Detail = sameSize ? $"宽高一致，平均误差 {mean:F2}，最大误差 {max}" : "GPU 与 CPU 尺寸不一致",
                });
            }

            var passed = result.Checks.All(e => e.Pass);
            result.Status = !available ? "skip" : passed ? "pass" : "fail";
            result.Reason = !available
                ? result.GpuHardware == null
                    ? "未探测到 OpenCL GPU 或 nvJPEG，走 CPU 回退"
                    : $"检测到 {result.GpuHardware}，但没有可用的 OpenCL/nvJPEG 后端，走 CPU 回退"
                : passed ? "" : "GPU 路径与 CPU 结果不一致";
        }
        catch (Exception ex)
        {
            result.Status = "fail";
            result.Reason = ex.GetType().Name + ": " + ex.Message;
        }
        finally
        {
            ImageProcessor.GpuEnabled = old;
        }

        if (!String.IsNullOrEmpty(outPath))
        {
            var dir = Path.GetDirectoryName(Path.GetFullPath(outPath));
            if (!String.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            File.WriteAllText(outPath, JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true }));
        }

        Console.WriteLine($"machine       : {result.Machine}");
        Console.WriteLine($"os            : {result.OS}");
        Console.WriteLine($"architecture  : {result.Architecture}");
        Console.WriteLine($"gpu hardware  : {result.GpuHardware ?? "unavailable"}");
        Console.WriteLine($"opencl        : {(result.OpenClAvailable ? result.OpenClDevice : "unavailable")}");
        Console.WriteLine($"nvjpeg        : {(result.NvJpegAvailable ? "available" : "unavailable")}");
        foreach (var check in result.Checks)
        {
            Console.WriteLine($"{check.Name,-14}: {(check.Pass ? "通过" : "失败")} {check.Detail}（CPU {check.CpuMs:F1} ms / GPU {check.GpuMs:F1} ms）");
        }
        Console.WriteLine($"status        : {result.Status}{(String.IsNullOrEmpty(result.Reason) ? "" : " - " + result.Reason)}");

        return result.Status switch
        {
            "pass" => 0,
            "skip" => 2,
            _ => 1,
        };
    }

    private static (ImageFrame Frame, TimeSpan Elapsed) Measure(Func<ImageFrame> action)
    {
        var watch = Stopwatch.StartNew();
        var frame = action();
        watch.Stop();
        return (frame, watch.Elapsed);
    }

    private static String GetHardwareName()
    {
        if (!OperatingSystem.IsLinux()) return null;

        try
        {
            foreach (var dir in Directory.GetDirectories("/sys/class/devfreq"))
            {
                var name = Path.GetFileName(dir);
                if (name.EndsWith(".gpu", StringComparison.OrdinalIgnoreCase)) return $"Mali GPU ({name})";
            }
        }
        catch (Exception) { }

        return null;
    }

    private static ImageFrame CreateImage(Int32 width, Int32 height)
    {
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

        return frame;
    }

    private static (Boolean Available, String Device) GetOpenClInfo()
    {
        var type = typeof(ImageProcessor).Assembly.GetType("NewLife.Imaging.Processing.GpuAccelerator", false);
        if (type == null) return (false, null);

        var available = type.GetProperty("IsAvailable", BindingFlags.Public | BindingFlags.Static)?.GetValue(null) is true;
        var context = type.GetField("_context", BindingFlags.NonPublic | BindingFlags.Static)?.GetValue(null);
        var device = context?.GetType().GetProperty("DeviceName", BindingFlags.Public | BindingFlags.Instance)?.GetValue(context) as String;

        return (available, device);
    }

    private static Boolean ProbeNvJpeg()
    {
        try
        {
            var jpeg = new JpegCodec().Encode(CreateImage(64, 64), 90);
            _ = ImageCodecs.Decode(jpeg, new ImageDecodeOptions { Format = PixelFormat.Rgba32, UseGpu = true });
            return IsNvJpegAvailable();
        }
        catch (Exception)
        {
            return false;
        }
    }

    private static Boolean IsNvJpegAvailable()
    {
        var type = typeof(ImageProcessor).Assembly.GetType("NewLife.Imaging.Codecs.NvJpegDecoder", false);
        if (type == null) return false;

        var initialized = type.GetField("_initialized", BindingFlags.NonPublic | BindingFlags.Static)?.GetValue(null) is true;
        var available = type.GetField("_available", BindingFlags.NonPublic | BindingFlags.Static)?.GetValue(null) is true;

        return initialized && available;
    }

    private sealed class GpuResult
    {
        public String Machine { get; set; }
        public String OS { get; set; }
        public String Architecture { get; set; }
        public String Framework { get; set; }
        public String GpuHardware { get; set; }
        public Boolean OpenClAvailable { get; set; }
        public String OpenClDevice { get; set; }
        public Boolean NvJpegAvailable { get; set; }
        public String Status { get; set; }
        public String Reason { get; set; }
        public List<GpuCheck> Checks { get; } = [];
    }

    private sealed class GpuCheck
    {
        public String Name { get; set; }
        public Boolean Pass { get; set; }
        public Double CpuMs { get; set; }
        public Double GpuMs { get; set; }
        public String Detail { get; set; }
    }
}
