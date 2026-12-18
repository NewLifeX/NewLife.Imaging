#if NETCOREAPP3_0_OR_GREATER
using System.Buffers;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.InteropServices;
using System.Text;
using NewLife.Imaging.Codecs;
using NewLife.Imaging.Codecs.Heif;
using NewLife.Imaging.Processing;

namespace NewLife.Imaging.Codecs;

/// <summary>通过系统 libheif 解码 HEIC/HEIF 与 AVIF</summary>
/// <remarks>
/// 不随包携带原生库：运行时按 Linux（<c>libheif.so.1</c>）、macOS（<c>libheif.1.dylib</c>）、
/// Windows（<c>libheif.dll</c>）的顺序探测，找不到时 <see cref="IsAvailable"/> 为 false，解码抛出带安装提示的
/// <see cref="NotSupportedException"/>。像素统一按 RGBA8 取出，Alpha 由 libheif 填充。
/// </remarks>
public class LibHeifCodec : ImageDecoder
{
    #region 属性
    /// <summary>显示名称</summary>
    public override String Name => "libheif (HEIC/AVIF)";

    /// <summary>支持的扩展名</summary>
    public override IReadOnlyList<String> Extensions { get; } = [".heic", ".heif", ".avif"];

    /// <inheritdoc />
    public override String MediaType => null;

    /// <summary>能力标志</summary>
    public override ImageCodecCapabilities Capabilities =>
        ImageCodecCapabilities.Decode | ImageCodecCapabilities.Info;

    /// <summary>系统是否提供可用的 libheif</summary>
    public static Boolean IsAvailable => Native.Instance != null;

    /// <summary>已加载的 libheif 版本字符串；不可用时为空串</summary>
    public static String LibraryVersion => Native.Instance?.Version ?? "";
    #endregion

    #region 静态注册
    /// <summary>把解码器注册到全局编解码器表，替换同名扩展的既有实现</summary>
    /// <returns>注册后的解码器实例</returns>
    public static LibHeifCodec Register()
    {
        var decoder = new LibHeifCodec();
        ImageCodecs.RegisterDecoder(decoder, 10, true);

        return decoder;
    }
    #endregion

    #region 识别
    /// <summary>识别 HEIC/HEIF/AVIF 容器</summary>
    /// <param name="data">待检测的图像数据</param>
    /// <param name="format">识别出的实际格式</param>
    /// <returns>可识别时返回 true</returns>
    public override Boolean TryDetectFormat(ReadOnlySpan<Byte> data, out String format) =>
        HeifImageSignature.TryDetect(data, out format);
    #endregion

    #region 解码
    /// <summary>解码为图像帧</summary>
    /// <param name="data">图像数据</param>
    /// <param name="options">解码选项</param>
    /// <returns>图像帧</returns>
    public override ImageFrame Decode(ReadOnlyMemory<Byte> data, ImageDecodeOptions options = null)
    {
        if (data.IsEmpty) throw new ArgumentException("Image data is empty", nameof(data));

        var native = Native.Instance ?? throw new NotSupportedException(
            "libheif is not available. Install libheif (Linux: apt install libheif1 with the libde265/x265 or aom plugins; macOS: brew install libheif).");

        var frame = native.Decode(data.Span);
        var format = options?.Format ?? PixelFormat.Rgba32;

        return format == PixelFormat.Rgba32 ? frame : ImageProcessor.Convert(frame, format);
    }

    /// <summary>从流预读图片头信息，不解码图像或加载像素载荷</summary>
    /// <param name="stream">只读图片流</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>可识别时返回模型信息，数据不足或系统容器元数据不在头部时为空</returns>
    public override async Task<ImageFileInfo> ReadInfoAsync(Stream stream, CancellationToken cancellationToken = default)
    {
        if (stream == null) throw new ArgumentNullException(nameof(stream));

        var buffer = ArrayPool<Byte>.Shared.Rent(ImageFile.DefaultPrefixLength);
        try
        {
            var read = 0;
            while (read < 1024)
            {
                var count = await stream.ReadAsync(buffer, read, 1024 - read, cancellationToken).ConfigureAwait(false);
                if (count <= 0) break;
                if (count > ImageFile.DefaultPrefixLength - read) throw new InvalidDataException("The stream returned more bytes than requested.");

                read += count;
            }

            return TryReadInfo(buffer.AsSpan(0, read), out var info) ? info : null;
        }
        finally
        {
            ArrayPool<Byte>.Shared.Return(buffer);
        }
    }

    /// <summary>读取文件头信息</summary>
    /// <param name="data">图像数据</param>
    /// <param name="info">解析得到的文件头信息</param>
    /// <returns>解析成功时返回 true</returns>
    public override Boolean TryReadInfo(ReadOnlySpan<Byte> data, out ImageFileInfo info)
    {
        info = null;
        if (data.Length < 12 || !TryDetectFormat(data, out var format)) return false;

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
        private const Int32 ColorSpaceRgb = 1;
        private const Int32 ChromaInterleavedRgba = 11;
        private const Int32 ChannelInterleaved = 10;

        private static readonly Object _lock = new();
        private static Boolean _probed;
        private static Native _instance;

        private readonly IntPtr _library;
        private readonly GetVersionFn _getVersion;
        private readonly ContextAllocFn _contextAlloc;
        private readonly ContextFreeFn _contextFree;
        private readonly ReadFromMemoryFn _readFromMemory;
        private readonly GetPrimaryHandleFn _getPrimaryHandle;
        private readonly HandleGetWidthFn _getWidth;
        private readonly HandleGetHeightFn _getHeight;
        private readonly HandleReleaseFn _handleRelease;
        private readonly DecodeImageFn _decodeImage;
        private readonly ImageGetPlaneFn _getPlane;
        private readonly ImageReleaseFn _imageRelease;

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

        public String Version { get; }

        private Native(String library, IntPtr handle)
        {
            _library = handle;
            _getVersion = Bind<GetVersionFn>(library, NativeLibrary.GetExport(handle, "heif_get_version"), "heif_get_version");
            _contextAlloc = Bind<ContextAllocFn>(library, NativeLibrary.GetExport(handle, "heif_context_alloc"), "heif_context_alloc");
            _contextFree = Bind<ContextFreeFn>(library, NativeLibrary.GetExport(handle, "heif_context_free"), "heif_context_free");
            _readFromMemory = Bind<ReadFromMemoryFn>(library, NativeLibrary.GetExport(handle, "heif_context_read_from_memory_without_copy"), "heif_context_read_from_memory_without_copy");
            _getPrimaryHandle = Bind<GetPrimaryHandleFn>(library, NativeLibrary.GetExport(handle, "heif_context_get_primary_image_handle"), "heif_context_get_primary_image_handle");
            _getWidth = Bind<HandleGetWidthFn>(library, NativeLibrary.GetExport(handle, "heif_image_handle_get_width"), "heif_image_handle_get_width");
            _getHeight = Bind<HandleGetHeightFn>(library, NativeLibrary.GetExport(handle, "heif_image_handle_get_height"), "heif_image_handle_get_height");
            _handleRelease = Bind<HandleReleaseFn>(library, NativeLibrary.GetExport(handle, "heif_image_handle_release"), "heif_image_handle_release");
            _decodeImage = Bind<DecodeImageFn>(library, NativeLibrary.GetExport(handle, "heif_decode_image"), "heif_decode_image");
            _getPlane = Bind<ImageGetPlaneFn>(library, NativeLibrary.GetExport(handle, "heif_image_get_plane_readonly"), "heif_image_get_plane_readonly");
            _imageRelease = Bind<ImageReleaseFn>(library, NativeLibrary.GetExport(handle, "heif_image_release"), "heif_image_release");

            var versionPtr = _getVersion();
            Version = versionPtr == IntPtr.Zero ? "" : Marshal.PtrToStringAnsi(versionPtr) ?? "";
        }

        private static Native TryLoad()
        {
            foreach (var name in new[] { "libheif.so.1", "libheif.so", "libheif.1.dylib", "libheif.dylib", "libheif.dll", "heif.dll" })
            {
                if (!NativeLibrary.TryLoad(name, out var handle)) continue;

                try
                {
                    return new Native(name, handle);
                }
                catch (Exception)
                {
                    NativeLibrary.Free(handle);
                }
            }

            return null;
        }

        // 原生导出统一走 GetDelegateForFunctionPointer；委托类型随泛型实例化保留（NativeAOT 已验证），裁剪分析在此闭环
        [UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "委托类型随泛型实例化保留，NativeAOT 冒烟已验证")]
        [UnconditionalSuppressMessage("Trimming", "IL2111", Justification = "委托类型随泛型实例化保留，NativeAOT 冒烟已验证")]
        private static T Bind<T>(String library, IntPtr address, String symbol) where T : Delegate
        {
            if (address == IntPtr.Zero) throw new EntryPointNotFoundException($"{symbol} not found in {library}");

            return Marshal.GetDelegateForFunctionPointer<T>(address);
        }

        public (Int32 Width, Int32 Height) ReadSize(ReadOnlySpan<Byte> data)
        {
            var context = _contextAlloc();
            if (context == IntPtr.Zero) throw new InvalidOperationException("heif_context_alloc failed");

            try
            {
                ReadContext(context, data);
                var error = _getPrimaryHandle(context, out var handle);
                if (error.Code != 0) throw Error("heif_context_get_primary_image_handle", error);

                try
                {
                    return (_getWidth(handle), _getHeight(handle));
                }
                finally
                {
                    _handleRelease(handle);
                }
            }
            finally
            {
                _contextFree(context);
            }
        }

        public ImageFrame Decode(ReadOnlySpan<Byte> data)
        {
            var context = _contextAlloc();
            if (context == IntPtr.Zero) throw new InvalidOperationException("heif_context_alloc failed");

            try
            {
                ReadContext(context, data);
                var error = _getPrimaryHandle(context, out var handle);
                if (error.Code != 0) throw Error("heif_context_get_primary_image_handle", error);

                try
                {
                    var width = _getWidth(handle);
                    var height = _getHeight(handle);
                    if (width <= 0 || height <= 0) throw new InvalidDataException("Image has no pixel");

                    error = _decodeImage(handle, out var image, ColorSpaceRgb, ChromaInterleavedRgba, IntPtr.Zero);
                    if (error.Code != 0) throw Error("heif_decode_image", error);

                    try
                    {
                        var plane = _getPlane(image, ChannelInterleaved, out var stride);
                        if (plane == IntPtr.Zero || stride < width * 4) throw new InvalidDataException("libheif returned an empty plane");

                        var frame = ImageFrame.Create(width, height, PixelFormat.Rgba32);
                        unsafe
                        {
                            for (var y = 0; y < height; y++)
                            {
                                var source = new ReadOnlySpan<Byte>((void*)(plane + y * stride), width * 4);
                                source.CopyTo(frame.GetRowSpan(y));
                            }
                        }

                        return frame;
                    }
                    finally
                    {
                        _imageRelease(image);
                    }
                }
                finally
                {
                    _handleRelease(handle);
                }
            }
            finally
            {
                _contextFree(context);
            }
        }

        private void ReadContext(IntPtr context, ReadOnlySpan<Byte> data)
        {
            unsafe
            {
                fixed (Byte* pointer = data)
                {
                    var error = _readFromMemory(context, (IntPtr)pointer, (UIntPtr)data.Length, IntPtr.Zero);
                    if (error.Code != 0) throw Error("heif_context_read_from_memory_without_copy", error);
                }
            }
        }

        private static InvalidDataException Error(String operation, HeifError error)
        {
            var message = error.Message == IntPtr.Zero ? "" : Marshal.PtrToStringAnsi(error.Message);

            return new InvalidDataException($"libheif {operation} failed (code {error.Code}/{error.Subcode}): {message}");
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct HeifError
        {
            public Int32 Code;
            public Int32 Subcode;
            public IntPtr Message;
        }

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate IntPtr GetVersionFn();
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate IntPtr ContextAllocFn();
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void ContextFreeFn(IntPtr context);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate HeifError ReadFromMemoryFn(IntPtr context, IntPtr data, UIntPtr size, IntPtr options);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate HeifError GetPrimaryHandleFn(IntPtr context, out IntPtr handle);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate Int32 HandleGetWidthFn(IntPtr handle);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate Int32 HandleGetHeightFn(IntPtr handle);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void HandleReleaseFn(IntPtr handle);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate HeifError DecodeImageFn(IntPtr handle, out IntPtr image, Int32 colorSpace, Int32 chroma, IntPtr options);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate IntPtr ImageGetPlaneFn(IntPtr image, Int32 channel, out Int32 stride);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void ImageReleaseFn(IntPtr image);
    }
    #endregion
}
#endif
