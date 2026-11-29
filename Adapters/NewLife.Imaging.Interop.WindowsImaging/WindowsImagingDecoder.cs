using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using NewLife.Imaging.Codecs;
using NewLife.Imaging.Processing;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;

namespace NewLife.Imaging.Interop;

/// <summary>借助 Windows 系统图像管线解码 HEIC/HEIF 与 AVIF</summary>
/// <remarks>
/// 依赖系统已安装的 HEIF/HEVC 与 AV1 图像扩展，不引入任何第三方原生库；
/// 系统缺少对应编解码器时抛出 <see cref="NotSupportedException"/> 并说明原因。
/// 像素统一按 BGRA8 非预乘取出，EXIF 方向在解码阶段应用。
/// </remarks>
[SupportedOSPlatform("windows10.0.19041")]
public sealed class WindowsImagingDecoder : ImageDecoder
{
    #region 属性
    /// <summary>显示名称</summary>
    public override String Name => "Windows Imaging (HEIC/AVIF)";

    /// <summary>支持的扩展名</summary>
    public override IReadOnlyList<String> Extensions { get; } = [".heic", ".heif", ".avif"];

    /// <summary>能力标志</summary>
    public override ImageCodecCapabilities Capabilities =>
        ImageCodecCapabilities.Decode | ImageCodecCapabilities.Info | ImageCodecCapabilities.StreamDecode;
    #endregion

    #region 静态注册
    /// <summary>把解码器注册到全局编解码器表，替换同名扩展的既有实现</summary>
    /// <returns>注册后的解码器实例</returns>
    public static WindowsImagingDecoder Register()
    {
        var decoder = new WindowsImagingDecoder();
        ImageCodecs.RegisterDecoder(decoder, 10, true);

        return decoder;
    }
    #endregion

    #region 识别
    /// <summary>识别 HEIC/HEIF/AVIF 容器</summary>
    /// <param name="data">待检测的图像数据</param>
    /// <param name="format">识别出的实际格式</param>
    /// <returns>可识别时返回 true</returns>
    public override Boolean TryDetectFormat(ReadOnlySpan<Byte> data, out String format)
    {
        format = null;
        if (data.Length < 12) return false;
        if (data[4] != (Byte)'f' || data[5] != (Byte)'t' || data[6] != (Byte)'y' || data[7] != (Byte)'p') return false;

        var brand = System.Text.Encoding.ASCII.GetString(data.Slice(8, 4).ToArray());
        switch (brand)
        {
            case "avif":
            case "avis":
                format = "AVIF";
                return true;
            case "heic":
            case "heix":
            case "hevc":
            case "hevx":
            case "heim":
            case "heis":
            case "mif1":
            case "msf1":
                format = "HEIC";
                return true;
            default:
                return false;
        }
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

        var bytes = data.ToArray();
        return RunSync(async () =>
        {
            using var stream = await CreateStreamAsync(bytes).ConfigureAwait(false);
            var decoder = await BitmapDecoder.CreateAsync(stream).AsTask().ConfigureAwait(false);

            var transform = new BitmapTransform();
            var pixelData = await decoder.GetPixelDataAsync(
                BitmapPixelFormat.Bgra8,
                BitmapAlphaMode.Straight,
                transform,
                ExifOrientationMode.RespectExifOrientation,
                ColorManagementMode.DoNotColorManage).AsTask().ConfigureAwait(false);

            var pixels = pixelData.DetachPixelData();
            var width = (Int32)decoder.OrientedPixelWidth;
            var height = (Int32)decoder.OrientedPixelHeight;
            if ((Int64)width * height * 4 != pixels.Length)
                throw new InvalidDataException($"Unexpected pixel buffer {pixels.Length} B for {width}x{height}");

            var frame = ImageFrame.Create(width, height, PixelFormat.Bgra32);
            var stride = width * 4;
            for (var y = 0; y < height; y++) pixels.AsSpan(y * stride, stride).CopyTo(frame.GetRowSpan(y));

            var format = options?.Format ?? PixelFormat.Rgba32;
            return format == PixelFormat.Bgra32 ? frame : ImageProcessor.Convert(frame, format);
        });
    }

    /// <summary>读取文件头信息</summary>
    /// <param name="data">图像数据</param>
    /// <param name="info">解析得到的文件头信息</param>
    /// <returns>解析成功时返回 true</returns>
    public override Boolean TryReadInfo(ReadOnlySpan<Byte> data, out ImageFileInfo info)
    {
        info = null;
        if (data.Length < 12 || !TryDetectFormat(data, out var format)) return false;

        var bytes = data.ToArray();
        try
        {
            info = RunSync(async () =>
            {
                using var stream = await CreateStreamAsync(bytes).ConfigureAwait(false);
                var decoder = await BitmapDecoder.CreateAsync(stream).AsTask().ConfigureAwait(false);

                return new ImageFileInfo(
                    (Int32)decoder.OrientedPixelWidth,
                    (Int32)decoder.OrientedPixelHeight,
                    format,
                    bitDepth: 8,
                    dpiX: decoder.DpiX,
                    dpiY: decoder.DpiY);
            });

            return true;
        }
        catch (Exception) when (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
        {
            return false;
        }
    }
    #endregion

    #region 辅助
    private static async Task<InMemoryRandomAccessStream> CreateStreamAsync(Byte[] data)
    {
        var stream = new InMemoryRandomAccessStream();
        using var writer = new DataWriter(stream.GetOutputStreamAt(0));
        writer.WriteBytes(data);
        await writer.StoreAsync().AsTask().ConfigureAwait(false);
        await writer.FlushAsync().AsTask().ConfigureAwait(false);
        writer.DetachStream();
        stream.Seek(0);

        return stream;
    }

    private static T RunSync<T>(Func<Task<T>> action)
    {
        try
        {
            // 放到线程池执行，避免在 UI 同步上下文中阻塞等待
            return Task.Run(action).GetAwaiter().GetResult();
        }
        catch (Exception ex) when (IsCodecMissing(ex))
        {
            throw new NotSupportedException(
                "HEIC/AVIF system codec is not available. Install the HEIF Image Extensions (HEVC) or AV1 Video Extension from the Microsoft Store.", ex);
        }
        catch (Exception ex) when (ex is not InvalidDataException)
        {
            // 系统解码器对损坏数据抛 COMException，统一收敛为数据错误
            throw new InvalidDataException("Failed to decode HEIC/AVIF data through the Windows imaging pipeline", ex);
        }
    }

    private static Boolean IsCodecMissing(Exception ex)
    {
        for (var current = ex; current != null; current = current.InnerException)
        {
            // WINCODEC_ERR_COMPONENTNOTFOUND / WINCODEC_ERR_COMPONENTINITIALIZEFAILURE
            if (current is COMException com && (com.HResult == unchecked((Int32)0x88982F61) || com.HResult == unchecked((Int32)0x88982F72)))
                return true;
            if (current is FileNotFoundException or TypeLoadException) return true;
        }

        return false;
    }
    #endregion
}
