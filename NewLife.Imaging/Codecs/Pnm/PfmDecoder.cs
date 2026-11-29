using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;

namespace NewLife.Imaging.Codecs.Pnm;

/// <summary>PFM 浮点 Netpbm 解码器</summary>
/// <remarks>
/// 支持 <c>Pf</c> 灰度与 <c>PF</c> 彩色，按头中的 scale 正负判断字节序；
/// PFM 约定栅格从下到上存储，解码后翻转为正常的自上而下行序。
/// </remarks>
internal static class PfmDecoder
{
    /// <summary>检查数据是否为 PFM</summary>
    /// <param name="data">待检测数据</param>
    /// <returns>是 PFM 时返回 true</returns>
    public static Boolean CanDecode(ReadOnlySpan<Byte> data) =>
        data.Length >= 2 && data[0] == (Byte)'P' && data[1] is (Byte)'f' or (Byte)'F';

    /// <summary>读取 PFM 文件头信息</summary>
    /// <param name="data">PFM 数据</param>
    /// <param name="info">解析得到的文件头信息</param>
    /// <returns>解析成功时返回 true</returns>
    public static Boolean TryReadInfo(ReadOnlySpan<Byte> data, out ImageFileInfo info)
    {
        info = null;
        if (!TryReadHeader(data, out var header)) return false;

        info = new ImageFileInfo(header.Width, header.Height, "PFM", 1, 32, header.Bands);
        return true;
    }

    /// <summary>解码 PFM 数据</summary>
    /// <param name="data">PFM 数据</param>
    /// <returns>浮点图像帧</returns>
    public static ImageFrame Decode(ReadOnlySpan<Byte> data)
    {
        if (!TryReadHeader(data, out var header)) throw new InvalidDataException("Not a PFM file.");

        var frame = new ImageFrame(
            header.Width,
            header.Height,
            header.Bands == 3 ? PixelFormat.RgbFloat32 : PixelFormat.GrayFloat32);

        var rowBytes = header.Width * header.Bands * 4;
        var required = (Int64)rowBytes * header.Height;
        if (header.RasterOffset < 0 || header.RasterOffset + required > data.Length) throw new InvalidDataException("The PFM raster is truncated.");

        for (var y = 0; y < header.Height; y++)
        {
            var source = data.Slice(header.RasterOffset + y * rowBytes, rowBytes);
            var destination = MemoryMarshal.Cast<Byte, Single>(frame.GetRowSpan(header.Height - 1 - y));
            for (var i = 0; i < destination.Length; i++)
                destination[i] = ReadSingle(source, i * 4, header.LittleEndian);
        }

        return frame;
    }

    private static Boolean TryReadHeader(ReadOnlySpan<Byte> data, out PfmHeader header)
    {
        header = default;
        if (!CanDecode(data)) return false;

        var position = 2;
        var bands = data[1] == (Byte)'F' ? 3 : 1;
        if (!TryReadToken(data, ref position, out var widthToken) ||
            !TryReadToken(data, ref position, out var heightToken) ||
            !TryReadToken(data, ref position, out var scaleToken))
            return false;

        if (!Int32.TryParse(widthToken, NumberStyles.Integer, CultureInfo.InvariantCulture, out var width) ||
            !Int32.TryParse(heightToken, NumberStyles.Integer, CultureInfo.InvariantCulture, out var height) ||
            !Single.TryParse(scaleToken, NumberStyles.Float, CultureInfo.InvariantCulture, out var scale))
            return false;

        if (width <= 0 || height <= 0 || scale == 0 || (Int64)width * height * bands * 4 > Int32.MaxValue) return false;

        SkipWhitespace(data, ref position);
        if (position >= data.Length) return false;

        header = new PfmHeader(width, height, bands, scale < 0, position);
        return true;
    }

    private static Boolean TryReadToken(ReadOnlySpan<Byte> data, ref Int32 position, out String token)
    {
        token = null;
        SkipWhitespaceAndComments(data, ref position);
        if (position >= data.Length) return false;

        var start = position;
        while (position < data.Length && !IsWhitespace(data[position]) && data[position] != (Byte)'#') position++;
        if (position == start) return false;

        token = EncodingCompat.GetString(Encoding.ASCII, data.Slice(start, position - start));
        return true;
    }

    private static void SkipWhitespaceAndComments(ReadOnlySpan<Byte> data, ref Int32 position)
    {
        while (position < data.Length)
        {
            if (IsWhitespace(data[position]))
            {
                position++;
                continue;
            }

            if (data[position] == (Byte)'#')
            {
                while (position < data.Length && data[position] != (Byte)'\n') position++;
                continue;
            }

            break;
        }
    }

    private static void SkipWhitespace(ReadOnlySpan<Byte> data, ref Int32 position)
    {
        if (position >= data.Length) return;

        // PFM 头只允许一个分隔符；Windows 文本编辑器常见 CRLF，需要整体跳过
        if (data[position] == (Byte)'\r' && position + 1 < data.Length && data[position + 1] == (Byte)'\n')
            position += 2;
        else if (IsWhitespace(data[position]))
            position++;
    }

    private static Boolean IsWhitespace(Byte value) => value is (Byte)' ' or (Byte)'\t' or (Byte)'\r' or (Byte)'\n' or (Byte)'\f';

    private static Single ReadSingle(ReadOnlySpan<Byte> data, Int32 offset, Boolean littleEndian)
    {
        if (littleEndian) return MemoryMarshal.Read<Single>(data.Slice(offset, 4));

        Span<Byte> reversed = stackalloc Byte[4];
        reversed[0] = data[offset + 3];
        reversed[1] = data[offset + 2];
        reversed[2] = data[offset + 1];
        reversed[3] = data[offset];
        return MemoryMarshal.Read<Single>(reversed);
    }

    private readonly struct PfmHeader
    {
        public readonly Int32 Width;
        public readonly Int32 Height;
        public readonly Int32 Bands;
        public readonly Boolean LittleEndian;
        public readonly Int32 RasterOffset;

        public PfmHeader(Int32 width, Int32 height, Int32 bands, Boolean littleEndian, Int32 rasterOffset)
        {
            Width = width;
            Height = height;
            Bands = bands;
            LittleEndian = littleEndian;
            RasterOffset = rasterOffset;
        }
    }
}
