#if NETCOREAPP3_0_OR_GREATER
using System.Buffers;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.InteropServices;

using NewLife.Imaging.Processing;

namespace NewLife.Imaging.Codecs;

/// <summary>通过系统 OpenJPEG 解码 JPEG 2000</summary>
/// <remarks>
/// 不随包携带原生库：运行时按 Linux（<c>libopenjp2.so.7</c>、<c>libopenjp2.so</c>）、macOS（<c>libopenjp2.dylib</c>）、
/// Windows（<c>openjp2.dll</c>、<c>libopenjp2.dll</c>）的顺序探测，找不到时 <see cref="IsAvailable"/> 为 false，
/// 解码抛出带安装提示的 <see cref="NotSupportedException"/>。支持 JP2 容器与裸 J2K 码流，输出 RGB/RGBA 或灰度；
/// YCbCr（SYCC/EYCC）色彩空间不做转换，直接报不支持。仅解码，不做编码。
/// </remarks>
public sealed class OpenJpegDecoder : ImageDecoder
{
    #region 属性
    /// <summary>显示名称</summary>
    public override String Name => "OpenJPEG (JPEG 2000)";

    /// <summary>支持的扩展名</summary>
    public override IReadOnlyList<String> Extensions { get; } = [".jp2", ".j2k", ".jpf", ".j2c"];

    /// <summary>能力标志</summary>
    public override ImageCodecCapabilities Capabilities =>
        ImageCodecCapabilities.Decode | ImageCodecCapabilities.Info;

    /// <summary>系统是否提供可用的 OpenJPEG</summary>
    public static Boolean IsAvailable => Native.Instance != null;

    /// <summary>已加载的 OpenJPEG 版本字符串；不可用时为空串</summary>
    public static String LibraryVersion => Native.Instance?.Version ?? "";
    #endregion

    #region 静态注册
    /// <summary>把解码器注册到全局编解码器表，替换同名扩展的既有实现</summary>
    /// <returns>注册后的解码器实例</returns>
    public static OpenJpegDecoder Register()
    {
        var decoder = new OpenJpegDecoder();
        ImageCodecs.RegisterDecoder(decoder, 10, true);

        return decoder;
    }
    #endregion

    #region 识别
    /// <summary>识别 JP2 容器或裸 J2K 码流</summary>
    /// <param name="data">待检测的图像数据</param>
    /// <param name="format">识别出的实际格式</param>
    /// <returns>可识别时返回 true</returns>
    public override Boolean TryDetectFormat(ReadOnlySpan<Byte> data, out String format)
    {
        format = null;
        if (data.Length >= 12 &&
            data[0] == 0 && data[1] == 0 && data[2] == 0 && data[3] == 0x0C &&
            data[4] == (Byte)'j' && data[5] == (Byte)'P' && data[6] == (Byte)' ' && data[7] == (Byte)' ' &&
            data[8] == 0x0D && data[9] == 0x0A && data[10] == 0x87 && data[11] == 0x0A)
        {
            format = "JP2";
            return true;
        }

        if (data.Length >= 4 && data[0] == 0xFF && data[1] == 0x4F && data[2] == 0xFF && data[3] == 0x51)
        {
            format = "J2K";
            return true;
        }

        return false;
    }
    #endregion

    #region 结构校验
    /// <summary>校验 JP2/J2K 结构，避免把无效数据交给原生库后长时间空转</summary>
    /// <param name="data">图像数据</param>
    /// <exception cref="InvalidDataException">结构不完整或不是 JPEG 2000</exception>
    private static void Validate(ReadOnlySpan<Byte> data)
    {
        if (data.Length >= 12 && data[0] == 0 && data[1] == 0 && data[2] == 0 && data[3] == 0x0C &&
            data[4] == (Byte)'j' && data[5] == (Byte)'P' && data[6] == (Byte)' ' && data[7] == (Byte)' ')
        {
            ValidateJp2(data);

            return;
        }

        // 裸码流必须是 SOC + SIZ 开头
        if (data.Length < 16 || data[0] != 0xFF || data[1] != 0x4F || data[2] != 0xFF || data[3] != 0x51)
            throw new InvalidDataException("Not a valid JPEG 2000 codestream.");
    }

    private static void ValidateJp2(ReadOnlySpan<Byte> data)
    {
        var offset = 0L;
        var hasHeader = false;
        while (offset + 8 <= data.Length)
        {
            var length = ReadUInt32(data, (Int32)offset);
            var type = data.Slice((Int32)offset + 4, 4);
            long boxLength;
            if (length == 1)
            {
                if (offset + 16 > data.Length) throw new InvalidDataException("JP2 box length is truncated.");

                boxLength = (Int64)ReadUInt64(data, (Int32)offset + 8);
                if (boxLength < 16) throw new InvalidDataException("JP2 box length is invalid.");
            }
            else
            {
                boxLength = length == 0 ? data.Length - offset : length;
                if (boxLength < 8) throw new InvalidDataException("JP2 box length is invalid.");
            }

            if (offset + boxLength > data.Length) throw new InvalidDataException("JP2 box is truncated.");

            if (type[0] == (Byte)'j' && type[1] == (Byte)'p' && type[2] == (Byte)'2' && type[3] == (Byte)'h') hasHeader = true;

            offset += boxLength;
        }

        if (!hasHeader) throw new InvalidDataException("JP2H box is missing; not a valid JP2 file.");
    }

    private static UInt32 ReadUInt32(ReadOnlySpan<Byte> data, Int32 offset) =>
        (UInt32)data[offset] << 24 | (UInt32)data[offset + 1] << 16 | (UInt32)data[offset + 2] << 8 | data[offset + 3];

    private static UInt64 ReadUInt64(ReadOnlySpan<Byte> data, Int32 offset) =>
        (UInt64)ReadUInt32(data, offset) << 32 | ReadUInt32(data, offset + 4);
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
            "OpenJPEG is not available. Install OpenJPEG (Linux: apt install libopenjp2-7; macOS: brew install openjpeg; Windows: ship openjp2.dll next to the app).");

        Validate(data.Span);

        var requested = options?.Format;
        var frame = native.Decode(data, requested);

        return requested == null || frame.Format == requested ? frame : ImageProcessor.Convert(frame, requested.Value);
    }

    /// <summary>从流预读有界文件头取得模型信息，不扫描尾部码流</summary>
    /// <param name="stream">只读图片流</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>头信息可解析时返回文件信息；元数据在尾部时原文 TryReadInfo 可读取完整数据</returns>
    public override async Task<ImageFileInfo> ReadInfoAsync(Stream stream, CancellationToken cancellationToken = default)
    {
        if (stream == null) throw new ArgumentNullException(nameof(stream));

        var buffer = ArrayPool<Byte>.Shared.Rent(ImageFile.DefaultPrefixLength);
        try
        {
            var read = 0;
            while (read < ImageFile.DefaultPrefixLength)
            {
                var count = await stream.ReadAsync(buffer, read, ImageFile.DefaultPrefixLength - read, cancellationToken).ConfigureAwait(false);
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
        if (!TryDetectFormat(data, out var format)) return false;

        var native = Native.Instance;
        if (native == null) return false;

        try
        {
            Validate(data);

            var (width, height) = native.ReadSize(data.ToArray());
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
        private const Int32 CodecJ2k = 0;
        private const Int32 CodecJp2 = 2;
        private const Int32 ColorSpaceUnknown = 0;
        private const Int32 ColorSpaceUnspecified = 1;
        private const Int32 ColorSpaceSrgb = 2;
        private const Int32 ColorSpaceGray = 3;
        private const Int32 ColorSpaceCmyk = 6;
        private const Int32 ParameterSize = 16384;

        private static readonly Object _lock = new();
        private static Boolean _probed;
        private static Native _instance;

        private readonly IntPtr _library;
        private readonly CreateFn _create;
        private readonly DestroyCodecFn _destroyCodec;
        private readonly SetDefaultParametersFn _setDefaultParameters;
        private readonly SetupDecoderFn _setupDecoder;
        private readonly SetErrorHandlerFn _setErrorHandler;
        private readonly StreamCreateFn _streamCreate;
        private readonly StreamDestroyFn _streamDestroy;
        private readonly StreamSetUserDataFn _streamSetUserData;
        private readonly StreamSetLengthFn _streamSetLength;
        private readonly StreamSetReadFn _streamSetRead;
        private readonly StreamSetSkipFn _streamSetSkip;
        private readonly StreamSetSeekFn _streamSetSeek;
        private readonly ReadHeaderFn _readHeader;
        private readonly DecodeFn _decode;
        private readonly ImageDestroyFn _imageDestroy;
        private readonly VersionFn _version;

        private readonly ReadCallbackFn _readCallback;
        private readonly SkipCallbackFn _skipCallback;
        private readonly SeekCallbackFn _seekCallback;
        private readonly ErrorCallbackFn _errorCallback;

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
            _create = Bind<CreateFn>(library, NativeLibrary.GetExport(handle, "opj_create_decompress"), "opj_create_decompress");
            _destroyCodec = Bind<DestroyCodecFn>(library, NativeLibrary.GetExport(handle, "opj_destroy_codec"), "opj_destroy_codec");
            _setDefaultParameters = Bind<SetDefaultParametersFn>(library, NativeLibrary.GetExport(handle, "opj_set_default_decoder_parameters"), "opj_set_default_decoder_parameters");
            _setupDecoder = Bind<SetupDecoderFn>(library, NativeLibrary.GetExport(handle, "opj_setup_decoder"), "opj_setup_decoder");
            _setErrorHandler = Bind<SetErrorHandlerFn>(library, NativeLibrary.GetExport(handle, "opj_set_error_handler"), "opj_set_error_handler");
            _streamCreate = Bind<StreamCreateFn>(library, NativeLibrary.GetExport(handle, "opj_stream_default_create"), "opj_stream_default_create");
            _streamDestroy = Bind<StreamDestroyFn>(library, NativeLibrary.GetExport(handle, "opj_stream_destroy"), "opj_stream_destroy");
            _streamSetUserData = Bind<StreamSetUserDataFn>(library, NativeLibrary.GetExport(handle, "opj_stream_set_user_data"), "opj_stream_set_user_data");
            _streamSetLength = Bind<StreamSetLengthFn>(library, NativeLibrary.GetExport(handle, "opj_stream_set_user_data_length"), "opj_stream_set_user_data_length");
            _streamSetRead = Bind<StreamSetReadFn>(library, NativeLibrary.GetExport(handle, "opj_stream_set_read_function"), "opj_stream_set_read_function");
            _streamSetSkip = Bind<StreamSetSkipFn>(library, NativeLibrary.GetExport(handle, "opj_stream_set_skip_function"), "opj_stream_set_skip_function");
            _streamSetSeek = Bind<StreamSetSeekFn>(library, NativeLibrary.GetExport(handle, "opj_stream_set_seek_function"), "opj_stream_set_seek_function");
            _readHeader = Bind<ReadHeaderFn>(library, NativeLibrary.GetExport(handle, "opj_read_header"), "opj_read_header");
            _decode = Bind<DecodeFn>(library, NativeLibrary.GetExport(handle, "opj_decode"), "opj_decode");
            _imageDestroy = Bind<ImageDestroyFn>(library, NativeLibrary.GetExport(handle, "opj_image_destroy"), "opj_image_destroy");
            _version = Bind<VersionFn>(library, NativeLibrary.GetExport(handle, "opj_version"), "opj_version");

            _readCallback = ReadCallback;
            _skipCallback = SkipCallback;
            _seekCallback = SeekCallback;
            _errorCallback = ErrorCallback;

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

        public (Int32 Width, Int32 Height) ReadSize(Byte[] data)
        {
            var state = new StreamState(data);
            var image = ReadImageHeader(state, out var codec, out var stream);

            try
            {
                var (width, height) = GetSize(image);
                return (width, height);
            }
            finally
            {
                _imageDestroy(image);
                _streamDestroy(stream);
                _destroyCodec(codec);
                state.Release();
            }
        }

        public ImageFrame Decode(ReadOnlyMemory<Byte> memory, PixelFormat? requested)
        {
            if (!MemoryMarshal.TryGetArray(memory, out var segment) || segment.Array == null)
                return Decode(memory.ToArray(), requested);

            var data = segment.Array;
            var state = new StreamState(data, segment.Offset, segment.Count);
            var image = ReadImageHeader(state, out var codec, out var stream);

            try
            {
                if (!_decode(codec, stream, image)) throw new InvalidDataException("opj_decode failed.");

                return Convert(image, requested);
            }
            finally
            {
                _imageDestroy(image);
                _streamDestroy(stream);
                _destroyCodec(codec);
                state.Release();
            }
        }

        private ImageFrame Decode(Byte[] data, PixelFormat? requested)
        {
            var state = new StreamState(data);
            var image = ReadImageHeader(state, out var codec, out var stream);

            try
            {
                if (!_decode(codec, stream, image)) throw new InvalidDataException("opj_decode failed.");

                return Convert(image, requested);
            }
            finally
            {
                _imageDestroy(image);
                _streamDestroy(stream);
                _destroyCodec(codec);
                state.Release();
            }
        }

        private IntPtr ReadImageHeader(StreamState state, out IntPtr codec, out IntPtr stream)
        {
            var format = state.IsJp2 ? CodecJp2 : CodecJ2k;
            codec = _create(format);
            if (codec == IntPtr.Zero) throw new InvalidOperationException("opj_create_decompress failed");

            var parameters = Marshal.AllocHGlobal(ParameterSize);
            try
            {
                for (var i = 0; i < ParameterSize; i += 4) Marshal.WriteInt32(parameters, i, 0);
                if (!_setDefaultParameters(parameters)) throw new InvalidOperationException("opj_set_default_decoder_parameters failed");
                if (!_setupDecoder(codec, parameters)) throw new InvalidOperationException("opj_setup_decoder failed");
            }
            finally
            {
                Marshal.FreeHGlobal(parameters);
            }

            _setErrorHandler(codec, Marshal.GetFunctionPointerForDelegate(_errorCallback), IntPtr.Zero);

            stream = _streamCreate(1);
            if (stream == IntPtr.Zero)
            {
                _destroyCodec(codec);
                throw new InvalidOperationException("opj_stream_default_create failed");
            }

            var handle = GCHandle.Alloc(state);
            state.Handle = handle;
            _streamSetUserData(stream, GCHandle.ToIntPtr(handle), IntPtr.Zero);
            _streamSetLength(stream, (UInt64)state.Length);
            _streamSetRead(stream, Marshal.GetFunctionPointerForDelegate(_readCallback));
            _streamSetSkip(stream, Marshal.GetFunctionPointerForDelegate(_skipCallback));
            _streamSetSeek(stream, Marshal.GetFunctionPointerForDelegate(_seekCallback));

            // 头部解析失败时调用方拿不到 image，这里负责把已创建的原生资源全部释放
            if (!_readHeader(stream, codec, out var image) || image == IntPtr.Zero)
            {
                _streamDestroy(stream);
                _destroyCodec(codec);
                state.Release();
                stream = IntPtr.Zero;
                codec = IntPtr.Zero;

                throw new InvalidDataException("opj_read_header failed.");
            }

            return image;
        }

        private static (Int32 Width, Int32 Height) GetSize(IntPtr image)
        {
            var x0 = Marshal.ReadInt32(image, 0);
            var y0 = Marshal.ReadInt32(image, 4);
            var x1 = Marshal.ReadInt32(image, 8);
            var y1 = Marshal.ReadInt32(image, 12);

            return (x1 - x0, y1 - y0);
        }

        private static ImageFrame Convert(IntPtr image, PixelFormat? requested)
        {
            var (width, height) = GetSize(image);
            if (width <= 0 || height <= 0) throw new InvalidDataException("Image has no pixel");

            var components = Marshal.ReadInt32(image, 16);
            var colorSpace = Marshal.ReadInt32(image, 20);
            var comps = Marshal.ReadIntPtr(image, 24);
            if (comps == IntPtr.Zero || components <= 0) throw new InvalidDataException("opj_image has no component");

            // 未声明色彩空间时按通道数推断：1 通道灰度，3/4 通道按 RGB(A)
            // 部分编码器给灰度图写 sRGB 色彩盒，这里按实际通道数纠正
            if (colorSpace == ColorSpaceSrgb && components <= 2) colorSpace = ColorSpaceGray;

            if (colorSpace == ColorSpaceUnknown || colorSpace == ColorSpaceUnspecified)
            {
                colorSpace = components switch
                {
                    1 => ColorSpaceGray,
                    3 => ColorSpaceSrgb,
                    4 => ColorSpaceSrgb,
                    _ => colorSpace,
                };
            }

            var compSize = IntPtr.Size == 8 ? 64 : 52;
            var dataOffset = IntPtr.Size == 8 ? 48 : 44;

            var gray = colorSpace == ColorSpaceGray;
            var cmyk = colorSpace == ColorSpaceCmyk;
            var alpha = (colorSpace == ColorSpaceSrgb && components >= 4) || (gray && components >= 2);

            switch (colorSpace)
            {
                case ColorSpaceSrgb:
                case ColorSpaceGray:
                case ColorSpaceCmyk:
                    break;
                default:
                    throw new NotSupportedException($"JPEG 2000 color space {colorSpace} is not supported; only sRGB, grayscale and CMYK are decoded.");
            }

            var target = Normalize(requested, gray, cmyk, alpha);
            var frame = ImageFrame.Create(width, height, target);
            var pixel = frame.GetPixelSpan();

            var r = ReadComponent(comps, 0, compSize, dataOffset, width * height, out var rBits, out var rSigned);
            var g = gray ? r : ReadComponent(comps, 1, compSize, dataOffset, width * height, out _, out _);
            var b = gray ? r : ReadComponent(comps, 2, compSize, dataOffset, width * height, out _, out _);
            var aBits = 0;
            var aSigned = false;
            var kBits = 0;
            var kSigned = false;
            var a = alpha ? ReadComponent(comps, components - 1, compSize, dataOffset, width * height, out aBits, out aSigned) : null;
            var k = cmyk && components >= 4 ? ReadComponent(comps, 3, compSize, dataOffset, width * height, out kBits, out kSigned) : null;

            for (var i = 0; i < width * height; i++)
            {
                switch (target)
                {
                    case PixelFormat.Gray8:
                        pixel[i] = ToByte(r[i], rBits, rSigned);
                        break;
                    case PixelFormat.Gray16:
                        WriteUInt16(pixel, i * 2, ToUInt16(r[i], rBits, rSigned));
                        break;
                    case PixelFormat.Rgb24:
                        pixel[i * 3] = ToByte(r[i], rBits, rSigned);
                        pixel[i * 3 + 1] = ToByte(g[i], rBits, rSigned);
                        pixel[i * 3 + 2] = ToByte(b[i], rBits, rSigned);
                        break;
                    case PixelFormat.Rgb48:
                        WriteUInt16(pixel, i * 6, ToUInt16(r[i], rBits, rSigned));
                        WriteUInt16(pixel, i * 6 + 2, ToUInt16(g[i], rBits, rSigned));
                        WriteUInt16(pixel, i * 6 + 4, ToUInt16(b[i], rBits, rSigned));
                        break;
                    case PixelFormat.Rgba32:
                        if (cmyk && k != null)
                        {
                            var black = ToByte(k[i], kBits, kSigned);
                            pixel[i * 4] = (Byte)(255 - Math.Min(255, ToByte(r[i], rBits, rSigned) + black));
                            pixel[i * 4 + 1] = (Byte)(255 - Math.Min(255, ToByte(g[i], rBits, rSigned) + black));
                            pixel[i * 4 + 2] = (Byte)(255 - Math.Min(255, ToByte(b[i], rBits, rSigned) + black));
                            pixel[i * 4 + 3] = 255;
                        }
                        else if (gray)
                        {
                            var value = ToByte(r[i], rBits, rSigned);
                            pixel[i * 4] = value;
                            pixel[i * 4 + 1] = value;
                            pixel[i * 4 + 2] = value;
                            pixel[i * 4 + 3] = a == null ? (Byte)255 : ToByte(a[i], aBits, aSigned);
                        }
                        else
                        {
                            pixel[i * 4] = ToByte(r[i], rBits, rSigned);
                            pixel[i * 4 + 1] = ToByte(g[i], rBits, rSigned);
                            pixel[i * 4 + 2] = ToByte(b[i], rBits, rSigned);
                            pixel[i * 4 + 3] = a == null ? (Byte)255 : ToByte(a[i], aBits, aSigned);
                        }
                        break;
                    case PixelFormat.Rgba64:
                        if (cmyk && k != null)
                        {
                            var black = ToUInt16(k[i], kBits, kSigned);
                            var rv = ToUInt16(r[i], rBits, rSigned);
                            var gv = ToUInt16(g[i], rBits, rSigned);
                            var bv = ToUInt16(b[i], rBits, rSigned);
                            WriteUInt16(pixel, i * 8, (UInt16)(65535 - Math.Min(65535, rv + black)));
                            WriteUInt16(pixel, i * 8 + 2, (UInt16)(65535 - Math.Min(65535, gv + black)));
                            WriteUInt16(pixel, i * 8 + 4, (UInt16)(65535 - Math.Min(65535, bv + black)));
                            WriteUInt16(pixel, i * 8 + 6, 65535);
                        }
                        else if (gray)
                        {
                            var value = ToUInt16(r[i], rBits, rSigned);
                            WriteUInt16(pixel, i * 8, value);
                            WriteUInt16(pixel, i * 8 + 2, value);
                            WriteUInt16(pixel, i * 8 + 4, value);
                            WriteUInt16(pixel, i * 8 + 6, a == null ? (UInt16)65535 : ToUInt16(a[i], aBits, aSigned));
                        }
                        else
                        {
                            WriteUInt16(pixel, i * 8, ToUInt16(r[i], rBits, rSigned));
                            WriteUInt16(pixel, i * 8 + 2, ToUInt16(g[i], rBits, rSigned));
                            WriteUInt16(pixel, i * 8 + 4, ToUInt16(b[i], rBits, rSigned));
                            WriteUInt16(pixel, i * 8 + 6, a == null ? (UInt16)65535 : ToUInt16(a[i], aBits, aSigned));
                        }
                        break;
                    case PixelFormat.Cmyk32:
                        pixel[i * 4] = ToByte(r[i], rBits, rSigned);
                        pixel[i * 4 + 1] = ToByte(g[i], rBits, rSigned);
                        pixel[i * 4 + 2] = ToByte(b[i], rBits, rSigned);
                        pixel[i * 4 + 3] = k == null ? (Byte)0 : ToByte(k[i], kBits, kSigned);
                        break;
                }
            }

            return frame;
        }

        private static PixelFormat Normalize(PixelFormat? requested, Boolean gray, Boolean cmyk, Boolean alpha)
        {
            var target = requested ?? (gray ? (alpha ? PixelFormat.Rgba32 : PixelFormat.Gray8) : PixelFormat.Rgba32);
            if (gray && target is not (PixelFormat.Gray8 or PixelFormat.Gray16 or PixelFormat.Rgba32 or PixelFormat.Rgba64))
                target = alpha ? PixelFormat.Rgba32 : PixelFormat.Gray8;
            if (!gray && !cmyk && target is PixelFormat.Gray8 or PixelFormat.Gray16 or PixelFormat.Cmyk32)
                target = PixelFormat.Rgba32;
            if (cmyk && target is not (PixelFormat.Cmyk32 or PixelFormat.Rgba32 or PixelFormat.Rgba64))
                target = PixelFormat.Rgba32;

            return target;
        }

        private static void WriteUInt16(Span<Byte> span, Int32 offset, UInt16 value)
        {
            span[offset] = (Byte)value;
            span[offset + 1] = (Byte)(value >> 8);
        }

        private static Int32[] ReadComponent(IntPtr comps, Int32 index, Int32 compSize, Int32 dataOffset, Int32 count, out Int32 bits, out Boolean signed)
        {
            var comp = comps + index * compSize;
            bits = Marshal.ReadInt32(comp, 24);
            signed = Marshal.ReadInt32(comp, 32) != 0;

            var pointer = Marshal.ReadIntPtr(comp, dataOffset);
            if (pointer == IntPtr.Zero) throw new InvalidDataException("opj_image component has no data");

            var samples = new Int32[count];
            Marshal.Copy(pointer, samples, 0, count);

            return samples;
        }

        private static Byte ToByte(Int32 value, Int32 bits, Boolean signed)
        {
            if (bits <= 0 || bits > 31) bits = 8;

            var sample = (Int64)value;
            if (signed) sample += 1L << (bits - 1);

            var result = sample * 255 / ((1L << bits) - 1);
            if (result < 0) result = 0;
            if (result > 255) result = 255;

            return (Byte)result;
        }

        private static UInt16 ToUInt16(Int32 value, Int32 bits, Boolean signed)
        {
            if (bits <= 0 || bits > 31) bits = 8;

            var sample = (Int64)value;
            if (signed) sample += 1L << (bits - 1);

            var result = sample * 65535 / ((1L << bits) - 1);
            if (result < 0) result = 0;
            if (result > 65535) result = 65535;

            return (UInt16)result;
        }

        private static StreamState GetState(IntPtr userData) => (StreamState)GCHandle.FromIntPtr(userData).Target;

        private UIntPtr ReadCallback(IntPtr buffer, UIntPtr bytes, IntPtr userData)
        {
            var state = GetState(userData);
            var remaining = state.Length - state.Offset;
            if (remaining <= 0) return UIntPtr.Zero;

            var count = (Int64)bytes;
            if (count > remaining) count = remaining;
            if (count <= 0) return UIntPtr.Zero;

            Marshal.Copy(state.Data, state.Start + state.Offset, buffer, (Int32)count);
            state.Offset += (Int32)count;

            return (UIntPtr)count;
        }

        private Int64 SkipCallback(Int64 bytes, IntPtr userData)
        {
            var state = GetState(userData);
            var target = state.Offset + bytes;
            if (target > state.Length) return -1;

            state.Offset = (Int32)target;

            return state.Offset;
        }

        private Int32 SeekCallback(Int64 position, IntPtr userData)
        {
            var state = GetState(userData);
            if (position < 0 || position > state.Length) return 0;

            state.Offset = (Int32)position;

            return 1;
        }

        private void ErrorCallback(IntPtr message, IntPtr userData) => _ = message;

        private sealed class StreamState
        {
            public Byte[] Data { get; }
            public Int32 Start { get; }
            public Int32 Length { get; }
            public Int32 Offset { get; set; }
            public Int64 Reads { get; set; }
            public Int64 Skips { get; set; }
            public Int64 Seeks { get; set; }
            public GCHandle Handle { get; set; }

            public Boolean IsJp2 => Length >= 12 && Data[Start] == 0 && Data[Start + 1] == 0 && Data[Start + 2] == 0 && Data[Start + 3] == 0x0C &&
                                    Data[Start + 4] == (Byte)'j' && Data[Start + 5] == (Byte)'P';

            public StreamState(Byte[] data) : this(data, 0, data.Length) { }

            public StreamState(Byte[] data, Int32 start, Int32 length)
            {
                Data = data;
                Start = start;
                Length = length;
            }

            public void Release()
            {
                if (Handle.IsAllocated) Handle.Free();
            }
        }

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate IntPtr CreateFn(Int32 format);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void DestroyCodecFn(IntPtr codec);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate Boolean SetDefaultParametersFn(IntPtr parameters);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate Boolean SetupDecoderFn(IntPtr codec, IntPtr parameters);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void SetErrorHandlerFn(IntPtr codec, IntPtr handler, IntPtr userData);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate IntPtr StreamCreateFn(Int32 isInput);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void StreamDestroyFn(IntPtr stream);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void StreamSetUserDataFn(IntPtr stream, IntPtr data, IntPtr free);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void StreamSetLengthFn(IntPtr stream, UInt64 length);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void StreamSetReadFn(IntPtr stream, IntPtr function);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void StreamSetSkipFn(IntPtr stream, IntPtr function);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void StreamSetSeekFn(IntPtr stream, IntPtr function);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate Boolean ReadHeaderFn(IntPtr stream, IntPtr codec, out IntPtr image);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate Boolean DecodeFn(IntPtr codec, IntPtr stream, IntPtr image);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void ImageDestroyFn(IntPtr image);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate IntPtr VersionFn();
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate UIntPtr ReadCallbackFn(IntPtr buffer, UIntPtr bytes, IntPtr userData);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate Int64 SkipCallbackFn(Int64 bytes, IntPtr userData);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate Int32 SeekCallbackFn(Int64 position, IntPtr userData);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void ErrorCallbackFn(IntPtr message, IntPtr userData);
    }
    #endregion
}
#endif
