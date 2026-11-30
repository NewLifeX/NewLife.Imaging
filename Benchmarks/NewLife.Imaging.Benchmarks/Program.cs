using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Configs;
using BenchmarkDotNet.Running;
using NewLife.Imaging;
using NewLife.Imaging.Codecs;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats.Jpeg;
using SixLabors.ImageSharp.Formats.Png;
using SixLabors.ImageSharp.PixelFormats;
using SdcbPixelFormat = Sdcb.SimdCodecs.Abstractions.PixelFormat;
using NewLifeFrame = NewLife.Imaging.ImageFrame;

using NewLife.Imaging.Benchmarks;

if (args.Length > 0 && args[0].Equals("compare", StringComparison.OrdinalIgnoreCase))
    return PerfCompare.Run(args[1..]);

// 基准产物固定落到 Bin，避免在仓库根目录生成 BenchmarkDotNet.Artifacts
var artifacts = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "BenchmarkDotNet.Artifacts"));
var config = ManualConfig.Create(DefaultConfig.Instance).WithArtifactsPath(artifacts);

BenchmarkSwitcher.FromAssembly(typeof(CodecBenchmarks).Assembly).Run(args, config);
return 0;

/// <summary>与 ImageSharp、Sdcb.SimdCodecs 的编解码对比</summary>
[MemoryDiagnoser]
public class CodecBenchmarks
{
    private NewLifeFrame _frame;
    private Byte[] _newLifePng;
    private Byte[] _newLifeJpeg;
    private Byte[] _imageSharpPng;
    private Byte[] _imageSharpJpeg;
    private Image<Rgba32> _imageSharpFrame;

    [GlobalSetup]
    public void Setup()
    {
        _frame = CreateFrame(256, 256);
        _newLifePng = new PngCodec().Encode(_frame);
        _newLifeJpeg = new JpegCodec().Encode(_frame, 90);

        _imageSharpFrame = Image.Load<Rgba32>(_newLifePng);
        using var png = new MemoryStream();
        _imageSharpFrame.SaveAsPng(png);
        _imageSharpPng = png.ToArray();

        using var jpeg = new MemoryStream();
        _imageSharpFrame.SaveAsJpeg(jpeg, new JpegEncoder { Quality = 90 });
        _imageSharpJpeg = jpeg.ToArray();
    }

    [GlobalCleanup]
    public void Cleanup() => _imageSharpFrame.Dispose();

    [Benchmark]
    public NewLifeFrame NewLife_DecodePng() => ImageCodecs.Decode(_newLifePng, PixelFormat.Rgba32);

    [Benchmark]
    public NewLifeFrame NewLife_DecodeJpeg() => ImageCodecs.Decode(_newLifeJpeg, PixelFormat.Rgba32);

    [Benchmark]
    public Byte[] NewLife_EncodePng() => new PngCodec().Encode(_frame);

    [Benchmark]
    public Byte[] NewLife_EncodeJpeg() => new JpegCodec().Encode(_frame, 90);

    [Benchmark]
    public Image<Rgba32> ImageSharp_DecodePng() => Image.Load<Rgba32>(_newLifePng);

    [Benchmark]
    public Image<Rgba32> ImageSharp_DecodeJpeg() => Image.Load<Rgba32>(_newLifeJpeg);

    [Benchmark]
    public Byte[] ImageSharp_EncodePng()
    {
        using var stream = new MemoryStream();
        _imageSharpFrame.SaveAsPng(stream, new PngEncoder());
        return stream.ToArray();
    }

    [Benchmark]
    public Byte[] ImageSharp_EncodeJpeg()
    {
        using var stream = new MemoryStream();
        _imageSharpFrame.SaveAsJpeg(stream, new JpegEncoder { Quality = 90 });
        return stream.ToArray();
    }

    [Benchmark]
    public Int32 Sdcb_DecodePng()
    {
        using var buffer = Sdcb.SimdCodecs.ImageCodecs.Decode(_newLifePng, SdcbPixelFormat.Rgba32);
        return buffer.Width * buffer.Height;
    }

    [Benchmark]
    public Int32 Sdcb_DecodeJpeg()
    {
        using var buffer = Sdcb.SimdCodecs.ImageCodecs.Decode(_newLifeJpeg, SdcbPixelFormat.Rgba32);
        return buffer.Width * buffer.Height;
    }

    private static NewLifeFrame CreateFrame(Int32 width, Int32 height)
    {
        var frame = NewLifeFrame.Create(width, height, PixelFormat.Rgba32);
        for (var y = 0; y < height; y++)
        {
            var row = frame.GetRowSpan(y);
            for (var x = 0; x < width; x++)
            {
                var offset = x * 4;
                row[offset] = (Byte)(x * 255 / Math.Max(1, width - 1));
                row[offset + 1] = (Byte)(y * 255 / Math.Max(1, height - 1));
                row[offset + 2] = (Byte)((x + y) * 255 / Math.Max(1, width + height - 2));
                row[offset + 3] = 255;
            }
        }

        return frame;
    }
}
