#if NET10_0_OR_GREATER
using System;
using PictureSharp;
using PictureSharp.Formats;
using NlImageFrame = NewLife.Imaging.ImageFrame;
using NlPixelFormat = NewLife.Imaging.PixelFormat;

namespace XUnitTest;

/// <summary>PictureSharp 解码参考实现。仅用于测试对照，不进入主包。</summary>
internal static class PictureSharpOracle
{
    private static readonly Object _lock = new();
    private static Boolean _registered;

    /// <summary>用 PictureSharp 解码图片，返回 Rgba32/Rgba64 帧</summary>
    /// <param name="data">编码数据</param>
    /// <returns>解码帧</returns>
    public static NlImageFrame Decode(Byte[] data)
    {
        EnsureRegistered();

        using var image = Image.Load(data, new DecoderOptions { PreserveBitDepth = true });
        var format = image.PixelType == PixelType.Rgba64 ? NlPixelFormat.Rgba64 : NlPixelFormat.Rgba32;
        var frame = new NlImageFrame(image.Width, image.Height, format);
        image.CopyPixelDataTo(frame.GetPixelSpan(), format == NlPixelFormat.Rgba64 ? PictureSharp.PixelFormat.Rgba64 : PictureSharp.PixelFormat.Rgba32, 0);

        return frame;
    }

    /// <summary>用 PictureSharp 检查图片是否带可写出的 HDR 增益图</summary>
    /// <param name="data">编码数据</param>
    /// <returns>存在增益图时返回 true</returns>
    public static Boolean HasGainMap(Byte[] data)
    {
        EnsureRegistered();

        using var image = Image.Load(data, new DecoderOptions { LoadGainMap = true });
        return image.GetGainMap(false) != null;
    }

    private static void EnsureRegistered()
    {
        if (_registered) return;

        lock (_lock)
        {
            if (_registered) return;

            ImageConfiguration.Default = ImageConfiguration.Default.ToBuilder()
                .AddFormat(new PictureSharp.Formats.Heif.HeifFormat())
                .Build();
            _registered = true;
        }
    }
}
#endif
