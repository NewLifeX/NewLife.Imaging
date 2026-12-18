#if NETCOREAPP3_0_OR_GREATER
using System.Buffers;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.InteropServices;

using NewLife.Imaging.Processing;

namespace NewLife.Imaging.Codecs;

/// <summary>通过系统 libjxl 解码 JPEG XL</summary>
/// <remarks>
/// 不随包携带原生库：运行时按 Linux（<c>libjxl.so.0.7</c>、<c>libjxl.so</c>）、macOS（<c>libjxl.dylib</c>）、
/// Windows（<c>jxl.dll</c>、<c>libjxl.dll</c>）的顺序探测，找不到时 <see cref="IsAvailable"/> 为 false，解码抛出带安装提示的
/// <see cref="NotSupportedException"/>。像素统一按 RGBA8 输出，仅解码，不做编码。
/// </remarks>
public sealed class LibJxlDecoder : ImageDecoder
{
    #region 属性
    /// <summary>显示名称</summary>
    public override String Name => "libjxl (JPEG XL)";

    /// <summary>支持的扩展名</summary>
    public override IReadOnlyList<String> Extensions { get; } = [".jxl"];

    /// <summary>能力标志</summary>
    public override ImageCodecCapabilities Capabilities =>
        ImageCodecCapabilities.Decode | ImageCodecCapabilities.Info;

    /// <summary>系统是否提供可用的 libjxl</summary>
    public static Boolean IsAvailable => Native.Instance != null;

    /// <summary>已加载的 libjxl 版本字符串；不可用时为空串</summary>
    public static String LibraryVersion => Native.Instance?.Version ?? "";
    #endregion

    #region 静态注册
    /// <summary>把解码器注册到全局编解码器表，替换同名扩展的既有实现</summary>
    /// <returns>注册后的解码器实例</returns>
    public static LibJxlDecoder Register()
    {
        var decoder = new LibJxlDecoder();
        ImageCodecs.RegisterDecoder(decoder, 10, true);

        return decoder;
    }
    #endregion

    #region 识别
    /// <summary>识别 JPEG XL 容器或裸码流</summary>
    /// <param name="data">待检测的图像数据</param>
    /// <param name="format">识别出的实际格式</param>
    /// <returns>可识别时返回 true</returns>
    public override Boolean TryDetectFormat(ReadOnlySpan<Byte> data, out String format)
    {
        format = null;
        if (data.Length >= 2 && data[0] == 0xFF && data[1] == 0x0A)
        {
            format = "JXL";
            return true;
        }

        if (data.Length < 12) return false;
        if (data[0] != 0 || data[1] != 0 || data[2] != 0 || data[3] != 0x0C) return false;
        if (data[4] != (Byte)'J' || data[5] != (Byte)'X' || data[6] != (Byte)'L' || data[7] != (Byte)' ') return false;
        if (data[8] != 0x0D || data[9] != 0x0A || data[10] != 0x87 || data[11] != 0x0A) return false;

        format = "JXL";

        return true;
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

        var native = Native.Instance ?? throw new NotSupportedException(
            "libjxl is not available. Install libjxl (Linux: apt install libjxl0.7; macOS: brew install jpeg-xl; Windows: ship jxl.dll next to the app).");

        var frame = native.Decode(data.Span);
        var format = options?.Format ?? PixelFormat.Rgba32;

        return format == PixelFormat.Rgba32 ? frame : ImageProcessor.Convert(frame, format);
    }

    /// <summary>从流预读有界的图片头，不解码压缩数据或读取文件尾</summary>
    /// <param name="stream">只读图片流</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>本机 libjxl 可解析预读头时返回模型信息，否则为空</returns>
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
        private const Int32 StatusSuccess = 0;
        private const Int32 StatusNeedMoreInput = 2;
        private const Int32 StatusNeedImageOutBuffer = 5;
        private const Int32 StatusBasicInfo = 0x40;
        private const Int32 StatusFullImage = 0x1000;
        private const Int32 TypeUInt8 = 2;

        // JxlBasicInfo 前 12 个字段固定为 uint32/float，xsize 与 ysize 分别位于偏移 4 与 8
        private const Int32 BasicInfoBufferSize = 1024;
        private const Int32 XSizeOffset = 4;
        private const Int32 YSizeOffset = 8;

        private static readonly Object _lock = new();
        private static Boolean _probed;
        private static Native _instance;

        private readonly IntPtr _library;
        private readonly CreateFn _create;
        private readonly DestroyFn _destroy;
        private readonly SubscribeFn _subscribe;
        private readonly SetInputFn _setInput;
        private readonly CloseInputFn _closeInput;
        private readonly ProcessFn _process;
        private readonly GetBasicInfoFn _getBasicInfo;
        private readonly SetOutBufferFn _setOutBuffer;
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
            _create = Bind<CreateFn>(library, NativeLibrary.GetExport(handle, "JxlDecoderCreate"), "JxlDecoderCreate");
            _destroy = Bind<DestroyFn>(library, NativeLibrary.GetExport(handle, "JxlDecoderDestroy"), "JxlDecoderDestroy");
            _subscribe = Bind<SubscribeFn>(library, NativeLibrary.GetExport(handle, "JxlDecoderSubscribeEvents"), "JxlDecoderSubscribeEvents");
            _setInput = Bind<SetInputFn>(library, NativeLibrary.GetExport(handle, "JxlDecoderSetInput"), "JxlDecoderSetInput");
            _closeInput = Bind<CloseInputFn>(library, NativeLibrary.GetExport(handle, "JxlDecoderCloseInput"), "JxlDecoderCloseInput");
            _process = Bind<ProcessFn>(library, NativeLibrary.GetExport(handle, "JxlDecoderProcessInput"), "JxlDecoderProcessInput");
            _getBasicInfo = Bind<GetBasicInfoFn>(library, NativeLibrary.GetExport(handle, "JxlDecoderGetBasicInfo"), "JxlDecoderGetBasicInfo");
            _setOutBuffer = Bind<SetOutBufferFn>(library, NativeLibrary.GetExport(handle, "JxlDecoderSetImageOutBuffer"), "JxlDecoderSetImageOutBuffer");
            _version = Bind<VersionFn>(library, NativeLibrary.GetExport(handle, "JxlDecoderVersion"), "JxlDecoderVersion");

            var version = _version();
            Version = $"{version / 1000000}.{version / 1000 % 1000}.{version % 1000}";
        }

        private static Native TryLoad()
        {
            foreach (var name in new[] { "libjxl.so.0.7", "libjxl.so", "libjxl.dylib", "jxl.dll", "libjxl.dll" })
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
            var decoder = _create(IntPtr.Zero);
            if (decoder == IntPtr.Zero) throw new InvalidOperationException("JxlDecoderCreate failed");

            try
            {
                var status = _subscribe(decoder, StatusBasicInfo);
                if (status != StatusSuccess) throw Error("JxlDecoderSubscribeEvents", status);

                unsafe
                {
                    fixed (Byte* input = data)
                    {
                        status = _setInput(decoder, (IntPtr)input, (UIntPtr)data.Length);
                        if (status != StatusSuccess) throw Error("JxlDecoderSetInput", status);
                        _closeInput(decoder);

                        var info = new Byte[BasicInfoBufferSize];
                        fixed (Byte* infoPointer = info)
                        {
                            while (true)
                            {
                                status = _process(decoder);
                                if (status == StatusBasicInfo)
                                {
                                    var code = _getBasicInfo(decoder, (IntPtr)infoPointer);
                                    if (code != StatusSuccess) throw Error("JxlDecoderGetBasicInfo", code);

                                    return (BitConverter.ToInt32(info, XSizeOffset), BitConverter.ToInt32(info, YSizeOffset));
                                }

                                if (status == StatusSuccess || status == StatusNeedMoreInput)
                                    throw new InvalidDataException("libjxl returned no basic info");

                                throw Error("JxlDecoderProcessInput", status);
                            }
                        }
                    }
                }
            }
            finally
            {
                _destroy(decoder);
            }
        }

        public ImageFrame Decode(ReadOnlySpan<Byte> data)
        {
            var decoder = _create(IntPtr.Zero);
            if (decoder == IntPtr.Zero) throw new InvalidOperationException("JxlDecoderCreate failed");

            try
            {
                var status = _subscribe(decoder, StatusBasicInfo | StatusFullImage);
                if (status != StatusSuccess) throw Error("JxlDecoderSubscribeEvents", status);

                unsafe
                {
                    fixed (Byte* input = data)
                    {
                        status = _setInput(decoder, (IntPtr)input, (UIntPtr)data.Length);
                        if (status != StatusSuccess) throw Error("JxlDecoderSetInput", status);
                        _closeInput(decoder);

                        var info = new Byte[BasicInfoBufferSize];
                        var pixels = Array.Empty<Byte>();
                        var width = 0;
                        var height = 0;
                        fixed (Byte* infoPointer = info)
                        {
                            while (true)
                            {
                                status = _process(decoder);
                                switch (status)
                                {
                                    case StatusBasicInfo:
                                        {
                                            var code = _getBasicInfo(decoder, (IntPtr)infoPointer);
                                            if (code != StatusSuccess) throw Error("JxlDecoderGetBasicInfo", code);

                                            width = BitConverter.ToInt32(info, XSizeOffset);
                                            height = BitConverter.ToInt32(info, YSizeOffset);
                                            if (width <= 0 || height <= 0) throw new InvalidDataException("Image has no pixel");

                                            pixels = new Byte[width * height * 4];
                                            break;
                                        }
                                    case StatusNeedImageOutBuffer:
                                        {
                                            if (pixels.Length == 0) throw new InvalidDataException("libjxl requested an output buffer before basic info");

                                            var format = new JxlPixelFormat { Channels = 4, DataType = TypeUInt8, Endianness = 0, Align = UIntPtr.Zero };
                                            fixed (Byte* pixelPointer = pixels)
                                            {
                                                var code = _setOutBuffer(decoder, (IntPtr)(&format), (IntPtr)pixelPointer, (UIntPtr)pixels.Length);
                                                if (code != StatusSuccess) throw Error("JxlDecoderSetImageOutBuffer", code);
                                            }

                                            break;
                                        }
                                    case StatusFullImage:
                                        {
                                            var frame = ImageFrame.Create(width, height, PixelFormat.Rgba32);
                                            for (var y = 0; y < height; y++)
                                            {
                                                pixels.AsSpan(y * width * 4, width * 4).CopyTo(frame.GetRowSpan(y));
                                            }

                                            return frame;
                                        }
                                    case StatusSuccess:
                                        throw new InvalidDataException("libjxl finished without a full image");

                                    case StatusNeedMoreInput:
                                        throw new InvalidDataException("JXL data is truncated");

                                    default:
                                        throw Error("JxlDecoderProcessInput", status);
                                }
                            }
                        }
                    }
                }
            }
            finally
            {
                _destroy(decoder);
            }
        }

        private static InvalidDataException Error(String operation, Int32 status) => new($"libjxl {operation} failed (status {status}).");

        [StructLayout(LayoutKind.Sequential)]
        private struct JxlPixelFormat
        {
            public UInt32 Channels;
            public Int32 DataType;
            public Int32 Endianness;
            public UIntPtr Align;
        }

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate IntPtr CreateFn(IntPtr memoryManager);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void DestroyFn(IntPtr decoder);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate Int32 SubscribeFn(IntPtr decoder, Int32 events);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate Int32 SetInputFn(IntPtr decoder, IntPtr data, UIntPtr size);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void CloseInputFn(IntPtr decoder);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate Int32 ProcessFn(IntPtr decoder);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate Int32 GetBasicInfoFn(IntPtr decoder, IntPtr info);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate Int32 SetOutBufferFn(IntPtr decoder, IntPtr format, IntPtr buffer, UIntPtr size);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate UInt32 VersionFn();
    }
    #endregion
}
#endif
