using System.Diagnostics.CodeAnalysis;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.Versioning;
using NewLife.Imaging.Codecs;
using NewLife.Imaging.Processing;

namespace NewLife.Imaging.Interop;

/// <summary>System.Drawing.Bitmap 与 <see cref="ImageFrame"/> 互转</summary>
/// <remarks>
/// 只做像素搬运，不改变像素语义：<see cref="ImageFrame"/> 侧统一经 Bgra32 中转，可与任意 8 位格式互转。
/// System.Drawing.Common 仅支持 Windows，非 Windows 运行时由该库自身抛出 <see cref="PlatformNotSupportedException"/>。
/// <para>System.Drawing.Common 自 .NET 7 起不支持 NativeAOT 与裁剪，引用本类必须关闭 AOT/裁剪；</para>
/// <para>需要 AOT 的场景请改用 <c>NewLife.Imaging.SkiaSharp</c> 桥接包。</para>
/// </remarks>
[SupportedOSPlatform("windows")]
[RequiresDynamicCode("System.Drawing.Common 在 NativeAOT 下不可用")]
[RequiresUnreferencedCode("System.Drawing.Common 在裁剪后不可用")]
public static class SystemDrawingInterop
{
    #region 转换
    /// <summary>把图像帧转换为位图</summary>
    /// <param name="frame">图像帧</param>
    /// <returns>32 位 ARGB 位图，调用方负责释放</returns>
    public static Bitmap ToBitmap(ImageFrame frame)
    {
        if (frame == null) throw new ArgumentNullException(nameof(frame));

        var bgra = frame.Format == PixelFormat.Bgra32 ? frame : ImageProcessor.Convert(frame, PixelFormat.Bgra32);
        var width = bgra.Width;
        var height = bgra.Height;
        var bitmap = new Bitmap(width, height, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        var rect = new Rectangle(0, 0, width, height);
        var data = bitmap.LockBits(rect, ImageLockMode.WriteOnly, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        try
        {
            var rowBytes = width * 4;
            for (var y = 0; y < height; y++)
            {
                var source = bgra.GetRowSpan(y)[..rowBytes];
                CopyToPointer(source, data.Scan0 + y * data.Stride);
            }
        }
        finally
        {
            bitmap.UnlockBits(data);
        }

        return bitmap;
    }

    /// <summary>把位图转换为图像帧</summary>
    /// <param name="bitmap">位图</param>
    /// <param name="format">目标像素格式，默认 Rgba32</param>
    /// <returns>图像帧，像素数据已复制，与位图不再共享内存</returns>
    public static ImageFrame ToImageFrame(Bitmap bitmap, PixelFormat format = PixelFormat.Rgba32)
    {
        if (bitmap == null) throw new ArgumentNullException(nameof(bitmap));

        var width = bitmap.Width;
        var height = bitmap.Height;
        if (width <= 0 || height <= 0) throw new ArgumentException("Bitmap has no pixel", nameof(bitmap));

        var rect = new Rectangle(0, 0, width, height);
        Bitmap source = bitmap;
        Bitmap converted = null;
        // 预乘 Alpha 与 24/16 位等格式先归一化为 32bppArgb，避免手工还原预乘
        if (bitmap.PixelFormat != System.Drawing.Imaging.PixelFormat.Format32bppArgb)
        {
            converted = bitmap.Clone(rect, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
            source = converted;
        }

        try
        {
            var data = source.LockBits(rect, ImageLockMode.ReadOnly, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
            try
            {
                var bgra = ImageFrame.Create(width, height, PixelFormat.Bgra32);
                for (var y = 0; y < height; y++) CopyFromPointer(data.Scan0 + y * data.Stride, bgra.GetRowSpan(y));

                return format == PixelFormat.Bgra32 ? bgra : ImageProcessor.Convert(bgra, format);
            }
            finally
            {
                source.UnlockBits(data);
            }
        }
        finally
        {
            converted?.Dispose();
        }
    }

    /// <summary>把位图编码为指定格式的字节数组</summary>
    /// <param name="bitmap">位图</param>
    /// <param name="extension">目标格式扩展名，如 png</param>
    /// <param name="options">编码参数，可为空</param>
    /// <returns>编码结果</returns>
    public static Byte[] Encode(Bitmap bitmap, String extension, ImageEncodeOptions options = null)
    {
        if (bitmap == null) throw new ArgumentNullException(nameof(bitmap));
        if (extension == null) throw new ArgumentNullException(nameof(extension));

        return ImageCodecs.Encode(ToImageFrame(bitmap), extension, options);
    }

    /// <summary>把字节数组解码为位图</summary>
    /// <param name="data">图像数据</param>
    /// <param name="options">解码参数，可为空</param>
    /// <returns>32 位 ARGB 位图，调用方负责释放</returns>
    public static Bitmap Decode(Byte[] data, ImageDecodeOptions options = null)
    {
        if (data == null) throw new ArgumentNullException(nameof(data));

        return ToBitmap(ImageCodecs.Decode(data, options));
    }
    #endregion

    #region 指针搬运
    private static unsafe void CopyToPointer(ReadOnlySpan<Byte> source, IntPtr destination) =>
        source.CopyTo(new Span<Byte>((void*)destination, source.Length));

    private static unsafe void CopyFromPointer(IntPtr source, Span<Byte> destination) =>
        new ReadOnlySpan<Byte>((void*)source, destination.Length).CopyTo(destination);
    #endregion
}
