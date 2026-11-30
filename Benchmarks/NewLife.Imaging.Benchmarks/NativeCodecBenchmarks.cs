using BenchmarkDotNet.Attributes;

using NewLife.Imaging;
using NewLife.Imaging.Codecs;
using NewLife.Imaging.Native;

namespace NewLife.Imaging.Benchmarks;

/// <summary>托管线与第三方原生线的编解码对比</summary>
/// <remarks>运行前需安装 libjpeg-turbo/libpng/libwebp/libtiff；原生库缺失时对应基准会抛出异常。</remarks>
[MemoryDiagnoser]
public class NativeCodecBenchmarks
{
    private ImageFrame _frame;
    private Byte[] _managedJpeg;
    private Byte[] _nativeJpeg;
    private Byte[] _managedPng;
    private Byte[] _nativePng;
    private Byte[] _managedWebP;
    private Byte[] _nativeWebP;
    private Byte[] _managedTiff;
    private Byte[] _nativeTiff;

    [GlobalSetup]
    public void Setup()
    {
        _frame = CreateFrame(256, 256);
        _managedJpeg = new JpegCodec().Encode(_frame, 90);
        _managedPng = new PngCodec().Encode(_frame);
        _managedWebP = new WebPCodec().Encode(_frame);
        _managedTiff = new TiffCodec().Encode(_frame);

        if (TurboJpegEncoder.IsAvailable) _nativeJpeg = new TurboJpegEncoder().Encode(_frame, new JpegEncodeOptions { Quality = 90 });
        if (LibPngEncoder.IsAvailable) _nativePng = new LibPngEncoder().Encode(_frame);
        if (LibWebPEncoder.IsAvailable) _nativeWebP = new LibWebPEncoder().Encode(_frame, new WebpEncodeOptions { Lossless = true });
        if (LibTiffEncoder.IsAvailable) _nativeTiff = new LibTiffEncoder().Encode(_frame);
    }

    [Benchmark(Baseline = true)]
    public Byte[] Jpeg_Encode_Managed() => new JpegCodec().Encode(_frame, 90);

    [Benchmark]
    public Byte[] Jpeg_Encode_Native() => new TurboJpegEncoder().Encode(_frame, new JpegEncodeOptions { Quality = 90 });

    [Benchmark]
    public ImageFrame Jpeg_Decode_Managed() => new JpegCodec().Decode(_managedJpeg);

    [Benchmark]
    public ImageFrame Jpeg_Decode_Native() => new TurboJpegDecoder().Decode(_nativeJpeg);

    [Benchmark]
    public Byte[] Png_Encode_Managed() => new PngCodec().Encode(_frame);

    [Benchmark]
    public Byte[] Png_Encode_Native() => new LibPngEncoder().Encode(_frame);

    [Benchmark]
    public ImageFrame Png_Decode_Managed() => new PngCodec().Decode(_managedPng);

    [Benchmark]
    public ImageFrame Png_Decode_Native() => new LibPngDecoder().Decode(_nativePng);

    [Benchmark]
    public Byte[] WebP_Encode_Managed() => new WebPCodec().Encode(_frame);

    [Benchmark]
    public Byte[] WebP_Encode_Native() => new LibWebPEncoder().Encode(_frame, new WebpEncodeOptions { Lossless = true });

    [Benchmark]
    public ImageFrame WebP_Decode_Managed() => new WebPCodec().Decode(_managedWebP);

    [Benchmark]
    public ImageFrame WebP_Decode_Native() => new LibWebPDecoder().Decode(_nativeWebP);

    [Benchmark]
    public Byte[] Tiff_Encode_Managed() => new TiffCodec().Encode(_frame);

    [Benchmark]
    public Byte[] Tiff_Encode_Native() => new LibTiffEncoder().Encode(_frame);

    [Benchmark]
    public ImageFrame Tiff_Decode_Managed() => new TiffCodec().Decode(_managedTiff);

    [Benchmark]
    public ImageFrame Tiff_Decode_Native() => new LibTiffDecoder().Decode(_nativeTiff);

    private static ImageFrame CreateFrame(Int32 width, Int32 height)
    {
        var frame = new ImageFrame(width, height, PixelFormat.Rgba32);
        for (var y = 0; y < height; y++)
        {
            var row = frame.GetRowSpan(y);
            for (var x = 0; x < width; x++)
            {
                var offset = x * 4;
                row[offset] = (Byte)(x & 0xFF);
                row[offset + 1] = (Byte)(y & 0xFF);
                row[offset + 2] = (Byte)((x + y) & 0xFF);
                row[offset + 3] = 255;
            }
        }

        return frame;
    }
}
