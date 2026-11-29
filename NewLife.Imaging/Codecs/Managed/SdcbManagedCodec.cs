#if NET10_0_OR_GREATER
using System.Runtime.InteropServices;

using SdcbImageInfo = Sdcb.SimdCodecs.Abstractions.ImageInfo;
using SdcbDecodedImage = Sdcb.SimdCodecs.Abstractions.IDecodedImage;

namespace NewLife.Imaging.Codecs;

/// <summary>纯托管解码委托，返回 Sdcb 的解码结果</summary>
/// <param name="data">图像数据</param>
/// <param name="image">解码得到的图像</param>
/// <returns>解码成功时返回 true</returns>
internal delegate Boolean SdcbDecodeHandler(ReadOnlySpan<Byte> data, out SdcbDecodedImage image);

/// <summary>纯托管头信息读取委托</summary>
/// <param name="data">图像数据</param>
/// <param name="info">解析得到的头信息</param>
/// <returns>解析成功时返回 true</returns>
internal delegate Boolean SdcbInfoHandler(ReadOnlySpan<Byte> data, out SdcbImageInfo info);

/// <summary>直接解码到 RGBA32 目标缓冲的委托</summary>
/// <param name="data">图像数据</param>
/// <param name="destination">目标缓冲</param>
/// <param name="stride">目标行跨度</param>
/// <returns>解码成功时返回 true</returns>
internal delegate Boolean SdcbDecodeIntoHandler(ReadOnlySpan<Byte> data, Span<Byte> destination, Int32 stride);

/// <summary>Sdcb 纯托管解码器适配辅助</summary>
/// <remarks>负责把 Sdcb 的解码结果统一转成主包 <see cref="ImageFrame"/>，并补齐空数据与损坏数据的错误语义。</remarks>
internal static class SdcbManagedCodec
{
    /// <summary>解码为 RGBA32 图像帧</summary>
    /// <param name="data">图像数据</param>
    /// <param name="format">格式名称，用于错误提示</param>
    /// <param name="targetFormat">目标像素格式，决定是否保留 16 位精度</param>
    /// <param name="handler">实际解码委托</param>
    /// <returns>图像帧</returns>
    /// <exception cref="ArgumentException">数据为空</exception>
    /// <exception cref="InvalidDataException">数据无法解码</exception>
    public static ImageFrame Decode(ReadOnlyMemory<Byte> data, String format, PixelFormat targetFormat, SdcbDecodeHandler handler)
    {
        if (data.IsEmpty) throw new ArgumentException("Image data is empty", nameof(data));

        if (!handler(data.Span, out var image) || image == null)
            throw new InvalidDataException($"Failed to decode {format} image.");

        using (image)
        {
            var width = image.Width;
            var height = image.Height;
            if (width <= 0 || height <= 0) throw new InvalidDataException($"Invalid {format} image size.");

            var length = width * height * 4;
            if (IsWide(targetFormat))
            {
                var frame = new ImageFrame(width, height, PixelFormat.Rgba64);
                var pixels = image.ToRgba16();
                if (pixels.Length < length) throw new InvalidDataException($"Truncated {format} pixel buffer.");

                MemoryMarshal.AsBytes(pixels.AsSpan(0, length)).CopyTo(frame.GetPixelSpan());

                return frame;
            }
            else
            {
                var frame = new ImageFrame(width, height, PixelFormat.Rgba32);
                var pixels = image.ToRgba8();
                if (pixels.Length < length) throw new InvalidDataException($"Truncated {format} pixel buffer.");

                pixels.AsSpan(0, length).CopyTo(frame.GetPixelSpan());

                return frame;
            }
        }
    }

    /// <summary>直接解码到 RGBA32 图像帧，避免中间缓冲</summary>
    /// <param name="data">图像数据</param>
    /// <param name="format">格式名称</param>
    /// <param name="infoHandler">头信息解析委托</param>
    /// <param name="handler">解码委托</param>
    /// <param name="frame">解码得到的图像帧</param>
    /// <returns>解码成功时返回 true</returns>
    public static Boolean TryDecodeDirect(ReadOnlyMemory<Byte> data, String format, SdcbInfoHandler infoHandler, SdcbDecodeIntoHandler handler, out ImageFrame frame)
    {
        frame = null;
        if (data.IsEmpty || !TryReadInfo(data.Span, infoHandler, out var info)) return false;

        var result = new ImageFrame(info.Width, info.Height, PixelFormat.Rgba32);
        try
        {
            if (!handler(data.Span, result.GetPixelSpan(), result.Stride)) return false;
        }
        catch (Exception)
        {
            return false;
        }

        frame = result;

        return true;
    }

    /// <summary>目标格式是否需要 16 位中间缓冲</summary>
    /// <param name="format">目标像素格式</param>
    /// <returns>16 位或浮点格式返回 true</returns>
    public static Boolean IsWide(PixelFormat format) => format
        is PixelFormat.Gray16
        or PixelFormat.Rgb48
        or PixelFormat.Rgba64
        or PixelFormat.GrayFloat32
        or PixelFormat.RgbFloat32
        or PixelFormat.RgbaFloat32;

    /// <summary>读取 Sdcb 头信息；失败时返回 false</summary>
    /// <param name="data">图像数据</param>
    /// <param name="handler">实际解析委托</param>
    /// <param name="info">解析结果</param>
    /// <returns>解析成功时返回 true</returns>
    public static Boolean TryReadInfo(ReadOnlySpan<Byte> data, SdcbInfoHandler handler, out SdcbImageInfo info)
    {
        info = default;
        if (data.IsEmpty) return false;

        try
        {
            return handler(data, out info) && info.Width > 0 && info.Height > 0;
        }
        catch (Exception)
        {
            info = default;

            return false;
        }
    }
}
#endif
