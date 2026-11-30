#if WINDOWS
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

using NewLife.Imaging.Processing;

using Windows.Graphics.Imaging;

using WinRT;

namespace NewLife.Imaging.Interop;

/// <summary><see cref="SoftwareBitmap"/> 与 <see cref="ImageFrame"/> 互转</summary>
/// <remarks>
/// WinUI 3、UWP 与 WinRT 组件统一用 <see cref="SoftwareBitmap"/> 承载位图，可再交给 <c>SoftwareBitmapSource</c> 显示。
/// 中转格式为 Bgra8：读取时转成不预乘 Alpha，写出时按需预乘；其他像素格式交由系统做一次转换。
/// 仅在 Windows 目标框架下编译，不引入 Windows App SDK 依赖。
/// </remarks>
[SupportedOSPlatform("windows10.0.19041.0")]
public static class SoftwareBitmapInterop
{
    #region 转换
    /// <summary>把系统位图转换为图像帧</summary>
    /// <param name="bitmap">系统位图</param>
    /// <param name="format">目标像素格式，默认 Rgba32</param>
    /// <returns>图像帧，像素数据已复制</returns>
    public static ImageFrame ToImageFrame(SoftwareBitmap bitmap, PixelFormat format = PixelFormat.Rgba32)
    {
        if (bitmap == null) throw new ArgumentNullException(nameof(bitmap));

        var width = bitmap.PixelWidth;
        var height = bitmap.PixelHeight;
        if (width <= 0 || height <= 0) throw new ArgumentException("SoftwareBitmap has no pixel", nameof(bitmap));

        // 预乘 Alpha 或非 BGRA 格式先交给系统转成直通 Alpha 的 BGRA
        SoftwareBitmap converted = null;
        var source = bitmap;
        if (source.BitmapPixelFormat != BitmapPixelFormat.Bgra8 || source.BitmapAlphaMode == BitmapAlphaMode.Premultiplied)
        {
            converted = SoftwareBitmap.Convert(source, BitmapPixelFormat.Bgra8, BitmapAlphaMode.Straight);
            source = converted;
        }

        try
        {
            var bgra = ImageFrame.Create(width, height, PixelFormat.Bgra32);
            var stride = width * 4;
            var row = new Byte[stride];
            using (var buffer = source.LockBuffer(BitmapBufferAccessMode.Read))
            {
                var plane = buffer.GetPlaneDescription(0);
                using var reference = buffer.CreateReference();
                reference.As<IMemoryBufferByteAccess>().GetBuffer(out var data, out _);

                for (var y = 0; y < height; y++)
                {
                    Marshal.Copy(data + plane.StartIndex + y * plane.Stride, row, 0, stride);
                    row.AsSpan(0, stride).CopyTo(bgra.GetRowSpan(y));
                }
            }

            return format == PixelFormat.Bgra32 ? bgra : ImageProcessor.Convert(bgra, format);
        }
        finally
        {
            converted?.Dispose();
        }
    }

    /// <summary>把图像帧转换为系统位图</summary>
    /// <param name="frame">图像帧</param>
    /// <param name="premultiplyAlpha">是否写出预乘 Alpha，默认 false</param>
    /// <returns>可直接交给 WinUI/UWP 的 8 位 BGRA 位图</returns>
    public static SoftwareBitmap ToSoftwareBitmap(ImageFrame frame, Boolean premultiplyAlpha = false)
    {
        if (frame == null) throw new ArgumentNullException(nameof(frame));

        var bgra = frame.Format == PixelFormat.Bgra32 ? frame : ImageProcessor.Convert(frame, PixelFormat.Bgra32);
        var width = bgra.Width;
        var height = bgra.Height;
        var stride = width * 4;
        var alpha = premultiplyAlpha ? BitmapAlphaMode.Premultiplied : BitmapAlphaMode.Straight;
        var bitmap = new SoftwareBitmap(BitmapPixelFormat.Bgra8, width, height, alpha);
        var row = new Byte[stride];
        using (var buffer = bitmap.LockBuffer(BitmapBufferAccessMode.Write))
        {
            var plane = buffer.GetPlaneDescription(0);
            using var reference = buffer.CreateReference();
            reference.As<IMemoryBufferByteAccess>().GetBuffer(out var data, out _);

            for (var y = 0; y < height; y++)
            {
                bgra.GetRowSpan(y)[..stride].CopyTo(row);
                if (premultiplyAlpha) Premultiply(row);
                Marshal.Copy(row, 0, data + plane.StartIndex + y * plane.Stride, stride);
            }
        }

        return bitmap;
    }
    #endregion

    #region 辅助
    private static void Premultiply(Byte[] buffer)
    {
        for (var i = 0; i < buffer.Length; i += 4)
        {
            var alpha = buffer[i + 3];
            if (alpha is 0 or 255) continue;

            buffer[i] = (Byte)(buffer[i] * alpha / 255);
            buffer[i + 1] = (Byte)(buffer[i + 1] * alpha / 255);
            buffer[i + 2] = (Byte)(buffer[i + 2] * alpha / 255);
        }
    }

    /// <summary>WinRT 内存缓冲的 COM 视图，用于直接读写像素</summary>
    [ComImport, Guid("5b0d3235-4dba-4d44-865e-8f1d0e4fd04d"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMemoryBufferByteAccess
    {
        void GetBuffer(out IntPtr buffer, out UInt32 capacity);
    }
    #endregion
}
#endif
