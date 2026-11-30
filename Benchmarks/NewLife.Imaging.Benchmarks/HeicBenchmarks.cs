using BenchmarkDotNet.Attributes;
using NewLife.Imaging;
using NewLife.Imaging.Codecs;

namespace NewLife.Imaging.Benchmarks;

/// <summary>自研纯托管 HEIC 编码基准</summary>
[MemoryDiagnoser]
public class HeicBenchmarks
{
    private ImageFrame _frame512;
    private ImageFrame _frame1080;

    /// <summary>准备合成图</summary>
    [GlobalSetup]
    public void Setup()
    {
        _frame512 = CreateFrame(512, 512);
        _frame1080 = CreateFrame(1920, 1080);
    }

    /// <summary>512×512 q80 单图编码</summary>
    [Benchmark]
    public Byte[] Encode512() => new HeicEncoder().Encode(_frame512, new HeicEncodeOptions { Quality = 80 });

    /// <summary>1920×1080 q80 单图编码</summary>
    [Benchmark]
    public Byte[] Encode1080() => new HeicEncoder().Encode(_frame1080, new HeicEncodeOptions { Quality = 80 });

    /// <summary>1920×1080 q80、512 像素分块编码</summary>
    [Benchmark]
    public Byte[] Encode1080Tiled() => new HeicEncoder().Encode(_frame1080, new HeicEncodeOptions { Quality = 80, TileSize = 512 });

    private static ImageFrame CreateFrame(Int32 width, Int32 height)
    {
        var frame = new ImageFrame(width, height, PixelFormat.Rgba32);
        for (var y = 0; y < height; y++)
        {
            var row = frame.GetRowSpan(y);
            for (var x = 0; x < width; x++)
            {
                var offset = x * 4;
                row[offset] = (Byte)((x * 255) / width);
                row[offset + 1] = (Byte)((y * 255) / height);
                row[offset + 2] = (Byte)(((x + y) * 255) / (width + height));
                row[offset + 3] = 255;
            }
        }

        return frame;
    }
}
