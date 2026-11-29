#if NET10_0_OR_GREATER
using System.Runtime.InteropServices;

using Sdcb.SimdCodecs.Jpeg2000;

namespace NewLife.Imaging.Codecs;

/// <summary>纯托管 JPEG 2000 解码器</summary>
/// <remarks>
/// 基于 Sdcb.SimdCodecs.Jpeg2000，覆盖 T.800 Part 1 的 J2K 裸码流与 JP2 容器，
/// 支持 1/2/3/4 及以上分量、JP2 <c>cdef</c> 颜色/透明通道定义、8/16 位样本以及分块并行解码。
/// 无损解码与 libopenjp2 位精确一致。仅解码，不提供编码。
/// 主包在 net10.0 上自动注册，优先于系统原生 OpenJPEG，因此不依赖任何原生库。
/// </remarks>
public sealed class Jpeg2000Decoder : ImageDecoder
{
    #region 属性
    /// <summary>显示名称</summary>
    public override String Name => "JPEG 2000";

    /// <summary>支持的扩展名</summary>
    public override IReadOnlyList<String> Extensions { get; } = [".jp2", ".j2k", ".jpf", ".j2c"];

    /// <summary>能力标志</summary>
    public override ImageCodecCapabilities Capabilities =>
        ImageCodecCapabilities.Decode | ImageCodecCapabilities.Info;
    #endregion

    #region 静态注册
    /// <summary>把解码器注册到全局编解码器表，替换同类型既有实现</summary>
    /// <returns>注册后的解码器实例</returns>
    public static Jpeg2000Decoder Register()
    {
        var decoder = new Jpeg2000Decoder();
        ImageCodecs.RegisterDecoder(decoder, 20, true);

        return decoder;
    }
    #endregion

    #region 识别
    /// <summary>识别 JP2 容器或 J2K 裸码流</summary>
    /// <param name="data">待检测的图像数据</param>
    /// <param name="format">识别出的实际格式</param>
    /// <returns>可识别时返回 true</returns>
    public override Boolean TryDetectFormat(ReadOnlySpan<Byte> data, out String format)
    {
        format = null;
        if (data.IsEmpty) return false;

        if (Sdcb.SimdCodecs.Jpeg2000.Jpeg2000Decoder.IsJp2(data))
            format = "JP2";
        else if (Sdcb.SimdCodecs.Jpeg2000.Jpeg2000Decoder.IsCodestream(data))
            format = "J2K";
        else
            return false;

        return true;
    }
    #endregion

    #region 解码
    /// <summary>解码为图像帧</summary>
    /// <param name="data">图像数据</param>
    /// <param name="options">解码选项</param>
    /// <returns>图像帧</returns>
    /// <exception cref="ArgumentException">数据为空</exception>
    /// <exception cref="InvalidDataException">数据无法解码</exception>
    public override ImageFrame Decode(ReadOnlyMemory<Byte> data, ImageDecodeOptions options = null)
    {
        if (data.IsEmpty) throw new ArgumentException("Image data is empty", nameof(data));

        Jpeg2000Image source;
        try
        {
            source = Sdcb.SimdCodecs.Jpeg2000.Jpeg2000Decoder.Decode(data.Span, CancellationToken.None);
        }
        catch (InvalidDataException)
        {
            throw;
        }
        catch (Exception ex)
        {
            throw new InvalidDataException("Failed to decode JPEG 2000 image.", ex);
        }

        var frame = ToFrame(source, options?.Format ?? PixelFormat.Rgba32);

        return ApplyOptions(frame, options ?? new ImageDecodeOptions());
    }

    /// <summary>读取文件头信息</summary>
    /// <param name="data">图像数据</param>
    /// <param name="info">解析得到的文件头信息</param>
    /// <returns>解析成功时返回 true</returns>
    public override Boolean TryReadInfo(ReadOnlySpan<Byte> data, out ImageFileInfo info)
    {
        info = null;
        if (data.IsEmpty) return false;

        try
        {
            var source = Sdcb.SimdCodecs.Jpeg2000.Jpeg2000Decoder.ReadInfo(data);
            if (source.Width <= 0 || source.Height <= 0) return false;

            info = new ImageFileInfo(source.Width, source.Height, IsJp2(data) ? "JP2" : "J2K", 1, source.BitDepth);

            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }
    #endregion

    #region 辅助
    private static Boolean IsJp2(ReadOnlySpan<Byte> data) => Sdcb.SimdCodecs.Jpeg2000.Jpeg2000Decoder.IsJp2(data);

    /// <summary>把 Sdcb 的分量图像转换为 RGBA32 或 RGBA64</summary>
    /// <param name="source">解码结果</param>
    /// <param name="targetFormat">目标像素格式</param>
    /// <returns>图像帧</returns>
    private static ImageFrame ToFrame(Jpeg2000Image source, PixelFormat targetFormat)
    {
        var width = source.Width;
        var height = source.Height;
        var components = source.Components;
        if (width <= 0 || height <= 0 || components <= 0) throw new InvalidDataException("Invalid JPEG 2000 image size.");

        if (SdcbManagedCodec.IsWide(targetFormat)) return ToWideFrame(source, width, height, components);

        var samples = source.To8Bit();
        var length = width * height * components;
        if (samples.Length < length) throw new InvalidDataException("Truncated JPEG 2000 pixel buffer.");

        var frame = new ImageFrame(width, height, PixelFormat.Rgba32);
        var span = frame.GetPixelSpan();
        var channels = source.Channels;

        for (Int32 i = 0, p = 0; i < width * height; i++, p += 4)
        {
            if (components == 1)
            {
                var gray = samples[i];
                span[p] = gray;
                span[p + 1] = gray;
                span[p + 2] = gray;
                span[p + 3] = 255;
                continue;
            }

            Byte r = 0, g = 0, b = 0, a = 255;
            var offset = i * components;
            for (var c = 0; c < components; c++)
            {
                var value = samples[offset + c];
                var type = GetChannelType(channels, c, components);
                switch (type)
                {
                    case Jp2ChannelType.Colour:
                        var association = GetAssociation(channels, c);
                        if (association <= 1) r = value;
                        else if (association == 2) g = value;
                        else b = value;
                        break;
                    case Jp2ChannelType.Opacity:
                    case Jp2ChannelType.PremultipliedOpacity:
                        a = value;
                        break;
                }
            }

            span[p] = r;
            span[p + 1] = g;
            span[p + 2] = b;
            span[p + 3] = a;
        }

        return frame;
    }

    /// <summary>把分量样本扩展到 16 位 RGBA64</summary>
    /// <param name="source">解码结果</param>
    /// <param name="width">宽度</param>
    /// <param name="height">高度</param>
    /// <param name="components">分量数</param>
    /// <returns>RGBA64 图像帧</returns>
    private static ImageFrame ToWideFrame(Jpeg2000Image source, Int32 width, Int32 height, Int32 components)
    {
        var samples = source.Samples;
        var length = width * height * components;
        if (samples.Length < length) throw new InvalidDataException("Truncated JPEG 2000 pixel buffer.");

        var frame = new ImageFrame(width, height, PixelFormat.Rgba64);
        var span = MemoryMarshal.Cast<Byte, UInt16>(frame.GetPixelSpan());
        var channels = source.Channels;
        var max = source.BitDepth >= 16 ? 65535 : (1 << source.BitDepth) - 1;
        if (max <= 0) max = 65535;

        UInt16 Scale(UInt16 value) => max == 65535 ? value : (UInt16)(((Int64)value * 65535 + max / 2) / max);

        for (Int32 i = 0, p = 0; i < width * height; i++, p += 4)
        {
            if (components == 1)
            {
                var gray = Scale(samples[i]);
                span[p] = gray;
                span[p + 1] = gray;
                span[p + 2] = gray;
                span[p + 3] = 65535;
                continue;
            }

            UInt16 r = 0, g = 0, b = 0, a = 65535;
            var offset = i * components;
            for (var c = 0; c < components; c++)
            {
                var value = Scale(samples[offset + c]);
                var type = GetChannelType(channels, c, components);
                switch (type)
                {
                    case Jp2ChannelType.Colour:
                        var association = GetAssociation(channels, c);
                        if (association <= 1) r = value;
                        else if (association == 2) g = value;
                        else b = value;
                        break;
                    case Jp2ChannelType.Opacity:
                    case Jp2ChannelType.PremultipliedOpacity:
                        a = value;
                        break;
                }
            }

            span[p] = r;
            span[p + 1] = g;
            span[p + 2] = b;
            span[p + 3] = a;
        }

        return frame;
    }

    private static Jp2ChannelType GetChannelType(IReadOnlyList<Jp2Channel> channels, Int32 index, Int32 components)
    {
        if (channels != null && index < channels.Count) return channels[index].Type;

        // 裸 J2K 没有 cdef，按最常见约定解释：前三分量彩色，第四分量透明
        return components switch
        {
            2 when index == 1 => Jp2ChannelType.Opacity,
            >= 4 when index == 3 => Jp2ChannelType.Opacity,
            _ => Jp2ChannelType.Colour,
        };
    }

    private static Int32 GetAssociation(IReadOnlyList<Jp2Channel> channels, Int32 index)
    {
        if (channels != null && index < channels.Count) return channels[index].Association;

        return index + 1;
    }
    #endregion
}
#endif
