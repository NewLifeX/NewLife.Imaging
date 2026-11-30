using System.Text;

namespace NewLife.Imaging.Native;

/// <summary>把 EXIF/XMP/IPTC/ICC/COM 段注入已编码的 JPEG</summary>
/// <remarks>libjpeg-turbo 的简单 API 不写应用段；在 SOI 之后插入 APP1/APP13/APP2/COM，保持像素数据不变。</remarks>
internal static class JpegMetadataInjector
{
    private static readonly Byte[] _exifPrefix = [0x45, 0x78, 0x69, 0x66, 0, 0];
    private static readonly Byte[] _xmpPrefix = Encoding.ASCII.GetBytes("http://ns.adobe.com/xap/1.0/\0");
    private static readonly Byte[] _photoshopPrefix = Encoding.ASCII.GetBytes("Photoshop 3.0\0");
    private static readonly Byte[] _iccPrefix = Encoding.ASCII.GetBytes("ICC_PROFILE\0");

    public static Byte[] Inject(Byte[] jpeg, ImageMetadata metadata)
    {
        if (jpeg == null || jpeg.Length < 2 || jpeg[0] != 0xFF || jpeg[1] != 0xD8) return jpeg;
        if (metadata == null) return jpeg;

        using var output = new MemoryStream(jpeg.Length + 1024);
        output.Write(jpeg, 0, 2);

        if (metadata.Exif is { Length: > 0 }) WriteMarker(output, 0xE1, Combine(_exifPrefix, metadata.Exif));
        if (metadata.Xmp is { Length: > 0 }) WriteMarker(output, 0xE1, Combine(_xmpPrefix, metadata.Xmp));
        if (metadata.Iptc is { Length: > 0 }) WriteMarker(output, 0xED, Combine(_photoshopPrefix, metadata.Iptc));
        if (metadata.IccProfile is { Length: > 0 }) WriteIcc(output, metadata.IccProfile);
        if (!String.IsNullOrEmpty(metadata.Comment)) WriteMarker(output, 0xFE, Encoding.UTF8.GetBytes(metadata.Comment));

        output.Write(jpeg, 2, jpeg.Length - 2);

        return output.ToArray();
    }

    private static void WriteIcc(Stream output, Byte[] profile)
    {
        const Int32 maxChunk = 65519;
        var count = (profile.Length + maxChunk - 1) / maxChunk;
        for (var i = 0; i < count; i++)
        {
            var offset = i * maxChunk;
            var length = Math.Min(maxChunk, profile.Length - offset);
            var payload = new Byte[14 + length];
            _iccPrefix.CopyTo(payload, 0);
            payload[12] = (Byte)(i + 1);
            payload[13] = (Byte)count;
            Array.Copy(profile, offset, payload, 14, length);
            WriteMarker(output, 0xE2, payload);
        }
    }

    private static void WriteMarker(Stream output, Byte marker, ReadOnlySpan<Byte> payload)
    {
        if (payload.Length + 2 > 65535) throw new ArgumentException("JPEG metadata segment is too large", nameof(payload));

        output.WriteByte(0xFF);
        output.WriteByte(marker);
        output.WriteByte((Byte)((payload.Length + 2) >> 8));
        output.WriteByte((Byte)(payload.Length + 2));
        output.Write(payload);
    }

    private static Byte[] Combine(Byte[] prefix, Byte[] value)
    {
        var result = new Byte[prefix.Length + value.Length];
        prefix.CopyTo(result, 0);
        value.CopyTo(result, prefix.Length);

        return result;
    }
}
