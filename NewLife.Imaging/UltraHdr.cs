using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Text;

using NewLife.Imaging.Codecs;
using NewLife.Imaging.Codecs.Jpeg;
using NewLife.Imaging.Processing;

namespace NewLife.Imaging;

/// <summary>Ultra HDR JPEG 增益图参数</summary>
/// <remarks>增益图是一张内嵌的灰度 JPEG，参数来自 XMP 的 hdrgm 命名空间；主图仍按普通 JPEG 解码。</remarks>
public sealed class UltraHdrGainMap
{
    /// <summary>内嵌增益图 JPEG 字节</summary>
    public Byte[] GainMap { get; set; }

    /// <summary>增益图最小对数增益</summary>
    public Double GainMapMin { get; set; }

    /// <summary>增益图最大对数增益</summary>
    public Double GainMapMax { get; set; } = 1;

    /// <summary>增益图 Gamma</summary>
    public Double Gamma { get; set; } = 1;

    /// <summary>SDR 偏移</summary>
    public Double OffsetSdr { get; set; }

    /// <summary>HDR 偏移</summary>
    public Double OffsetHdr { get; set; }

    /// <summary>HDR 最小容量</summary>
    public Double HdrCapacityMin { get; set; }

    /// <summary>HDR 最大容量</summary>
    public Double HdrCapacityMax { get; set; } = 1;

    /// <summary>XMP 中的 hdrgm 版本</summary>
    public String Version { get; set; }
}

/// <summary>Ultra HDR JPEG 辅助方法</summary>
public static class UltraHdr
{
    private static readonly Byte[] _xmpPrefix = Encoding.ASCII.GetBytes("http://ns.adobe.com/xap/1.0/\0");
    private static readonly Byte[] _mpfPrefix = "MPF\0"u8.ToArray();

    /// <summary>尝试读取 Ultra HDR 增益图与参数</summary>
    /// <param name="data">JPEG 数据</param>
    /// <param name="gainMap">读取到的增益图信息</param>
    /// <returns>是 Ultra HDR JPEG 时返回 true</returns>
    public static Boolean TryRead(ReadOnlySpan<Byte> data, out UltraHdrGainMap gainMap)
    {
        gainMap = null;
        if (data.Length < 4 || data[0] != 0xFF || data[1] != 0xD8) return false;

        var result = new UltraHdrGainMap();
        var position = 2;
        while (position + 3 < data.Length)
        {
            if (data[position] != 0xFF) break;
            while (position < data.Length && data[position] == 0xFF) position++;
            if (position >= data.Length) break;

            var marker = data[position++];
            if (marker == 0xD9 || marker == 0xDA) break;
            if (position + 2 > data.Length) break;

            var length = BinaryPrimitives.ReadUInt16BigEndian(data.Slice(position, 2));
            if (length < 2 || position + length > data.Length) break;

            var payloadStart = position + 2;
            var payload = data.Slice(payloadStart, length - 2);
            if (marker == 0xE1 && StartsWith(payload, _xmpPrefix)) ParseXmp(payload[_xmpPrefix.Length..], result);
            else if (marker == 0xE2 && StartsWith(payload, _mpfPrefix)) TryReadMpf(data, payloadStart, payload, result);

            position += length;
        }

        if (result.GainMap == null || result.Version.IsNullOrEmpty()) return false;

        gainMap = result;
        return true;
    }

    /// <summary>把 SDR 主图与 HDR 参考图编码为 Ultra HDR JPEG</summary>
    /// <param name="sdr">SDR 主图</param>
    /// <param name="hdr">HDR 参考图，尺寸必须与 SDR 相同</param>
    /// <param name="options">增益图参数；为空时自动计算最小/最大对数增益</param>
    /// <param name="quality">主图 JPEG 质量，取值 1 到 100</param>
    /// <returns>带内嵌增益图的 Ultra HDR JPEG</returns>
    public static Byte[] Encode(ImageFrame sdr, ImageFrame hdr, UltraHdrGainMap options = null, Int32 quality = 95)
    {
        if (sdr == null) throw new ArgumentNullException(nameof(sdr));
        if (hdr == null) throw new ArgumentNullException(nameof(hdr));
        if (sdr.Width != hdr.Width || sdr.Height != hdr.Height) throw new ArgumentException("SDR and HDR frames must have the same size.", nameof(hdr));

        var width = sdr.Width;
        var height = sdr.Height;
        var source = sdr.Format == PixelFormat.Rgba32 ? sdr : ImageProcessor.Convert(sdr, PixelFormat.Rgba32);
        var high = hdr.Format == PixelFormat.RgbaFloat32 ? hdr : ImageProcessor.Convert(hdr, PixelFormat.RgbaFloat32);
        var sourcePixels = source.GetPixelSpan();
        var highPixels = MemoryMarshal.Cast<Byte, Single>(high.GetPixelSpan());

        var logs = new Double[width * height];
        var min = Double.MaxValue;
        var max = Double.MinValue;
        for (var y = 0; y < height; y++)
        {
            var sourceRow = y * source.Stride;
            for (var x = 0; x < width; x++)
            {
                ImagePixels.Read(sourcePixels, sourceRow + x * 4, PixelFormat.Rgba32, out var r, out var g, out var b, out _);
                var sdrLuma = (0.2126 * r + 0.7152 * g + 0.0722 * b) / 255.0;
                var offset = (y * width + x) * 4;
                var hdrLuma = 0.2126 * highPixels[offset] + 0.7152 * highPixels[offset + 1] + 0.0722 * highPixels[offset + 2];
                var log = sdrLuma <= 1e-6 || hdrLuma <= 1e-6 ? 0 : Math.Log(hdrLuma / sdrLuma, 2);
                logs[y * width + x] = log;
                if (log < min) min = log;
                if (log > max) max = log;
            }
        }

        var parameters = options ?? new UltraHdrGainMap();
        if (parameters.Version.IsNullOrEmpty()) parameters.Version = "1.0";
        if (min == Double.MaxValue)
        {
            min = 0;
            max = 1;
        }
        if (parameters.GainMapMin == 0 && parameters.GainMapMax == 1) parameters.GainMapMin = min;
        if (parameters.GainMapMax == 1 && parameters.GainMapMin == min) parameters.GainMapMax = Math.Max(max, min + 1e-6);
        if (parameters.GainMapMax <= parameters.GainMapMin) parameters.GainMapMax = parameters.GainMapMin + 1;

        var gainImage = new ImageFrame(width, height, PixelFormat.Gray8);
        var gainPixels = gainImage.GetPixelSpan();
        var gainGamma = parameters.Gamma <= 0 ? 1 : parameters.Gamma;
        var range = parameters.GainMapMax - parameters.GainMapMin;
        for (var i = 0; i < logs.Length; i++)
        {
            var normalized = (logs[i] - parameters.GainMapMin) / range;
            if (normalized < 0) normalized = 0;
            else if (normalized > 1) normalized = 1;
            if (gainGamma != 1) normalized = Math.Pow(normalized, 1 / gainGamma);
            gainPixels[i] = (Byte)Math.Round(normalized * 255);
        }

        var jpeg = new JpegCodec();
        var baseJpeg = jpeg.Encode(source, quality);
        var gainJpeg = jpeg.Encode(gainImage, quality);
        parameters.GainMap = gainJpeg;

        var xmp = Encoding.UTF8.GetBytes($"<x:xmpmeta xmlns:x=\"adobe:ns:meta/\"><rdf:RDF xmlns:rdf=\"http://www.w3.org/1999/02/22-rdf-syntax-ns#\"><rdf:Description xmlns:hdrgm=\"http://ns.adobe.com/hdr-gain-map/1.0/\" hdrgm:Version=\"{parameters.Version}\" hdrgm:GainMapMin=\"{parameters.GainMapMin.ToString(System.Globalization.CultureInfo.InvariantCulture)}\" hdrgm:GainMapMax=\"{parameters.GainMapMax.ToString(System.Globalization.CultureInfo.InvariantCulture)}\" hdrgm:Gamma=\"{parameters.Gamma.ToString(System.Globalization.CultureInfo.InvariantCulture)}\" hdrgm:OffsetSDR=\"{parameters.OffsetSdr.ToString(System.Globalization.CultureInfo.InvariantCulture)}\" hdrgm:OffsetHDR=\"{parameters.OffsetHdr.ToString(System.Globalization.CultureInfo.InvariantCulture)}\" hdrgm:HDRCapacityMin=\"{parameters.HdrCapacityMin.ToString(System.Globalization.CultureInfo.InvariantCulture)}\" hdrgm:HDRCapacityMax=\"{parameters.HdrCapacityMax.ToString(System.Globalization.CultureInfo.InvariantCulture)}\"/></rdf:RDF></x:xmpmeta>");
        var xmpSegment = BuildSegment(0xE1, [.. Encoding.ASCII.GetBytes("http://ns.adobe.com/xap/1.0/\0"), .. xmp]);
        var mpfLength = 4 + 4 + 78;
        var prefixLength = 2 + xmpSegment.Length + mpfLength;
        var tiffStart = 2 + xmpSegment.Length + 8;
        var secondaryAbsolute = prefixLength + baseJpeg.Length - 2;
        var secondaryOffset = secondaryAbsolute - tiffStart;
        var mpfSegment = BuildMpf(baseJpeg.Length, gainJpeg.Length, secondaryOffset);

        var output = new Byte[prefixLength + baseJpeg.Length - 2 + gainJpeg.Length];
        var position = 0;
        output[position++] = 0xFF;
        output[position++] = 0xD8;
        xmpSegment.CopyTo(output, position);
        position += xmpSegment.Length;
        mpfSegment.CopyTo(output, position);
        position += mpfSegment.Length;
        baseJpeg.AsSpan(2).CopyTo(output.AsSpan(position));
        position += baseJpeg.Length - 2;
        gainJpeg.CopyTo(output, position);

        return output;
    }

    /// <summary>把 Ultra HDR JPEG 重建为线性 HDR 浮点帧</summary>
    /// <param name="data">JPEG 数据</param>
    /// <returns>RGBA 浮点帧；不是 Ultra HDR 时返回普通 SDR 帧</returns>
    public static ImageFrame DecodeHdr(ReadOnlySpan<Byte> data)
    {
        if (!TryRead(data, out var gainMap))
        {
            var sdr = JpegDecoder.Decode(data.ToArray(), PixelFormat.Rgba32, null, false);
            return ImageProcessor.Convert(sdr, PixelFormat.RgbaFloat32);
        }

        var baseFrame = JpegDecoder.Decode(data.ToArray(), PixelFormat.Rgba32, null, false);
        if (baseFrame.Format != PixelFormat.Rgba32) baseFrame = ImageProcessor.Convert(baseFrame, PixelFormat.Rgba32);
        var map = JpegDecoder.Decode(gainMap.GainMap, PixelFormat.Gray8, null, false);
        if (map.Width != baseFrame.Width || map.Height != baseFrame.Height)
            map = ImageProcessor.Resize(map, baseFrame.Width, baseFrame.Height);

        var width = baseFrame.Width;
        var height = baseFrame.Height;
        var output = new ImageFrame(width, height, PixelFormat.RgbaFloat32);
        var sourcePixels = baseFrame.GetPixelSpan();
        var gainPixels = map.GetPixelSpan();
        var target = MemoryMarshal.Cast<Byte, Single>(output.GetPixelSpan());

        var logMin = gainMap.GainMapMin;
        var logMax = gainMap.GainMapMax;
        var gamma = gainMap.Gamma <= 0 ? 1 : gainMap.Gamma;
        for (var y = 0; y < height; y++)
        {
            var sourceRow = y * baseFrame.Stride;
            var gainRow = y * map.Stride;
            for (var x = 0; x < width; x++)
            {
                ImagePixels.Read(sourcePixels, sourceRow + x * 4, PixelFormat.Rgba32, out var r, out var g, out var b, out _);
                var value = gainPixels[gainRow + x] / 255.0;
                if (gamma != 1) value = Math.Pow(value, gamma);
                var factor = Math.Pow(2, logMin + value * (logMax - logMin));
                var offset = (y * width + x) * 4;
                target[offset] = (Single)(r / 255.0 * factor);
                target[offset + 1] = (Single)(g / 255.0 * factor);
                target[offset + 2] = (Single)(b / 255.0 * factor);
                target[offset + 3] = 1;
            }
        }

        return output;
    }

    private static void ParseXmp(ReadOnlySpan<Byte> xmp, UltraHdrGainMap result)
    {
        var text = Encoding.UTF8.GetString(xmp.ToArray());
        result.Version = GetAttribute(text, "hdrgm:Version");
        if (result.Version.IsNullOrEmpty()) return;

        result.GainMapMin = GetDouble(text, "hdrgm:GainMapMin", result.GainMapMin);
        result.GainMapMax = GetDouble(text, "hdrgm:GainMapMax", result.GainMapMax);
        result.Gamma = GetDouble(text, "hdrgm:Gamma", result.Gamma);
        result.OffsetSdr = GetDouble(text, "hdrgm:OffsetSDR", result.OffsetSdr);
        result.OffsetHdr = GetDouble(text, "hdrgm:OffsetHDR", result.OffsetHdr);
        result.HdrCapacityMin = GetDouble(text, "hdrgm:HDRCapacityMin", result.HdrCapacityMin);
        result.HdrCapacityMax = GetDouble(text, "hdrgm:HDRCapacityMax", result.HdrCapacityMax);
    }

    private static void TryReadMpf(ReadOnlySpan<Byte> data, Int32 payloadStart, ReadOnlySpan<Byte> payload, UltraHdrGainMap result)
    {
        if (payload.Length < 12) return;

        var tiff = payload[4..];
        var little = tiff[0] == 'I' && tiff[1] == 'I';
        var big = tiff[0] == 'M' && tiff[1] == 'M';
        if (!little && !big) return;
        if (ReadU16(tiff, 2, little) != 42) return;

        var ifd = (Int32)ReadU32(tiff, 4, little);
        if (ifd < 0 || ifd + 2 > tiff.Length) return;
        var count = ReadU16(tiff, ifd, little);
        var entries = ifd + 2;
        var entryOffset = -1;
        var entryCount = 0;
        for (var i = 0; i < count; i++)
        {
            var offset = entries + i * 12;
            if (offset + 12 > tiff.Length) return;
            if (ReadU16(tiff, offset, little) != 0xB002) continue;

            entryCount = (Int32)ReadU32(tiff, offset + 4, little);
            entryOffset = (Int32)ReadU32(tiff, offset + 8, little);
        }

        if (entryOffset < 0 || entryCount < 32 || entryOffset + entryCount > tiff.Length) return;

        // MPEntry 固定使用大端；第二个条目的图像偏移相对 TIFF 头
        var size = (Int32)BinaryPrimitives.ReadUInt32BigEndian(tiff.Slice(entryOffset + 16 + 4, 4));
        var offsetValue = (Int32)BinaryPrimitives.ReadUInt32BigEndian(tiff.Slice(entryOffset + 16 + 8, 4));
        var absolute = payloadStart + 4 + offsetValue;
        if (size <= 0 || absolute < 0 || absolute + size > data.Length) return;

        var image = data.Slice(absolute, size);
        if (image.Length < 2 || image[0] != 0xFF || image[1] != 0xD8) return;

        result.GainMap = image.ToArray();
    }

    private static String GetAttribute(String text, String name)
    {
        var index = text.IndexOf(name, StringComparison.Ordinal);
        if (index < 0) return null;

        var equals = text.IndexOf('=', index + name.Length);
        if (equals < 0) return null;
        var quote = text.IndexOfAny(['"', '\''], equals + 1);
        if (quote < 0) return null;
        var end = text.IndexOf(text[quote], quote + 1);
        if (end < 0) return null;

        return text.Substring(quote + 1, end - quote - 1);
    }

    private static Double GetDouble(String text, String name, Double fallback)
    {
        var value = GetAttribute(text, name);
        return value != null && Double.TryParse(value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var number) ? number : fallback;
    }

    private static Byte[] BuildSegment(Byte marker, Byte[] payload)
    {
        var data = new Byte[payload.Length + 4];
        data[0] = 0xFF;
        data[1] = marker;
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(2), (UInt16)(payload.Length + 2));
        payload.CopyTo(data, 4);
        return data;
    }

    private static Byte[] BuildMpf(Int32 baseLength, Int32 gainLength, Int32 secondaryOffset)
    {
        var tiff = BuildTiff(baseLength, gainLength, secondaryOffset);
        var payload = new Byte[tiff.Length + 4];
        _mpfPrefix.CopyTo(payload, 0);
        tiff.CopyTo(payload, 4);
        return BuildSegment(0xE2, payload);
    }

    private static Byte[] BuildTiff(Int32 baseLength, Int32 gainLength, Int32 secondaryOffset)
    {
        var data = new Byte[78];
        data[0] = (Byte)'M';
        data[1] = (Byte)'M';
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(2), 42);
        BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(4), 8);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(8), 2);

        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(10), 0xB001);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(12), 4);
        BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(14), 1);
        BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(18), 2);

        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(22), 0xB002);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(24), 7);
        BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(26), 32);
        BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(30), 38);
        BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(34), 0);

        BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(38), 0x00030000);
        BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(42), (UInt32)baseLength);
        BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(46), 0);

        BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(54), 0);
        BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(58), (UInt32)gainLength);
        BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(62), (UInt32)secondaryOffset);
        return data;
    }

    private static Boolean StartsWith(ReadOnlySpan<Byte> data, ReadOnlySpan<Byte> prefix) => data.Length >= prefix.Length && data[..prefix.Length].SequenceEqual(prefix);

    private static Int32 ReadU16(ReadOnlySpan<Byte> data, Int32 offset, Boolean little) => little ? BinaryPrimitives.ReadUInt16LittleEndian(data.Slice(offset, 2)) : BinaryPrimitives.ReadUInt16BigEndian(data.Slice(offset, 2));

    private static UInt32 ReadU32(ReadOnlySpan<Byte> data, Int32 offset, Boolean little) => little ? BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(offset, 4)) : BinaryPrimitives.ReadUInt32BigEndian(data.Slice(offset, 4));
}
