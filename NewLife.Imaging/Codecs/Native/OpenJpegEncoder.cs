#if NETCOREAPP3_0_OR_GREATER
using System.Buffers;
using System.Buffers.Binary;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.InteropServices;

using NewLife.Imaging.Processing;

namespace NewLife.Imaging.Codecs;

/// <summary>通过系统 OpenJPEG 编码 JPEG 2000</summary>
/// <remarks>
/// 不随包携带原生库：运行时按 Linux（<c>libopenjp2.so.7</c>、<c>libopenjp2.so</c>）、macOS（<c>libopenjp2.dylib</c>）、
/// Windows（<c>openjp2.dll</c>、<c>libopenjp2.dll</c>）的顺序探测。支持 JP2 容器与裸 J2K 码流、灰度/RGB/RGBA/CMYK、
/// 8/16 位、5/3 无损与 9/7 有损小波；tiles 与 code-block 参数使用 OpenJPEG 默认值。
/// </remarks>
public sealed class OpenJpegEncoder : ImageEncoder
{
    #region 属性
    /// <summary>显示名称</summary>
    public override String Name => "OpenJPEG (JPEG 2000)";

    /// <summary>支持的扩展名</summary>
    public override IReadOnlyList<String> Extensions { get; } = [".jp2", ".j2k", ".jpf", ".j2c"];

    /// <summary>能力标志</summary>
    public override ImageCodecCapabilities Capabilities => ImageCodecCapabilities.Encode;

    /// <summary>系统是否提供可用的 OpenJPEG</summary>
    public static Boolean IsAvailable => Native.Instance != null;

    /// <summary>已加载的 OpenJPEG 版本字符串；不可用时为空串</summary>
    public static String LibraryVersion => Native.Instance?.Version ?? "";
    #endregion

    #region 静态注册
    /// <summary>注册编码器，替换同扩展名的既有实现</summary>
    /// <param name="priority">优先级，数值越大越优先</param>
    /// <returns>注册后的编码器实例</returns>
    public static OpenJpegEncoder Register(Int32 priority = 10)
    {
        var encoder = new OpenJpegEncoder();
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
            "OpenJPEG is not available. Install OpenJPEG (Linux: apt install libopenjp2-7; macOS: brew install openjpeg; Windows: ship openjp2.dll next to the app).");

        var jpeg2000 = options as Jpeg2000EncodeOptions;
        var data = native.Encode(frame, jpeg2000);

        writer.Write(data);
    }
    #endregion

    #region 原生绑定
    private sealed class Native
    {
        private const Int32 CodecJ2k = 0;
        private const Int32 CodecJp2 = 2;
        private const Int32 ColorSpaceGray = 1;
        private const Int32 ColorSpaceSrgb = 2;

        private const Int32 ComponentParameterSize = 36;
        private const Int32 EncoderParameterSize = 32768;

        // OpenJPEG 2.x 64 位 opj_cparameters_t 的字段偏移；使用前用默认值校验布局
        private const Int32 OffsetDistoAlloc = 20;
        private const Int32 OffsetNumLayers = 4796;
        private const Int32 OffsetRates = 4800;
        private const Int32 OffsetNumResolution = 5600;
        private const Int32 OffsetBlockWidth = 5604;
        private const Int32 OffsetBlockHeight = 5608;
        private const Int32 OffsetMode = 5612;
        private const Int32 OffsetIrreversible = 5616;

        private static readonly Object _lock = new();
        private static Boolean _probed;
        private static Native _instance;

        private readonly IntPtr _library;
        private readonly CreateCompressFn _createCompress;
        private readonly DestroyCodecFn _destroyCodec;
        private readonly SetDefaultParametersFn _setDefaultParameters;
        private readonly SetupEncoderFn _setupEncoder;
        private readonly StartCompressFn _startCompress;
        private readonly EncodeFn _encode;
        private readonly EndCompressFn _endCompress;
        private readonly ImageCreateFn _imageCreate;
        private readonly ImageDestroyFn _imageDestroy;
        private readonly StreamCreateFileFn _streamCreateFile;
        private readonly StreamDestroyFn _streamDestroy;
        private readonly VersionFn _version;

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
            _createCompress = Bind<CreateCompressFn>(library, NativeLibrary.GetExport(handle, "opj_create_compress"), "opj_create_compress");
            _destroyCodec = Bind<DestroyCodecFn>(library, NativeLibrary.GetExport(handle, "opj_destroy_codec"), "opj_destroy_codec");
            _setDefaultParameters = Bind<SetDefaultParametersFn>(library, NativeLibrary.GetExport(handle, "opj_set_default_encoder_parameters"), "opj_set_default_encoder_parameters");
            _setupEncoder = Bind<SetupEncoderFn>(library, NativeLibrary.GetExport(handle, "opj_setup_encoder"), "opj_setup_encoder");
            _startCompress = Bind<StartCompressFn>(library, NativeLibrary.GetExport(handle, "opj_start_compress"), "opj_start_compress");
            _encode = Bind<EncodeFn>(library, NativeLibrary.GetExport(handle, "opj_encode"), "opj_encode");
            _endCompress = Bind<EndCompressFn>(library, NativeLibrary.GetExport(handle, "opj_end_compress"), "opj_end_compress");
            _imageCreate = Bind<ImageCreateFn>(library, NativeLibrary.GetExport(handle, "opj_image_create"), "opj_image_create");
            _imageDestroy = Bind<ImageDestroyFn>(library, NativeLibrary.GetExport(handle, "opj_image_destroy"), "opj_image_destroy");
            _streamCreateFile = Bind<StreamCreateFileFn>(library, NativeLibrary.GetExport(handle, "opj_stream_create_default_file_stream"), "opj_stream_create_default_file_stream");
            _streamDestroy = Bind<StreamDestroyFn>(library, NativeLibrary.GetExport(handle, "opj_stream_destroy"), "opj_stream_destroy");
            _version = Bind<VersionFn>(library, NativeLibrary.GetExport(handle, "opj_version"), "opj_version");

            var versionPtr = _version();
            Version = versionPtr == IntPtr.Zero ? "" : Marshal.PtrToStringAnsi(versionPtr) ?? "";
        }

        private static Native TryLoad()
        {
            foreach (var name in new[] { "libopenjp2.so.7", "libopenjp2.so", "libopenjp2.dylib", "openjp2.dll", "libopenjp2.dll" })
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

        public Byte[] Encode(ImageFrame frame, Jpeg2000EncodeOptions options)
        {
            options ??= new Jpeg2000EncodeOptions();
            var (source, channels, bits, colorSpace, alpha) = Prepare(frame);
            var width = source.Width;
            var height = source.Height;

            var parameters = IntPtr.Zero;
            var image = IntPtr.Zero;
            var codec = IntPtr.Zero;
            var stream = IntPtr.Zero;
            String path = null;
            try
            {
                var components = Marshal.AllocHGlobal(channels * ComponentParameterSize);
                try
                {
                    for (var i = 0; i < channels; i++)
                    {
                        var offset = i * ComponentParameterSize;
                        Marshal.WriteInt32(components, offset + 0, 1);
                        Marshal.WriteInt32(components, offset + 4, 1);
                        Marshal.WriteInt32(components, offset + 8, width);
                        Marshal.WriteInt32(components, offset + 12, height);
                        Marshal.WriteInt32(components, offset + 16, 0);
                        Marshal.WriteInt32(components, offset + 20, 0);
                        Marshal.WriteInt32(components, offset + 24, bits);
                        Marshal.WriteInt32(components, offset + 28, bits);
                        Marshal.WriteInt32(components, offset + 32, 0);
                    }

                    image = _imageCreate((UInt32)channels, components, colorSpace);
                }
                finally
                {
                    Marshal.FreeHGlobal(components);
                }
                if (image == IntPtr.Zero) throw new InvalidOperationException("opj_image_create failed");

                Marshal.WriteInt32(image, 0, 0);
                Marshal.WriteInt32(image, 4, 0);
                Marshal.WriteInt32(image, 8, width);
                Marshal.WriteInt32(image, 12, height);

                FillComponents(image, source, channels, bits, alpha);

                parameters = Marshal.AllocHGlobal(EncoderParameterSize);
                for (var i = 0; i < EncoderParameterSize; i += 4) Marshal.WriteInt32(parameters, i, 0);
                if (_setDefaultParameters(parameters) == 0) throw new InvalidOperationException("opj_set_default_encoder_parameters failed");

                Configure(parameters, options, width, height);

                codec = _createCompress(options.UseContainer ? CodecJp2 : CodecJ2k);
                if (codec == IntPtr.Zero) throw new InvalidOperationException("opj_create_compress failed");
                if (_setupEncoder(codec, parameters, image) == 0) throw new InvalidOperationException("opj_setup_encoder failed");

                path = Path.Combine(Path.GetTempPath(), $"newlife-imaging-{Guid.NewGuid():N}{(options.UseContainer ? ".jp2" : ".j2k")}");
                var pathPointer = Marshal.StringToCoTaskMemUTF8(path);
                try
                {
                    stream = _streamCreateFile(pathPointer, 0);
                }
                finally
                {
                    Marshal.FreeCoTaskMem(pathPointer);
                }
                if (stream == IntPtr.Zero) throw new InvalidOperationException("opj_stream_create_default_file_stream failed");

                if (_startCompress(codec, image, stream) == 0) throw new InvalidDataException("opj_start_compress failed");
                if (_encode(codec, stream) == 0) throw new InvalidDataException("opj_encode failed");
                if (_endCompress(codec, stream) == 0) throw new InvalidDataException("opj_end_compress failed");

                // 文件流必须关闭后才能读到完整内容
                _streamDestroy(stream);
                stream = IntPtr.Zero;

                return File.ReadAllBytes(path);
            }
            finally
            {
                if (stream != IntPtr.Zero) _streamDestroy(stream);
                if (codec != IntPtr.Zero) _destroyCodec(codec);
                if (image != IntPtr.Zero) _imageDestroy(image);
                if (parameters != IntPtr.Zero) Marshal.FreeHGlobal(parameters);

                if (path != null)
                {
                    try { File.Delete(path); } catch { }
                }
            }
        }

        private static void Configure(IntPtr parameters, Jpeg2000EncodeOptions options, Int32 width, Int32 height)
        {
            var numResolution = Math.Clamp(options.NumResolution, 1, 32);
            var maxResolution = 1;
            var minimum = Math.Min(width, height);
            while (maxResolution < 32 && (1L << maxResolution) <= minimum) maxResolution++;
            if (numResolution > maxResolution - 1) numResolution = Math.Max(1, maxResolution - 1);

            var lossless = options.Lossless;

            if (lossless && numResolution == 6) return;
            if (IntPtr.Size != 8) throw new NotSupportedException("JPEG 2000 encoding with a non-default resolution requires the 64-bit OpenJPEG layout.");

            var defaults = Marshal.ReadInt32(parameters, OffsetNumResolution);
            var blockWidth = Marshal.ReadInt32(parameters, OffsetBlockWidth);
            var blockHeight = Marshal.ReadInt32(parameters, OffsetBlockHeight);
            var mode = Marshal.ReadInt32(parameters, OffsetMode);
            var layers = Marshal.ReadInt32(parameters, OffsetNumLayers);
            var irreversible = Marshal.ReadInt32(parameters, OffsetIrreversible);
            if (defaults is < 1 or > 32 || blockWidth != 64 || blockHeight != 64 || mode != 0 || layers != 0 || irreversible != 0)
                throw new NotSupportedException("The loaded OpenJPEG build uses an unsupported encoder parameter layout.");

            Marshal.WriteInt32(parameters, OffsetNumResolution, numResolution);
            if (lossless) return;

            var ratio = options.CompressionRatio;
            if (ratio < 1) ratio = 1;

            Marshal.WriteInt32(parameters, OffsetNumLayers, 1);
            Marshal.WriteInt32(parameters, OffsetDistoAlloc, 1);
            Marshal.WriteInt32(parameters, OffsetIrreversible, 1);
            Marshal.WriteInt32(parameters, OffsetRates, BitConverter.SingleToInt32Bits(ratio));
        }

        private static (ImageFrame Frame, Int32 Channels, Int32 Bits, Int32 ColorSpace, Boolean Alpha) Prepare(ImageFrame frame)
        {
            switch (frame.Format)
            {
                case PixelFormat.Gray8:
                    return (frame, 1, 8, ColorSpaceGray, false);
                case PixelFormat.Gray16:
                    return (frame, 1, 16, ColorSpaceGray, false);
                case PixelFormat.Rgb24:
                    return (frame, 3, 8, ColorSpaceSrgb, false);
                case PixelFormat.Rgba32:
                    return (frame, 4, 8, ColorSpaceSrgb, true);
                case PixelFormat.Rgb48:
                    return (frame, 3, 16, ColorSpaceSrgb, false);
                case PixelFormat.Rgba64:
                    return (frame, 4, 16, ColorSpaceSrgb, true);
                case PixelFormat.Bgr24:
                    return (ImageProcessor.Convert(frame, PixelFormat.Rgb24), 3, 8, ColorSpaceSrgb, false);
                case PixelFormat.Bgra32:
                    return (ImageProcessor.Convert(frame, PixelFormat.Rgba32), 4, 8, ColorSpaceSrgb, true);
                case PixelFormat.RgbFloat32:
                    return (ImageProcessor.Convert(frame, PixelFormat.Rgb48), 3, 16, ColorSpaceSrgb, false);
                case PixelFormat.RgbaFloat32:
                    return (ImageProcessor.Convert(frame, PixelFormat.Rgba64), 4, 16, ColorSpaceSrgb, true);
                case PixelFormat.GrayFloat32:
                    return (ImageProcessor.Convert(frame, PixelFormat.Gray16), 1, 16, ColorSpaceGray, false);
                default:
                    return (ImageProcessor.Convert(frame, PixelFormat.Rgba32), 4, 8, ColorSpaceSrgb, true);
            }
        }

        private static void FillComponents(IntPtr image, ImageFrame frame, Int32 channels, Int32 bits, Boolean alpha)
        {
            var width = frame.Width;
            var height = frame.Height;
            var count = width * height;
            var components = Marshal.ReadIntPtr(image, 24);
            if (components == IntPtr.Zero) throw new InvalidDataException("opj_image has no component");

            for (var c = 0; c < channels; c++)
            {
                var component = components + c * 64;
                var pointer = Marshal.ReadIntPtr(component, 48);
                if (pointer == IntPtr.Zero) throw new InvalidDataException("opj_image component has no data");

                unsafe
                {
                    var destination = new Span<Int32>((void*)pointer, count);
                    for (var y = 0; y < height; y++)
                    {
                        var row = frame.GetRowSpan(y);
                        var index = y * width;
                        for (var x = 0; x < width; x++)
                        {
                            var offset = x * channels + c;
                            destination[index + x] = bits > 8
                                ? BinaryPrimitives.ReadUInt16LittleEndian(row.Slice(offset * 2, 2))
                                : row[offset];
                        }
                    }
                }
            }

            if (alpha && channels >= 4) Marshal.WriteInt32(components + 3 * 64, 56, 1);
        }

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate IntPtr CreateCompressFn(Int32 format);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void DestroyCodecFn(IntPtr codec);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate Int32 SetDefaultParametersFn(IntPtr parameters);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate Int32 SetupEncoderFn(IntPtr codec, IntPtr parameters, IntPtr image);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate Int32 StartCompressFn(IntPtr codec, IntPtr image, IntPtr stream);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate Int32 EncodeFn(IntPtr codec, IntPtr stream);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate Int32 EndCompressFn(IntPtr codec, IntPtr stream);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate IntPtr ImageCreateFn(UInt32 components, IntPtr parameters, Int32 colorSpace);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void ImageDestroyFn(IntPtr image);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate IntPtr StreamCreateFileFn(IntPtr path, Int32 isInput);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void StreamDestroyFn(IntPtr stream);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate IntPtr VersionFn();
    }
    #endregion
}
#endif
