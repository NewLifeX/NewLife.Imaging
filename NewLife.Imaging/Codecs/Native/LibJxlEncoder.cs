#if NETCOREAPP3_0_OR_GREATER
using System.Buffers;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.InteropServices;

using NewLife.Imaging.Processing;

namespace NewLife.Imaging.Codecs;

/// <summary>通过系统 libjxl 编码 JPEG XL</summary>
/// <remarks>
/// 不随包携带原生库：运行时按 Linux（<c>libjxl.so.0.7</c>、<c>libjxl.so</c>）、macOS（<c>libjxl.dylib</c>）、
/// Windows（<c>jxl.dll</c>、<c>libjxl.dll</c>）的顺序探测。支持灰度/RGB/RGBA、8/16 位整数与 32 位浮点、
/// 无损与 VarDCT 有损、Alpha；动画编码按需后续扩展。
/// </remarks>
public sealed class LibJxlEncoder : ImageEncoder
{
    #region 属性
    /// <summary>显示名称</summary>
    public override String Name => "libjxl (JPEG XL)";

    /// <summary>支持的扩展名</summary>
    public override IReadOnlyList<String> Extensions { get; } = [".jxl"];

    /// <summary>能力标志</summary>
    public override ImageCodecCapabilities Capabilities => ImageCodecCapabilities.Encode;

    /// <summary>系统是否提供可用的 libjxl</summary>
    public static Boolean IsAvailable => Native.Instance != null;

    /// <summary>已加载的 libjxl 版本字符串；不可用时为空串</summary>
    public static String LibraryVersion => Native.Instance?.Version ?? "";
    #endregion

    #region 静态注册
    /// <summary>注册编码器，替换同扩展名的既有实现</summary>
    /// <param name="priority">优先级，数值越大越优先</param>
    /// <returns>注册后的编码器实例</returns>
    public static LibJxlEncoder Register(Int32 priority = 10)
    {
        var encoder = new LibJxlEncoder();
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
            "libjxl is not available. Install libjxl (Linux: apt install libjxl0.7; macOS: brew install jpeg-xl; Windows: ship jxl.dll next to the app).");

        native.Encode(frame, options as JxlEncodeOptions, options?.Quality ?? 90, writer);
    }
    #endregion

    #region 原生绑定
    private sealed class Native
    {
        private const Int32 StatusSuccess = 0;
        private const Int32 StatusNeedMoreOutput = 2;

        private const Int32 TypeFloat = 0;
        private const Int32 TypeUInt8 = 2;
        private const Int32 TypeUInt16 = 3;
        private const Int32 EndianLittle = 1;
        private const Int32 BasicInfoSize = 204;
        private const Int32 PixelFormatSize = 24;
        private const Int32 ColorEncodingSize = 104;
        private const Int32 FrameSettingEffort = 0;

        private static readonly Object _lock = new();
        private static Boolean _probed;
        private static Native _instance;

        private readonly IntPtr _library;
        private readonly CreateFn _create;
        private readonly DestroyFn _destroy;
        private readonly UseContainerFn _useContainer;
        private readonly SetBasicInfoFn _setBasicInfo;
        private readonly SetColorEncodingFn _setColorEncoding;
        private readonly FrameSettingsCreateFn _frameSettingsCreate;
        private readonly SetFrameLosslessFn _setFrameLossless;
        private readonly SetFrameDistanceFn _setFrameDistance;
        private readonly FrameSettingsSetOptionFn _frameSettingsSetOption;
        private readonly AddImageFrameFn _addImageFrame;
        private readonly CloseInputFn _closeInput;
        private readonly ProcessOutputFn _processOutput;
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
            _create = Bind<CreateFn>(library, NativeLibrary.GetExport(handle, "JxlEncoderCreate"), "JxlEncoderCreate");
            _destroy = Bind<DestroyFn>(library, NativeLibrary.GetExport(handle, "JxlEncoderDestroy"), "JxlEncoderDestroy");
            _useContainer = Bind<UseContainerFn>(library, NativeLibrary.GetExport(handle, "JxlEncoderUseContainer"), "JxlEncoderUseContainer");
            _setBasicInfo = Bind<SetBasicInfoFn>(library, NativeLibrary.GetExport(handle, "JxlEncoderSetBasicInfo"), "JxlEncoderSetBasicInfo");
            _setColorEncoding = Bind<SetColorEncodingFn>(library, NativeLibrary.GetExport(handle, "JxlEncoderSetColorEncoding"), "JxlEncoderSetColorEncoding");
            _frameSettingsCreate = Bind<FrameSettingsCreateFn>(library, NativeLibrary.GetExport(handle, "JxlEncoderFrameSettingsCreate"), "JxlEncoderFrameSettingsCreate");
            _setFrameLossless = Bind<SetFrameLosslessFn>(library, NativeLibrary.GetExport(handle, "JxlEncoderSetFrameLossless"), "JxlEncoderSetFrameLossless");
            _setFrameDistance = Bind<SetFrameDistanceFn>(library, NativeLibrary.GetExport(handle, "JxlEncoderSetFrameDistance"), "JxlEncoderSetFrameDistance");
            _frameSettingsSetOption = Bind<FrameSettingsSetOptionFn>(library, NativeLibrary.GetExport(handle, "JxlEncoderFrameSettingsSetOption"), "JxlEncoderFrameSettingsSetOption");
            _addImageFrame = Bind<AddImageFrameFn>(library, NativeLibrary.GetExport(handle, "JxlEncoderAddImageFrame"), "JxlEncoderAddImageFrame");
            _closeInput = Bind<CloseInputFn>(library, NativeLibrary.GetExport(handle, "JxlEncoderCloseInput"), "JxlEncoderCloseInput");
            _processOutput = Bind<ProcessOutputFn>(library, NativeLibrary.GetExport(handle, "JxlEncoderProcessOutput"), "JxlEncoderProcessOutput");
            _version = Bind<VersionFn>(library, NativeLibrary.GetExport(handle, "JxlEncoderVersion"), "JxlEncoderVersion");

            var version = _version();
            Version = $"{(version >> 16) & 0xFF}.{(version >> 8) & 0xFF}.{version & 0xFF}";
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

        public void Encode(ImageFrame frame, JxlEncodeOptions options, Int32 quality, IBufferWriter<Byte> writer)
        {
            var (source, channels, dataType, bits, exponent, alpha) = Prepare(frame);
            var basicInfo = IntPtr.Zero;
            var colorEncoding = IntPtr.Zero;
            var pixelFormat = IntPtr.Zero;
            var encoder = IntPtr.Zero;
            var frameSettings = IntPtr.Zero;
            Byte[] pixels = null;
            try
            {
                pixels = ToPixels(source, channels, bits);

                encoder = _create(IntPtr.Zero);
                if (encoder == IntPtr.Zero) throw new InvalidOperationException("JxlEncoderCreate failed");

                var useContainer = _useContainer(encoder, 1);
                if (useContainer != StatusSuccess) throw new InvalidDataException($"JxlEncoderUseContainer failed ({useContainer})");

                var lossless = options?.Lossless == true || quality >= 100;
                var distance = options?.Distance ?? Math.Max(0.1f, (100 - quality) * 0.09f);
                var effort = Math.Clamp(options?.Effort ?? 7, 0, 9);

                basicInfo = Marshal.AllocHGlobal(BasicInfoSize);
                for (var i = 0; i < BasicInfoSize; i += 4) Marshal.WriteInt32(basicInfo, i, 0);
                Marshal.WriteInt32(basicInfo, 0, 1);
                Marshal.WriteInt32(basicInfo, 4, source.Width);
                Marshal.WriteInt32(basicInfo, 8, source.Height);
                Marshal.WriteInt32(basicInfo, 12, bits);
                Marshal.WriteInt32(basicInfo, 16, exponent);
                Marshal.WriteInt32(basicInfo, 36, lossless ? 1 : 0);
                Marshal.WriteInt32(basicInfo, 48, 1);
                Marshal.WriteInt32(basicInfo, 52, channels >= 3 ? 3 : 1);
                Marshal.WriteInt32(basicInfo, 56, alpha ? 1 : 0);
                Marshal.WriteInt32(basicInfo, 60, alpha ? bits : 0);
                Marshal.WriteInt32(basicInfo, 64, alpha ? exponent : 0);
                Marshal.WriteInt32(basicInfo, 96, source.Width);
                Marshal.WriteInt32(basicInfo, 100, source.Height);

                var status = _setBasicInfo(encoder, basicInfo);
                if (status != StatusSuccess) throw new InvalidDataException($"JxlEncoderSetBasicInfo failed ({status})");

                colorEncoding = Marshal.AllocHGlobal(ColorEncodingSize);
                for (var i = 0; i < ColorEncodingSize; i += 4) Marshal.WriteInt32(colorEncoding, i, 0);
                Marshal.WriteInt32(colorEncoding, 0, channels >= 3 ? 0 : 1);
                Marshal.WriteInt32(colorEncoding, 4, 1);
                if (channels >= 3) Marshal.WriteInt32(colorEncoding, 24, 1);
                Marshal.WriteInt32(colorEncoding, 80, exponent > 0 ? 8 : 13);
                Marshal.WriteInt32(colorEncoding, 96, 0);

                status = _setColorEncoding(encoder, colorEncoding);
                if (status != StatusSuccess) throw new InvalidDataException($"JxlEncoderSetColorEncoding failed ({status})");

                frameSettings = _frameSettingsCreate(encoder, IntPtr.Zero);
                if (frameSettings == IntPtr.Zero) throw new InvalidOperationException("JxlEncoderFrameSettingsCreate failed");

                if (lossless)
                {
                    status = _setFrameLossless(frameSettings, 1);
                    if (status != StatusSuccess) throw new InvalidDataException($"JxlEncoderSetFrameLossless failed ({status})");
                }
                else
                {
                    status = _setFrameDistance(frameSettings, distance);
                    if (status != StatusSuccess) throw new InvalidDataException($"JxlEncoderSetFrameDistance failed ({status})");
                }
                _ = _frameSettingsSetOption(frameSettings, FrameSettingEffort, effort);

                pixelFormat = Marshal.AllocHGlobal(PixelFormatSize);
                for (var i = 0; i < PixelFormatSize; i += 4) Marshal.WriteInt32(pixelFormat, i, 0);
                Marshal.WriteInt32(pixelFormat, 0, channels);
                Marshal.WriteInt32(pixelFormat, 4, dataType);
                Marshal.WriteInt32(pixelFormat, 8, EndianLittle);

                unsafe
                {
                    fixed (Byte* pointer = pixels)
                    {
                        status = _addImageFrame(frameSettings, pixelFormat, (IntPtr)pointer, (UIntPtr)pixels.Length);
                    }
                }
                if (status != StatusSuccess) throw new InvalidDataException($"JxlEncoderAddImageFrame failed ({status})");

                _closeInput(encoder);

                var chunk = new Byte[65536];
                while (true)
                {
                    var written = 0;
                    unsafe
                    {
                        fixed (Byte* pointer = chunk)
                        {
                            var next = (IntPtr)pointer;
                            var available = (UIntPtr)chunk.Length;
                            status = _processOutput(encoder, ref next, ref available);
                            written = chunk.Length - (Int32)available;
                        }
                    }
                    if (written > 0) writer.Write(chunk.AsSpan(0, written));
                    if (status == StatusSuccess) break;
                    if (status != StatusNeedMoreOutput) throw new InvalidDataException($"JxlEncoderProcessOutput failed ({status})");
                }
            }
            finally
            {
                if (pixelFormat != IntPtr.Zero) Marshal.FreeHGlobal(pixelFormat);
                if (colorEncoding != IntPtr.Zero) Marshal.FreeHGlobal(colorEncoding);
                if (basicInfo != IntPtr.Zero) Marshal.FreeHGlobal(basicInfo);
                if (encoder != IntPtr.Zero) _destroy(encoder);
            }
        }

        private static (ImageFrame Frame, Int32 Channels, Int32 DataType, Int32 Bits, Int32 Exponent, Boolean Alpha) Prepare(ImageFrame frame)
        {
            switch (frame.Format)
            {
                case PixelFormat.Gray8:
                    return (frame, 1, TypeUInt8, 8, 0, false);
                case PixelFormat.Gray16:
                    return (frame, 1, TypeUInt16, 16, 0, false);
                case PixelFormat.GrayFloat32:
                    return (frame, 1, TypeFloat, 32, 8, false);
                case PixelFormat.Rgb24:
                    return (frame, 3, TypeUInt8, 8, 0, false);
                case PixelFormat.Rgba32:
                    return (frame, 4, TypeUInt8, 8, 0, true);
                case PixelFormat.Rgb48:
                    return (frame, 3, TypeUInt16, 16, 0, false);
                case PixelFormat.Rgba64:
                    return (frame, 4, TypeUInt16, 16, 0, true);
                case PixelFormat.RgbFloat32:
                    return (frame, 3, TypeFloat, 32, 8, false);
                case PixelFormat.RgbaFloat32:
                    return (frame, 4, TypeFloat, 32, 8, true);
                case PixelFormat.Bgr24:
                    return (ImageProcessor.Convert(frame, PixelFormat.Rgb24), 3, TypeUInt8, 8, 0, false);
                case PixelFormat.Bgra32:
                    return (ImageProcessor.Convert(frame, PixelFormat.Rgba32), 4, TypeUInt8, 8, 0, true);
                case PixelFormat.Cmyk32:
                    return (ImageProcessor.Convert(frame, PixelFormat.Rgb24), 3, TypeUInt8, 8, 0, false);
                default:
                    return (ImageProcessor.Convert(frame, PixelFormat.Rgba32), 4, TypeUInt8, 8, 0, true);
            }
        }

        private static Byte[] ToPixels(ImageFrame frame, Int32 channels, Int32 bits)
        {
            var bytesPerSample = bits > 16 ? 4 : bits > 8 ? 2 : 1;
            var rowBytes = frame.Width * channels * bytesPerSample;
            var data = new Byte[rowBytes * frame.Height];
            for (var y = 0; y < frame.Height; y++)
            {
                frame.GetRowSpan(y).Slice(0, rowBytes).CopyTo(data.AsSpan(y * rowBytes, rowBytes));
            }

            return data;
        }

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate IntPtr CreateFn(IntPtr memoryManager);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void DestroyFn(IntPtr encoder);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate Int32 UseContainerFn(IntPtr encoder, Int32 useContainer);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate Int32 SetBasicInfoFn(IntPtr encoder, IntPtr basicInfo);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate Int32 SetColorEncodingFn(IntPtr encoder, IntPtr colorEncoding);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate IntPtr FrameSettingsCreateFn(IntPtr encoder, IntPtr source);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate Int32 SetFrameLosslessFn(IntPtr frameSettings, Int32 lossless);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate Int32 SetFrameDistanceFn(IntPtr frameSettings, Single distance);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate Int32 FrameSettingsSetOptionFn(IntPtr frameSettings, Int32 option, Int64 value);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate Int32 AddImageFrameFn(IntPtr frameSettings, IntPtr pixelFormat, IntPtr data, UIntPtr size);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void CloseInputFn(IntPtr encoder);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate Int32 ProcessOutputFn(IntPtr encoder, ref IntPtr nextOut, ref UIntPtr availableOut);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate UInt32 VersionFn();
    }
    #endregion
}
#endif
