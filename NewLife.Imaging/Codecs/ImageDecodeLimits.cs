using System;

namespace NewLife.Imaging.Codecs;

/// <summary>解码尺寸安全上限</summary>
/// <remarks>
/// 解码器在分配像素缓冲**之前**用本类校验码流声明的尺寸，避免损坏或被伪造的头部把进程内存吃光：
/// 宽高必须为正、乘积不得让 Int32 数组长度溢出，并且像素数不得超过
/// <see cref="ImageDecodeOptions.MaxPixels"/>（未指定时用 <see cref="DefaultMaxPixels"/>）。
/// 超大图的正规解码走流式/内存映射路径（见 <see cref="ImageDecodeOptions.OutputBuffer"/> 与需求文档的超大图条目），
/// 由调用方显式放宽上限并为输出提供自备缓冲。
/// </remarks>
internal static class ImageDecodeLimits
{
    /// <summary>默认最大像素数（1 亿；按 RGBA8 计约 400 MB）</summary>
    public const Int64 DefaultMaxPixels = 100_000_000;

    /// <summary>取本次解码允许的最大像素数</summary>
    /// <param name="options">解码选项，可为空</param>
    /// <returns>像素上限，必为正</returns>
    public static Int64 GetMaxPixels(ImageDecodeOptions options) =>
        options != null && options.MaxPixels > 0 ? options.MaxPixels : DefaultMaxPixels;

    /// <summary>校验码流声明的图像尺寸</summary>
    /// <param name="width">宽度</param>
    /// <param name="height">高度</param>
    /// <param name="maxPixels">允许的最大像素数；不大于 0 时用 <see cref="DefaultMaxPixels"/></param>
    /// <param name="format">格式名，用于异常信息</param>
    /// <exception cref="InvalidDataException">尺寸非法、像素数超限或会让样本数组长度溢出</exception>
    public static void EnsurePixels(Int32 width, Int32 height, Int64 maxPixels, String format)
    {
        if (maxPixels <= 0) maxPixels = DefaultMaxPixels;

        if (width <= 0 || height <= 0) throw new InvalidDataException($"{format} 声明的图像尺寸非法：{width}×{height}。");

        var pixels = (Int64)width * height;
        if (pixels > maxPixels) throw new InvalidDataException($"{format} 声明的图像尺寸 {width}×{height}（{pixels} 像素）超过上限 {maxPixels}。");
        if (pixels > Int32.MaxValue) throw new InvalidDataException($"{format} 声明的图像尺寸 {width}×{height} 超出样本数组长度上限。");
    }

    /// <summary>校验通道样本总数能放进 Int32 长度的数组</summary>
    /// <param name="width">通道宽</param>
    /// <param name="height">通道高</param>
    /// <param name="channels">通道数</param>
    /// <param name="format">格式名，用于异常信息</param>
    /// <returns>样本总数</returns>
    /// <exception cref="InvalidDataException">尺寸非法或样本总数溢出</exception>
    public static Int32 EnsureSamples(Int32 width, Int32 height, Int32 channels, String format)
    {
        if (width <= 0 || height <= 0 || channels <= 0) throw new InvalidDataException($"{format} 声明的通道尺寸非法：{width}×{height}×{channels}。");

        var samples = (Int64)width * height * channels;
        if (samples > Int32.MaxValue) throw new InvalidDataException($"{format} 声明的样本总数 {samples} 超出数组长度上限。");

        return (Int32)samples;
    }
}
