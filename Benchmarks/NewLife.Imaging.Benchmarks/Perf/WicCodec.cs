#if WINDOWS
using NewLife.Imaging.Codecs;

using NlFrame = NewLife.Imaging.ImageFrame;
using NlPixelFormat = NewLife.Imaging.PixelFormat;

namespace NewLife.Imaging.Benchmarks;

/// <summary>Windows 系统图像管线（WIC）适配器，直接调用系统自带编解码器</summary>
public sealed class WicCodec : IPerfCodec
{
    private readonly Dictionary<PerfFormat, WindowsImagingCodec> _byFormat = [];
    private NlFrame _frame;

    /// <summary>名称</summary>
    public String Name => "NewLife(WIC)";

    /// <summary>实例化</summary>
    public WicCodec()
    {
        foreach (var format in new[] { "jpeg", "png", "bmp", "gif", "tiff" })
        {
            var codec = WindowsImagingCodec.Create(format);
            if (codec == null) continue;

            var key = format switch
            {
                "jpeg" => PerfFormat.Jpeg,
                "png" => PerfFormat.Png,
                "bmp" => PerfFormat.Bmp,
                "gif" => PerfFormat.Gif,
                _ => PerfFormat.Tiff,
            };
            _byFormat[key] = codec;
        }
    }

    /// <summary>是否支持解码</summary>
    public Boolean CanDecode(PerfFormat format) => _byFormat.ContainsKey(format);

    /// <summary>是否支持编码</summary>
    public Boolean CanEncode(PerfFormat format) => _byFormat.ContainsKey(format) &&
        _byFormat[format].Capabilities.HasFlag(ImageCodecCapabilities.Encode);

    /// <summary>解码</summary>
    public Object Decode(Byte[] data)
    {
        foreach (var codec in _byFormat.Values)
        {
            if (codec.TryDetectFormat(data, out _)) return codec.Decode(data, new ImageDecodeOptions { Format = NlPixelFormat.Rgba32 });
        }

        throw new NotSupportedException("WIC 无法识别该数据");
    }

    /// <summary>解码为 RGBA32</summary>
    public Byte[] DecodeToRgba(Byte[] data) => NewLifeCodec.CopyRows((NlFrame)Decode(data));

    /// <summary>准备编码源对象</summary>
    public void Prepare(PerfImage image)
    {
        var frame = NlFrame.Create(image.Width, image.Height, NlPixelFormat.Rgba32);
        var rowBytes = image.Width * 4;
        for (var y = 0; y < image.Height; y++)
            image.Rgba.AsSpan(y * rowBytes, rowBytes).CopyTo(frame.GetRowSpan(y));

        _frame = frame;
    }

    /// <summary>编码</summary>
    public Byte[] Encode(PerfFormat format) => _byFormat[format].Encode(_frame, new ImageEncodeOptions { Quality = 90 });

    /// <summary>释放</summary>
    public void Release() => _frame = null;
}
#endif
