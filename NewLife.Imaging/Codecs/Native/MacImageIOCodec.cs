#if NETCOREAPP3_0_OR_GREATER
using System.Diagnostics.CodeAnalysis;
using System.Runtime.InteropServices;

using NewLife.Imaging.Processing;

namespace NewLife.Imaging.Codecs;

/// <summary>macOS 系统图像管线（ImageIO）解码器</summary>
/// <remarks>
/// 直接调用系统的 ImageIO/CoreGraphics，不随包分发原生资产：系统能解的格式（HEIC/HEIF、AVIF、JPEG、PNG、TIFF 等）
/// 都能解码。只在 macOS 上生效，其它平台 <see cref="IsAvailable"/> 为 false 且不注册；
/// 系统实现排在托管实现之后，只承接托管控件不了的格式。像素按 RGBA8 取出，预乘 Alpha 会还原成直通 Alpha。
/// 注意：尚未在真机验证（仓库暂无 macOS 构建机），首次上机需要确认 HEIC/AVIF 解码与颜色顺序。
/// </remarks>
public sealed class MacImageIOCodec : ImageDecoder
{
    #region 属性
    /// <summary>显示名称</summary>
    public override String Name => "ImageIO (macOS)";

    /// <summary>支持的扩展名</summary>
    public override IReadOnlyList<String> Extensions { get; } = [".heic", ".heif", ".avif", ".jpg", ".jpeg", ".png", ".tif", ".tiff", ".gif", ".bmp", ".webp"];

    /// <summary>能力标志</summary>
    public override ImageCodecCapabilities Capabilities => ImageCodecCapabilities.Decode | ImageCodecCapabilities.Info;

    /// <summary>当前系统是否提供 ImageIO</summary>
    public static Boolean IsAvailable => Native.Instance != null;
    #endregion

    #region 识别
    /// <summary>识别本解码器能处理的容器</summary>
    /// <param name="data">待检测的图像数据</param>
    /// <param name="format">识别出的实际格式</param>
    /// <returns>可识别时返回 true</returns>
    public override Boolean TryDetectFormat(ReadOnlySpan<Byte> data, out String format)
    {
        format = null;
        if (data.Length < 12) return false;

        // ISO BMFF 家族：HEIC/AVIF
        if (data[4] == (Byte)'f' && data[5] == (Byte)'t' && data[6] == (Byte)'y' && data[7] == (Byte)'p')
        {
            var brand = System.Text.Encoding.ASCII.GetString(data.Slice(8, 4).ToArray());
            switch (brand)
            {
                case "avif":
                case "avis": format = "AVIF"; return true;
                case "heic":
                case "heix":
                case "hevc":
                case "hevx":
                case "heim":
                case "heis":
                case "mif1":
                case "msf1": format = "HEIC"; return true;
                default: return false;
            }
        }

        if (data[0] == 0xFF && data[1] == 0xD8 && data[2] == 0xFF) { format = "JPEG"; return true; }
        if (data[0] == 0x89 && data[1] == (Byte)'P' && data[2] == (Byte)'N' && data[3] == (Byte)'G') { format = "PNG"; return true; }
        if (data[0] == (Byte)'G' && data[1] == (Byte)'I' && data[2] == (Byte)'F') { format = "GIF"; return true; }
        if (data[0] == (Byte)'B' && data[1] == (Byte)'M') { format = "BMP"; return true; }
        if ((data[0] == (Byte)'I' && data[1] == (Byte)'I' && data[2] == 42) || (data[0] == (Byte)'M' && data[1] == (Byte)'M' && data[3] == 42)) { format = "TIFF"; return true; }
        if (data[0] == (Byte)'R' && data[1] == (Byte)'I' && data[2] == (Byte)'F' && data[3] == (Byte)'F' &&
            data[8] == (Byte)'W' && data[9] == (Byte)'E' && data[10] == (Byte)'B' && data[11] == (Byte)'P') { format = "WEBP"; return true; }

        return false;
    }
    #endregion

    #region 解码
    /// <summary>解码为图像帧</summary>
    /// <param name="data">图像数据</param>
    /// <param name="options">解码选项</param>
    /// <returns>图像帧</returns>
    public override ImageFrame Decode(ReadOnlyMemory<Byte> data, ImageDecodeOptions options = null)
    {
        if (data.IsEmpty) throw new ArgumentException("Image data is empty", nameof(data));

        var native = Native.Instance ?? throw new NotSupportedException("ImageIO is only available on macOS.");
        var frame = native.Decode(data.Span);
        var format = options?.Format ?? PixelFormat.Rgba32;

        return format == PixelFormat.Rgba32 ? frame : ImageProcessor.Convert(frame, format);
    }

    /// <summary>读取文件头信息</summary>
    /// <param name="data">图像数据</param>
    /// <param name="info">解析得到的文件头信息</param>
    /// <returns>解析成功时返回 true</returns>
    public override Boolean TryReadInfo(ReadOnlySpan<Byte> data, out ImageFileInfo info)
    {
        info = null;
        if (!TryDetectFormat(data, out var format)) return false;

        var native = Native.Instance;
        if (native == null) return false;

        try
        {
            var (width, height) = native.ReadSize(data);
            if (width <= 0 || height <= 0) return false;

            info = new ImageFileInfo(width, height, format);

            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }
    #endregion

    #region 原生绑定
    private sealed class Native
    {
        private const String ImageIO = "/System/Library/Frameworks/ImageIO.framework/ImageIO";
        private const String CoreGraphics = "/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics";
        private const String CoreFoundation = "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation";

        // kCGImageAlphaPremultipliedLast(1) | kCGBitmapByteOrderDefault(0)
        private const UInt32 BitmapInfoRgba = 1;

        private static readonly Object _lock = new();
        private static Boolean _probed;
        private static Native _instance;

        private readonly CFDataCreateFn _cfDataCreate;
        private readonly CFReleaseFn _cfRelease;
        private readonly CGImageSourceCreateWithDataFn _sourceCreateWithData;
        private readonly CGImageSourceCreateImageAtIndexFn _sourceCreateImage;
        private readonly CGImageGetWidthFn _getWidth;
        private readonly CGImageGetHeightFn _getHeight;
        private readonly CGColorSpaceCreateDeviceRGBFn _colorSpaceCreateRgb;
        private readonly CGColorSpaceReleaseFn _colorSpaceRelease;
        private readonly CGBitmapContextCreateFn _bitmapContextCreate;
        private readonly CGContextDrawImageFn _drawImage;
        private readonly CGBitmapContextGetDataFn _contextGetData;
        private readonly CGContextReleaseFn _contextRelease;
        private readonly CGImageReleaseFn _imageRelease;

        public static Native Instance
        {
            get
            {
                if (_probed) return _instance;
                lock (_lock)
                {
                    if (!_probed)
                    {
                        _instance = TryLoad();
                        _probed = true;
                    }
                }

                return _instance;
            }
        }

        private Native(IntPtr imageIo, IntPtr coreGraphics, IntPtr coreFoundation)
        {
            _cfDataCreate = Bind<CFDataCreateFn>(coreFoundation, "CFDataCreate");
            _cfRelease = Bind<CFReleaseFn>(coreFoundation, "CFRelease");
            _sourceCreateWithData = Bind<CGImageSourceCreateWithDataFn>(imageIo, "CGImageSourceCreateWithData");
            _sourceCreateImage = Bind<CGImageSourceCreateImageAtIndexFn>(imageIo, "CGImageSourceCreateImageAtIndex");
            _getWidth = Bind<CGImageGetWidthFn>(coreGraphics, "CGImageGetWidth");
            _getHeight = Bind<CGImageGetHeightFn>(coreGraphics, "CGImageGetHeight");
            _colorSpaceCreateRgb = Bind<CGColorSpaceCreateDeviceRGBFn>(coreGraphics, "CGColorSpaceCreateDeviceRGB");
            _colorSpaceRelease = Bind<CGColorSpaceReleaseFn>(coreGraphics, "CGColorSpaceRelease");
            _bitmapContextCreate = Bind<CGBitmapContextCreateFn>(coreGraphics, "CGBitmapContextCreate");
            _drawImage = Bind<CGContextDrawImageFn>(coreGraphics, "CGContextDrawImage");
            _contextGetData = Bind<CGBitmapContextGetDataFn>(coreGraphics, "CGBitmapContextGetData");
            _contextRelease = Bind<CGContextReleaseFn>(coreGraphics, "CGContextRelease");
            _imageRelease = Bind<CGImageReleaseFn>(coreGraphics, "CGImageRelease");
        }

        private static Native TryLoad()
        {
            if (!OperatingSystem.IsMacOS()) return null;

            foreach (var path in new[] { ImageIO, "/System/Library/Frameworks/ImageIO.framework/Versions/A/ImageIO", "ImageIO" })
            {
                if (!NativeLibrary.TryLoad(path, out var imageIo)) continue;
                if (!NativeLibrary.TryLoad(CoreGraphics, out var coreGraphics)) { NativeLibrary.Free(imageIo); continue; }
                if (!NativeLibrary.TryLoad(CoreFoundation, out var coreFoundation)) { NativeLibrary.Free(imageIo); NativeLibrary.Free(coreGraphics); continue; }

                try
                {
                    return new Native(imageIo, coreGraphics, coreFoundation);
                }
                catch (Exception)
                {
                    NativeLibrary.Free(imageIo);
                    NativeLibrary.Free(coreGraphics);
                    NativeLibrary.Free(coreFoundation);
                }
            }

            return null;
        }

        // 原生导出统一走 GetDelegateForFunctionPointer；委托类型随泛型实例化保留（NativeAOT 已验证），裁剪分析在此闭环
        [UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "委托类型随泛型实例化保留，NativeAOT 冒烟已验证")]
        [UnconditionalSuppressMessage("Trimming", "IL2111", Justification = "委托类型随泛型实例化保留，NativeAOT 冒烟已验证")]
        private static T Bind<T>(IntPtr address, String symbol) where T : Delegate
        {
            if (address == IntPtr.Zero) throw new EntryPointNotFoundException($"{symbol} not found");

            return Marshal.GetDelegateForFunctionPointer<T>(address);
        }

        public (Int32 Width, Int32 Height) ReadSize(ReadOnlySpan<Byte> data)
        {
            var image = CreateImage(data, out var cfData);
            try
            {
                return ((Int32)_getWidth(image), (Int32)_getHeight(image));
            }
            finally
            {
                _imageRelease(image);
                _cfRelease(cfData);
            }
        }

        public ImageFrame Decode(ReadOnlySpan<Byte> data)
        {
            var image = CreateImage(data, out var cfData);
            try
            {
                var width = (Int32)_getWidth(image);
                var height = (Int32)_getHeight(image);
                if (width <= 0 || height <= 0) throw new InvalidDataException("Image has no pixel");

                var stride = width * 4;
                var buffer = Marshal.AllocHGlobal(stride * height);
                var colorSpace = _colorSpaceCreateRgb();
                var context = _bitmapContextCreate(buffer, (UIntPtr)width, (UIntPtr)height, 8, (UIntPtr)stride, colorSpace, BitmapInfoRgba);
                try
                {
                    if (context == IntPtr.Zero) throw new InvalidOperationException("CGBitmapContextCreate failed");

                    _drawImage(context, new CGRect(0, 0, width, height), image);

                    var source = _contextGetData(context);
                    if (source == IntPtr.Zero) throw new InvalidDataException("CGBitmapContextGetData returned no buffer");

                    var frame = ImageFrame.Create(width, height, PixelFormat.Rgba32);
                    unsafe
                    {
                        for (var y = 0; y < height; y++)
                            new ReadOnlySpan<Byte>((void*)(source + y * stride), stride).CopyTo(frame.GetRowSpan(y));
                    }

                    Unpremultiply(frame);

                    return frame;
                }
                finally
                {
                    if (context != IntPtr.Zero) _contextRelease(context);
                    if (colorSpace != IntPtr.Zero) _colorSpaceRelease(colorSpace);
                    Marshal.FreeHGlobal(buffer);
                }
            }
            finally
            {
                _imageRelease(image);
                _cfRelease(cfData);
            }
        }

        private IntPtr CreateImage(ReadOnlySpan<Byte> data, out IntPtr cfData)
        {
            cfData = IntPtr.Zero;
            unsafe
            {
                fixed (Byte* pointer = data)
                {
                    cfData = _cfDataCreate(IntPtr.Zero, (IntPtr)pointer, (IntPtr)data.Length);
                    if (cfData == IntPtr.Zero) throw new InvalidOperationException("CFDataCreate failed");

                    var source = _sourceCreateWithData(cfData, IntPtr.Zero);
                    if (source == IntPtr.Zero)
                    {
                        _cfRelease(cfData);
                        cfData = IntPtr.Zero;
                        throw new InvalidDataException("ImageIO cannot read this data");
                    }

                    try
                    {
                        var image = _sourceCreateImage(source, UIntPtr.Zero, IntPtr.Zero);
                        if (image == IntPtr.Zero) throw new InvalidDataException("ImageIO cannot decode this image");

                        return image;
                    }
                    finally
                    {
                        _cfRelease(source);
                    }
                }
            }
        }

        /// <summary>CGBitmapContext 只支持预乘 Alpha，这里还原成直通 Alpha</summary>
        private static void Unpremultiply(ImageFrame frame)
        {
            var width = frame.Width;
            for (var y = 0; y < frame.Height; y++)
            {
                var row = frame.GetRowSpan(y);
                for (var x = 0; x < width; x++)
                {
                    var offset = x * 4;
                    Int32 alpha = row[offset + 3];
                    if (alpha is 0 or 255) continue;

                    row[offset] = (Byte)Math.Min(255, row[offset] * 255 / alpha);
                    row[offset + 1] = (Byte)Math.Min(255, row[offset + 1] * 255 / alpha);
                    row[offset + 2] = (Byte)Math.Min(255, row[offset + 2] * 255 / alpha);
                }
            }
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct CGPoint
        {
            public Double X;
            public Double Y;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct CGSize
        {
            public Double Width;
            public Double Height;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct CGRect
        {
            public CGPoint Origin;
            public CGSize Size;

            public CGRect(Double x, Double y, Double width, Double height)
            {
                Origin = new CGPoint { X = x, Y = y };
                Size = new CGSize { Width = width, Height = height };
            }
        }

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate IntPtr CFDataCreateFn(IntPtr allocator, IntPtr bytes, IntPtr length);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void CFReleaseFn(IntPtr cf);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate IntPtr CGImageSourceCreateWithDataFn(IntPtr data, IntPtr options);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate IntPtr CGImageSourceCreateImageAtIndexFn(IntPtr source, UIntPtr index, IntPtr options);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate UIntPtr CGImageGetWidthFn(IntPtr image);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate UIntPtr CGImageGetHeightFn(IntPtr image);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate IntPtr CGColorSpaceCreateDeviceRGBFn();
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void CGColorSpaceReleaseFn(IntPtr colorSpace);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate IntPtr CGBitmapContextCreateFn(IntPtr data, UIntPtr width, UIntPtr height, UIntPtr bitsPerComponent, UIntPtr bytesPerRow, IntPtr colorSpace, UInt32 bitmapInfo);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void CGContextDrawImageFn(IntPtr context, CGRect rect, IntPtr image);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate IntPtr CGBitmapContextGetDataFn(IntPtr context);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void CGContextReleaseFn(IntPtr context);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void CGImageReleaseFn(IntPtr image);
    }
    #endregion
}
#endif
