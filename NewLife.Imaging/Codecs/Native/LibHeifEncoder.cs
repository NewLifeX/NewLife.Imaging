#if NETCOREAPP3_0_OR_GREATER
using System.Buffers;
using System.Buffers.Binary;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.InteropServices;

using NewLife.Imaging.Processing;

namespace NewLife.Imaging.Codecs;

/// <summary>通过系统 libheif 编码 HEIC/HEIF 与 AVIF</summary>
/// <remarks>
/// 不随包携带原生库：运行时按 Linux（<c>libheif.so.1</c>）、macOS（<c>libheif.1.dylib</c>）、
/// Windows（<c>libheif.dll</c>）的顺序探测。HEIC 需要 x265 插件，AVIF 需要 AOM/SVT-AV1 插件；
/// 插件缺失时 <see cref="IsAvailable"/> 仍为 true，但编码会抛出带安装提示的 <see cref="NotSupportedException"/>。
/// 支持 8/10/12/16 位、灰度/RGB/RGBA、Alpha、4:2:0/4:4:4 色度、ICC/EXIF/XMP 元数据；grid 分块与缩略图不在本实现内。
/// </remarks>
public sealed class LibHeifEncoder : ImageEncoder
{
    private readonly Boolean _avif;

    /// <summary>创建 HEIC 或 AVIF 编码器</summary>
    /// <param name="avif">true 编码 AVIF，false 编码 HEIC</param>
    public LibHeifEncoder(Boolean avif = false) => _avif = avif;

    #region 属性
    /// <summary>显示名称</summary>
    public override String Name => _avif ? "libheif (AVIF)" : "libheif (HEIC)";

    /// <summary>支持的扩展名</summary>
    public override IReadOnlyList<String> Extensions => _avif ? [".avif"] : [".heic", ".heif"];

    /// <summary>能力标志</summary>
    public override ImageCodecCapabilities Capabilities => ImageCodecCapabilities.Encode;

    /// <summary>系统是否提供可用的 libheif</summary>
    public static Boolean IsAvailable => Native.Instance != null;

    /// <summary>已加载的 libheif 版本字符串；不可用时为空串</summary>
    public static String LibraryVersion => Native.Instance?.Version ?? "";
    #endregion

    #region 静态注册
    /// <summary>注册 HEIC 编码器，替换同扩展名的既有实现</summary>
    /// <param name="priority">优先级，数值越大越优先</param>
    /// <returns>注册后的编码器实例</returns>
    public static LibHeifEncoder RegisterHeic(Int32 priority = 10)
    {
        var encoder = new LibHeifEncoder();
        ImageCodecs.RegisterEncoder(encoder, priority, true);

        return encoder;
    }

    /// <summary>注册 AVIF 编码器，替换同扩展名的既有实现</summary>
    /// <param name="priority">优先级，数值越大越优先</param>
    /// <returns>注册后的编码器实例</returns>
    public static LibHeifEncoder RegisterAvif(Int32 priority = 10)
    {
        var encoder = new LibHeifEncoder(true);
        ImageCodecs.RegisterEncoder(encoder, priority, true);

        return encoder;
    }
    #endregion

    #region 编码
    /// <summary>将图像帧编码写入目标缓冲</summary>
    /// <param name="frame">图像帧</param>
    /// <param name="writer">目标写入器</param>
    /// <param name="options">编码选项</param>
    public override void Encode(ImageFrame frame, IBufferWriter<Byte> writer, ImageEncodeOptions options = null)
    {
        if (frame == null) throw new ArgumentNullException(nameof(frame));
        if (writer == null) throw new ArgumentNullException(nameof(writer));

        var native = Native.Instance ?? throw new NotSupportedException(
            "libheif is not available. Install libheif (Linux: apt install libheif1 with the libde265/x265 or aom plugins; macOS: brew install libheif).");

        var heic = options as HeicEncodeOptions;
        var quality = options?.Quality ?? 90;
        var bitDepth = heic?.BitDepth ?? 0;
        var chroma = heic?.ChromaFormat ?? HeicChromaFormat.Yuv420;
        var data = native.Encode(frame, _avif, quality, bitDepth, chroma, options?.Metadata);

        writer.Write(data);
    }
    #endregion

    #region 原生绑定
    private sealed class Native
    {
        private const Int32 ColorSpaceRgb = 1;
        private const Int32 ColorSpaceMonochrome = 2;
        private const Int32 ChromaMonochrome = 0;
        private const Int32 ChromaInterleavedRgb = 10;
        private const Int32 ChromaInterleavedRgba = 11;
        private const Int32 ChromaInterleavedRgb16Le = 14;
        private const Int32 ChromaInterleavedRgba16Le = 15;
        private const Int32 ChannelY = 0;
        private const Int32 ChannelInterleaved = 10;
        private const Int32 CompressionHevc = 1;
        private const Int32 CompressionAv1 = 4;

        private static readonly Object _lock = new();
        private static Boolean _probed;
        private static Native _instance;

        private readonly IntPtr _library;
        private readonly GetVersionFn _getVersion;
        private readonly ContextAllocFn _contextAlloc;
        private readonly ContextFreeFn _contextFree;
        private readonly GetEncoderFn _getEncoder;
        private readonly EncoderReleaseFn _encoderRelease;
        private readonly EncoderSetQualityFn _encoderSetQuality;
        private readonly EncoderSetLosslessFn _encoderSetLossless;
        private readonly EncoderSetParameterStringFn _encoderSetParameterString;
        private readonly ImageCreateFn _imageCreate;
        private readonly ImageAddPlaneFn _imageAddPlane;
        private readonly ImageGetPlaneFn _imageGetPlane;
        private readonly ImageReleaseFn _imageRelease;
        private readonly ImageSetColorProfileFn _imageSetColorProfile;
        private readonly EncodeImageFn _encodeImage;
        private readonly HandleReleaseFn _handleRelease;
        private readonly AddExifFn _addExif;
        private readonly AddXmpFn _addXmp;
        private readonly WriteToFileFn _writeToFile;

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
            _getEncoder = Bind<GetEncoderFn>(library, NativeLibrary.GetExport(handle, "heif_context_get_encoder_for_format"), "heif_context_get_encoder_for_format");
            _encoderRelease = Bind<EncoderReleaseFn>(library, NativeLibrary.GetExport(handle, "heif_encoder_release"), "heif_encoder_release");
            _encoderSetQuality = Bind<EncoderSetQualityFn>(library, NativeLibrary.GetExport(handle, "heif_encoder_set_lossy_quality"), "heif_encoder_set_lossy_quality");
            _encoderSetLossless = Bind<EncoderSetLosslessFn>(library, NativeLibrary.GetExport(handle, "heif_encoder_set_lossless"), "heif_encoder_set_lossless");
            _encoderSetParameterString = Bind<EncoderSetParameterStringFn>(library, NativeLibrary.GetExport(handle, "heif_encoder_set_parameter_string"), "heif_encoder_set_parameter_string");
            _imageCreate = Bind<ImageCreateFn>(library, NativeLibrary.GetExport(handle, "heif_image_create"), "heif_image_create");
            _imageAddPlane = Bind<ImageAddPlaneFn>(library, NativeLibrary.GetExport(handle, "heif_image_add_plane"), "heif_image_add_plane");
            _imageGetPlane = Bind<ImageGetPlaneFn>(library, NativeLibrary.GetExport(handle, "heif_image_get_plane"), "heif_image_get_plane");
            _imageRelease = Bind<ImageReleaseFn>(library, NativeLibrary.GetExport(handle, "heif_image_release"), "heif_image_release");
            _imageSetColorProfile = Bind<ImageSetColorProfileFn>(library, NativeLibrary.GetExport(handle, "heif_image_set_raw_color_profile"), "heif_image_set_raw_color_profile");
            _encodeImage = Bind<EncodeImageFn>(library, NativeLibrary.GetExport(handle, "heif_context_encode_image"), "heif_context_encode_image");
            _handleRelease = Bind<HandleReleaseFn>(library, NativeLibrary.GetExport(handle, "heif_image_handle_release"), "heif_image_handle_release");
            _addExif = Bind<AddExifFn>(library, NativeLibrary.GetExport(handle, "heif_context_add_exif_metadata"), "heif_context_add_exif_metadata");
            _addXmp = Bind<AddXmpFn>(library, NativeLibrary.GetExport(handle, "heif_context_add_XMP_metadata"), "heif_context_add_XMP_metadata");
            _writeToFile = Bind<WriteToFileFn>(library, NativeLibrary.GetExport(handle, "heif_context_write_to_file"), "heif_context_write_to_file");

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

        public Byte[] Encode(ImageFrame frame, Boolean avif, Int32 quality, Int32 requestedDepth, HeicChromaFormat chroma, ImageMetadata metadata)
        {
            var context = _contextAlloc();
            if (context == IntPtr.Zero) throw new InvalidOperationException("heif_context_alloc failed");

            var image = IntPtr.Zero;
            var encoder = IntPtr.Zero;
            var handle = IntPtr.Zero;
            String path = null;
            try
            {
                var format = avif ? CompressionAv1 : CompressionHevc;
                var error = _getEncoder(context, format, out encoder);
                if (error.Code != 0)
                    throw new NotSupportedException($"libheif has no {(avif ? "AVIF" : "HEIC")} encoder. Install the AOM/x265 plugin. {FormatError(error)}");

                error = _encoderSetQuality(encoder, Math.Clamp(quality, 0, 100));
                if (error.Code != 0) throw FormatError(error);

                if (quality >= 100) _ = _encoderSetLossless(encoder, 1);

                if (chroma != HeicChromaFormat.Monochrome)
                {
                    var value = chroma == HeicChromaFormat.Yuv444 ? "444" : "420";
                    _ = _encoderSetParameterString(encoder, "chroma", value);
                }

                var monochrome = chroma == HeicChromaFormat.Monochrome;
                var (depth, source) = Prepare(frame, requestedDepth, monochrome);
                var channels = monochrome ? 1 : source.Format switch
                {
                    PixelFormat.Rgba32 or PixelFormat.Bgra32 or PixelFormat.Rgba64 or PixelFormat.RgbaFloat32 => 4,
                    PixelFormat.Rgb24 or PixelFormat.Bgr24 or PixelFormat.Rgb48 or PixelFormat.RgbFloat32 => 3,
                    _ => 4,
                };

                var colorSpace = monochrome ? ColorSpaceMonochrome : ColorSpaceRgb;
                var chromaType = monochrome
                    ? ChromaMonochrome
                    : depth > 8
                        ? (channels == 4 ? ChromaInterleavedRgba16Le : ChromaInterleavedRgb16Le)
                        : (channels == 4 ? ChromaInterleavedRgba : ChromaInterleavedRgb);
                var channel = monochrome ? ChannelY : ChannelInterleaved;

                error = _imageCreate(source.Width, source.Height, colorSpace, chromaType, out image);
                if (error.Code != 0) throw FormatError(error);

                error = _imageAddPlane(image, channel, source.Width, source.Height, depth);
                if (error.Code != 0) throw FormatError(error);

                if (metadata?.IccProfile is { Length: > 0 } icc)
                {
                    unsafe
                    {
                        fixed (Byte* pointer = icc)
                        {
                            error = _imageSetColorProfile(image, "prof", (IntPtr)pointer, (UIntPtr)icc.Length);
                        }
                    }
                    if (error.Code != 0) throw FormatError(error);
                }

                FillPlane(image, channel, source, depth, monochrome);

                error = _encodeImage(context, image, encoder, IntPtr.Zero, out handle);
                if (error.Code != 0) throw FormatError(error);

                AddMetadata(context, handle, metadata);

                path = Path.Combine(Path.GetTempPath(), $"newlife-imaging-{Guid.NewGuid():N}{(avif ? ".avif" : ".heic")}");
                var pathPointer = Marshal.StringToCoTaskMemUTF8(path);
                try
                {
                    error = _writeToFile(context, pathPointer);
                }
                finally
                {
                    Marshal.FreeCoTaskMem(pathPointer);
                }
                if (error.Code != 0) throw FormatError(error);

                return File.ReadAllBytes(path);
            }
            finally
            {
                if (handle != IntPtr.Zero) _handleRelease(handle);
                if (image != IntPtr.Zero) _imageRelease(image);
                if (encoder != IntPtr.Zero) _encoderRelease(encoder);
                _contextFree(context);

                if (path != null)
                {
                    try { File.Delete(path); } catch { }
                }
            }
        }

        private static (Int32 Depth, ImageFrame Frame) Prepare(ImageFrame frame, Int32 requestedDepth, Boolean monochrome)
        {
            var isWide = frame.Format is PixelFormat.Gray16 or PixelFormat.Rgb48 or PixelFormat.Rgba64;
            var depth = requestedDepth switch
            {
                8 => 8,
                10 => 10,
                12 => 12,
                16 => 16,
                _ => isWide ? 10 : 8,
            };
            if (depth is not (8 or 10 or 12 or 16))
                throw new ArgumentOutOfRangeException(nameof(requestedDepth), requestedDepth, "BitDepth must be 0, 8, 10, 12 or 16.");

            if (monochrome)
            {
                var target = depth > 8 ? PixelFormat.Gray16 : PixelFormat.Gray8;
                return (depth, frame.Format == target ? frame : ImageProcessor.Convert(frame, target));
            }

            var alpha = frame.Format is PixelFormat.Rgba32 or PixelFormat.Bgra32 or PixelFormat.Rgba64 or PixelFormat.RgbaFloat32;
            var targetColor = depth > 8
                ? (alpha ? PixelFormat.Rgba64 : PixelFormat.Rgb48)
                : (alpha ? PixelFormat.Rgba32 : PixelFormat.Rgb24);

            return (depth, frame.Format == targetColor ? frame : ImageProcessor.Convert(frame, targetColor));
        }

        private void FillPlane(IntPtr image, Int32 channel, ImageFrame frame, Int32 depth, Boolean monochrome)
        {
            var plane = _imageGetPlane(image, channel, out var stride);
            if (plane == IntPtr.Zero || stride <= 0) throw new InvalidOperationException("libheif returned an empty plane");

            var width = frame.Width;
            var height = frame.Height;
            var channels = monochrome ? 1 : frame.Format switch
            {
                PixelFormat.Rgb24 or PixelFormat.Bgr24 => 3,
                _ => 4,
            };

            var rowBytes = width * channels * (depth > 8 ? 2 : 1);
            if (stride < rowBytes) throw new InvalidOperationException("libheif returned a plane stride smaller than the row size");

            if (depth <= 8)
            {
                for (var y = 0; y < height; y++)
                {
                    unsafe
                    {
                        fixed (Byte* source = frame.GetRowSpan(y))
                        {
                            Buffer.MemoryCopy(source, (void*)(plane + y * stride), rowBytes, rowBytes);
                        }
                    }
                }

                return;
            }

            var buffer = new Byte[rowBytes];
            for (var y = 0; y < height; y++)
            {
                var row = frame.GetRowSpan(y);
                for (var x = 0; x < width; x++)
                {
                    for (var c = 0; c < channels; c++)
                    {
                        var value = ReadSample(row, (x * channels + c) * (frame.Format is PixelFormat.Gray16 or PixelFormat.Rgb48 or PixelFormat.Rgba64 ? 2 : 1), frame.Format, depth);
                        BinaryPrimitives.WriteUInt16LittleEndian(buffer.AsSpan((x * channels + c) * 2, 2), value);
                    }
                }
                Marshal.Copy(buffer, 0, plane + y * stride, buffer.Length);
            }
        }

        private static UInt16 ReadSample(ReadOnlySpan<Byte> row, Int32 offset, PixelFormat format, Int32 depth)
        {
            if (format is PixelFormat.Gray16 or PixelFormat.Rgb48 or PixelFormat.Rgba64)
            {
                var sample = BinaryPrimitives.ReadUInt16LittleEndian(row.Slice(offset, 2));
                return depth >= 16 ? sample : (UInt16)(sample >> (16 - depth));
            }

            var value = row[offset];
            return depth <= 8 ? value : (UInt16)(value << (depth - 8));
        }

        private void AddMetadata(IntPtr context, IntPtr handle, ImageMetadata metadata)
        {
            if (metadata == null) return;

            if (metadata.ExifProfile != null)
            {
                var exif = metadata.ExifProfile.ToByteArray();
                if (exif.Length > 0)
                {
                    unsafe
                    {
                        fixed (Byte* pointer = exif)
                        {
                            var error = _addExif(context, handle, (IntPtr)pointer, exif.Length);
                            if (error.Code != 0) throw FormatError(error);
                        }
                    }
                }
            }

            if (metadata.XmpProfile != null)
            {
                var xmp = metadata.XmpProfile.ToByteArray();
                if (xmp.Length > 0)
                {
                    unsafe
                    {
                        fixed (Byte* pointer = xmp)
                        {
                            var error = _addXmp(context, handle, (IntPtr)pointer, xmp.Length);
                            if (error.Code != 0) throw FormatError(error);
                        }
                    }
                }
            }
        }

        private static Exception FormatError(HeifError error)
        {
            var message = error.Message == IntPtr.Zero ? "" : Marshal.PtrToStringAnsi(error.Message);

            return new InvalidDataException($"libheif failed (code {error.Code}/{error.Subcode}): {message}");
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
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate HeifError GetEncoderFn(IntPtr context, Int32 format, out IntPtr encoder);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void EncoderReleaseFn(IntPtr encoder);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate HeifError EncoderSetQualityFn(IntPtr encoder, Int32 quality);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate HeifError EncoderSetLosslessFn(IntPtr encoder, Int32 lossless);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl, CharSet = CharSet.Ansi)] private delegate HeifError EncoderSetParameterStringFn(IntPtr encoder, String name, String value);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate HeifError ImageCreateFn(Int32 width, Int32 height, Int32 colorSpace, Int32 chroma, out IntPtr image);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate HeifError ImageAddPlaneFn(IntPtr image, Int32 channel, Int32 width, Int32 height, Int32 bitDepth);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate IntPtr ImageGetPlaneFn(IntPtr image, Int32 channel, out Int32 stride);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void ImageReleaseFn(IntPtr image);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl, CharSet = CharSet.Ansi)] private delegate HeifError ImageSetColorProfileFn(IntPtr image, String profileType, IntPtr data, UIntPtr size);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate HeifError EncodeImageFn(IntPtr context, IntPtr image, IntPtr encoder, IntPtr options, out IntPtr handle);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void HandleReleaseFn(IntPtr handle);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate HeifError AddExifFn(IntPtr context, IntPtr handle, IntPtr data, Int32 size);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate HeifError AddXmpFn(IntPtr context, IntPtr handle, IntPtr data, Int32 size);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate HeifError WriteToFileFn(IntPtr context, IntPtr path);
    }
    #endregion
}
#endif
