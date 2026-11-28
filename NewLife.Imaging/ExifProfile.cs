using System.Globalization;
using System.IO;
using System.Text;

namespace NewLife.Imaging;

/// <summary>EXIF 标签模型</summary>
/// <remarks>解析 TIFF/EXIF IFD，保留原始标签值，并提供常用相机、曝光与 GPS 字段。</remarks>
public sealed class ExifProfile
{
    private readonly Dictionary<UInt16, Object> _tags = [];
    private readonly Dictionary<UInt16, Object> _ifd0 = [];
    private readonly Dictionary<UInt16, Object> _exif = [];
    private readonly Dictionary<UInt16, Object> _gpsTags = [];

    /// <summary>IFD0/Exif 标签</summary>
    public IReadOnlyDictionary<UInt16, Object> Tags => _tags;

    /// <summary>IFD0 标签</summary>
    public IReadOnlyDictionary<UInt16, Object> Ifd0Tags => _ifd0;

    /// <summary>Exif 子 IFD 标签</summary>
    public IReadOnlyDictionary<UInt16, Object> ExifTags => _exif;

    /// <summary>GPS 标签</summary>
    public IReadOnlyDictionary<UInt16, Object> GpsTags => _gpsTags;

    /// <summary>方向</summary>
    public Int32? Orientation => GetInt(0x0112);

    /// <summary>相机制造商</summary>
    public String Make => GetString(0x010F);

    /// <summary>相机型号</summary>
    public String Model => GetString(0x0110);

    /// <summary>软件</summary>
    public String Software => GetString(0x0131);

    /// <summary>拍摄时间</summary>
    public DateTime? DateTimeOriginal => ParseDateTime(GetString(0x9003) ?? GetString(0x0132));

    /// <summary>曝光时间（秒）</summary>
    public Double? ExposureTime => GetDouble(0x829A);

    /// <summary>光圈值</summary>
    public Double? FNumber => GetDouble(0x829D);

    /// <summary>ISO 感光度</summary>
    public Int32? IsoSpeed => GetInt(0x8827);

    /// <summary>焦距（毫米）</summary>
    public Double? FocalLength => GetDouble(0x920A);

    /// <summary>图像宽度</summary>
    public Int32? PixelXDimension => GetInt(0xA002);

    /// <summary>图像高度</summary>
    public Int32? PixelYDimension => GetInt(0xA003);

    /// <summary>GPS 纬度</summary>
    public Double? GpsLatitude => GetGpsCoordinate(1, 2);

    /// <summary>GPS 经度</summary>
    public Double? GpsLongitude => GetGpsCoordinate(3, 4);

    /// <summary>解析 EXIF 原始字节</summary>
    /// <param name="data">不含 Exif\0\0 前缀的 EXIF 数据</param>
    /// <returns>解析结果；数据不合法时返回 null</returns>
    public static ExifProfile Parse(ReadOnlySpan<Byte> data)
    {
        try
        {
            return ParseCore(data);
        }
        catch (Exception ex) when (ex is InvalidDataException || ex is ArgumentException || ex is OverflowException)
        {
            return null;
        }
    }

    private static ExifProfile ParseCore(ReadOnlySpan<Byte> data)
    {
        if (data.Length < 8) throw new InvalidDataException("The EXIF header is truncated.");
        var little = data[0] == 0x49 && data[1] == 0x49;
        if (!little && !(data[0] == 0x4D && data[1] == 0x4D)) throw new InvalidDataException("The EXIF byte order is invalid.");
        if (ReadU16(data, 2, little) != 42) throw new InvalidDataException("The EXIF TIFF signature is invalid.");

        var profile = new ExifProfile();
        var ifd0 = (Int32)ReadU32(data, 4, little);
        var exifIfd = 0;
        var gpsIfd = 0;
        profile.ReadIfd(data, ifd0, little, profile._ifd0, ref exifIfd, ref gpsIfd);
        if (exifIfd > 0) profile.ReadIfd(data, exifIfd, little, profile._exif, ref exifIfd, ref gpsIfd);
        if (gpsIfd > 0) profile.ReadIfd(data, gpsIfd, little, profile._gpsTags, ref exifIfd, ref gpsIfd);

        foreach (var item in profile._ifd0) profile._tags[item.Key] = item.Value;
        foreach (var item in profile._exif) profile._tags[item.Key] = item.Value;

        return profile;
    }

    private void ReadIfd(ReadOnlySpan<Byte> data, Int32 offset, Boolean little, Dictionary<UInt16, Object> tags, ref Int32 exifIfd, ref Int32 gpsIfd)
    {
        if (offset < 0 || offset + 2 > data.Length) throw new InvalidDataException("The EXIF IFD offset is invalid.");
        var count = ReadU16(data, offset, little);
        var position = offset + 2;
        for (var i = 0; i < count; i++)
        {
            if (position + 12 > data.Length) throw new InvalidDataException("The EXIF IFD entry is truncated.");
            var tag = ReadU16(data, position, little);
            var type = ReadU16(data, position + 2, little);
            var valueCount = (Int32)ReadU32(data, position + 4, little);
            var size = TypeSize(type) * valueCount;
            if (size < 0 || size > data.Length) throw new InvalidDataException("The EXIF value is too large.");

            var valueOffset = size <= 4 ? position + 8 : (Int32)ReadU32(data, position + 8, little);
            if (valueOffset < 0 || valueOffset + size > data.Length) throw new InvalidDataException("The EXIF value is truncated.");

            var value = ReadValue(data.Slice(valueOffset, size), type, valueCount, little);
            if (value != null)
            {
                tags[(UInt16)tag] = value;
                if (tag == 0x8769 && value is Int32 e) exifIfd = e;
                if (tag == 0x8825 && value is Int32 g) gpsIfd = g;
            }
            position += 12;
        }
    }

    private static Object ReadValue(ReadOnlySpan<Byte> data, Int32 type, Int32 count, Boolean little)
    {
        switch (type)
        {
            case 1:
            case 7:
                return data.ToArray();
            case 2:
                return Encoding.ASCII.GetString(data).TrimEnd('\0');
            case 3:
                return ReadNumbers(data, count, little, 2, false);
            case 4:
                return ReadNumbers(data, count, little, 4, false);
            case 6:
                return ReadNumbers(data, count, little, 1, true);
            case 8:
                return ReadNumbers(data, count, little, 2, true);
            case 9:
                return ReadNumbers(data, count, little, 4, true);
            case 5:
            case 10:
                return ReadRationals(data, count, little, type == 10);
            default:
                return null;
        }
    }

    private static Object ReadNumbers(ReadOnlySpan<Byte> data, Int32 count, Boolean little, Int32 size, Boolean signed)
    {
        if (count == 1) return ReadNumber(data, 0, little, size, signed);

        var values = new Int32[count];
        for (var i = 0; i < count; i++) values[i] = ReadNumber(data, i * size, little, size, signed);

        return values;
    }

    private static Int32 ReadNumber(ReadOnlySpan<Byte> data, Int32 offset, Boolean little, Int32 size, Boolean signed)
    {
        if (size == 1) return signed ? (SByte)data[offset] : data[offset];
        if (size == 2)
        {
            var value = ReadU16(data, offset, little);
            return signed ? (Int16)value : value;
        }

        var number = (Int32)ReadU32(data, offset, little);
        return number;
    }

    private static Object ReadRationals(ReadOnlySpan<Byte> data, Int32 count, Boolean little, Boolean signed)
    {
        if (count == 1)
        {
            var numerator = signed ? (Int32)ReadU32(data, 0, little) : (Int32)ReadU32(data, 0, little);
            var denominator = signed ? (Int32)ReadU32(data, 4, little) : (Int32)ReadU32(data, 4, little);
            return denominator == 0 ? 0D : (Double)numerator / denominator;
        }

        var values = new Double[count];
        for (var i = 0; i < count; i++)
        {
            var offset = i * 8;
            var numerator = (Int32)ReadU32(data, offset, little);
            var denominator = (Int32)ReadU32(data, offset + 4, little);
            values[i] = denominator == 0 ? 0D : (Double)numerator / denominator;
        }

        return values;
    }

    /// <summary>设置 IFD0 标签</summary>
    /// <param name="tag">标签编号</param>
    /// <param name="value">标签值；传 null 删除</param>
    public void SetTag(UInt16 tag, Object value)
    {
        if (value == null)
        {
            _ifd0.Remove(tag);
            _tags.Remove(tag);
        }
        else
        {
            _ifd0[tag] = value;
            _tags[tag] = value;
        }
    }

    /// <summary>设置 Exif 子 IFD 标签</summary>
    /// <param name="tag">标签编号</param>
    /// <param name="value">标签值；传 null 删除</param>
    public void SetExifTag(UInt16 tag, Object value)
    {
        if (value == null)
        {
            _exif.Remove(tag);
            _tags.Remove(tag);
        }
        else
        {
            _exif[tag] = value;
            _tags[tag] = value;
        }
    }

    /// <summary>设置 GPS 标签</summary>
    /// <param name="tag">标签编号</param>
    /// <param name="value">标签值；传 null 删除</param>
    public void SetGpsTag(UInt16 tag, Object value)
    {
        if (value == null)
            _gpsTags.Remove(tag);
        else
            _gpsTags[tag] = value;
    }

    /// <summary>序列化为 TIFF/EXIF 字节</summary>
    /// <returns>不含 Exif\0\0 前缀的 EXIF 数据</returns>
    public Byte[] ToByteArray()
    {
        var ifd0 = new Dictionary<UInt16, Object>();
        foreach (var item in _ifd0)
        {
            if (item.Key != 0x8769 && item.Key != 0x8825) ifd0[item.Key] = item.Value;
        }
        var exif = new Dictionary<UInt16, Object>(_exif);
        var gps = new Dictionary<UInt16, Object>(_gpsTags);

        var probe0 = BuildIfd(ifd0, 8, exif.Count > 0 ? 1 : 0, gps.Count > 0 ? 1 : 0);
        var exifOffset = exif.Count > 0 ? 8 + probe0.Length : 0;
        var probeExif = exif.Count > 0 ? BuildIfd(exif, exifOffset, 0, 0) : [];
        var gpsOffset = gps.Count > 0 ? 8 + probe0.Length + probeExif.Length : 0;
        var ifd0Data = BuildIfd(ifd0, 8, exifOffset, gpsOffset);
        var exifData = exif.Count > 0 ? BuildIfd(exif, 8 + ifd0Data.Length, 0, 0) : [];
        var gpsData = gps.Count > 0 ? BuildIfd(gps, 8 + ifd0Data.Length + exifData.Length, 0, 0) : [];

        var result = new Byte[8 + ifd0Data.Length + exifData.Length + gpsData.Length];
        result[0] = (Byte)'I';
        result[1] = (Byte)'I';
        result[2] = 42;
        result[3] = 0;
        result[4] = 8;
        ifd0Data.CopyTo(result, 8);
        if (exifData.Length > 0) exifData.CopyTo(result, 8 + ifd0Data.Length);
        if (gpsData.Length > 0) gpsData.CopyTo(result, 8 + ifd0Data.Length + exifData.Length);

        return result;
    }

    private static Byte[] BuildIfd(Dictionary<UInt16, Object> tags, Int32 ifdOffset, Int32 exifOffset, Int32 gpsOffset)
    {
        var entries = new List<(UInt16 Tag, Int32 Type, Int32 Count, Byte[] Data)>();
        foreach (var item in tags)
        {
            var type = GetType(item.Key, item.Value);
            var data = EncodeValue(type, item.Value, out var count);
            entries.Add((item.Key, type, count, data));
        }
        if (exifOffset > 0) entries.Add((0x8769, 4, 1, BitConverter.GetBytes(exifOffset)));
        if (gpsOffset > 0) entries.Add((0x8825, 4, 1, BitConverter.GetBytes(gpsOffset)));
        entries.Sort((a, b) => a.Tag.CompareTo(b.Tag));

        var dataOffset = ifdOffset + 2 + entries.Count * 12 + 4;
        using var body = new MemoryStream();
        var buffer = new Byte[4];
        Write16(body, entries.Count);
        foreach (var entry in entries)
        {
            Write16(body, entry.Tag);
            Write16(body, entry.Type);
            Write32(body, entry.Count);
            if (entry.Data.Length <= 4)
            {
                body.Write(entry.Data, 0, entry.Data.Length);
                for (var i = entry.Data.Length; i < 4; i++) body.WriteByte(0);
            }
            else
            {
                Write32(body, dataOffset);
                dataOffset += entry.Data.Length;
                if ((entry.Data.Length & 1) == 1) dataOffset++;
            }
        }
        Write32(body, 0);

        foreach (var entry in entries)
        {
            if (entry.Data.Length <= 4) continue;
            body.Write(entry.Data, 0, entry.Data.Length);
            if ((entry.Data.Length & 1) == 1) body.WriteByte(0);
        }

        return body.ToArray();
    }

    private static Int32 GetType(UInt16 tag, Object value)
    {
        if (tag is 0x0112 or 0x8827 or 0xA002 or 0xA003) return 3;
        if (tag is 0x829A or 0x829D or 0x920A) return 5;
        return value switch
        {
            String => 2,
            Byte[] => 7,
            Double => 5,
            Double[] => 5,
            Int32[] => 4,
            _ => 4,
        };
    }

    private static Byte[] EncodeValue(Int32 type, Object value, out Int32 count)
    {
        switch (type)
        {
            case 2:
            {
                var text = Encoding.ASCII.GetBytes((String)value);
                count = text.Length + 1;
                var data = new Byte[count];
                text.CopyTo(data, 0);
                return data;
            }
            case 3:
            {
                var values = value is Int32[] numbers ? numbers : [Convert.ToInt32(value, CultureInfo.InvariantCulture)];
                count = values.Length;
                var data = new Byte[count * 2];
                for (var i = 0; i < count; i++) Write16(data, i * 2, values[i]);
                return data;
            }
            case 5:
            {
                var values = value switch
                {
                    Double number => [number],
                    Double[] array => array,
                    Int32 number => [(Double)number],
                    _ => [Convert.ToDouble(value, CultureInfo.InvariantCulture)],
                };
                count = values.Length;
                var data = new Byte[count * 8];
                for (var i = 0; i < count; i++)
                {
                    var numerator = (UInt32)Math.Max(0, Math.Min(UInt32.MaxValue, Math.Round(values[i] * 1_000_000)));
                    Write32(data, i * 8, (Int32)numerator);
                    Write32(data, i * 8 + 4, 1_000_000);
                }
                return data;
            }
            case 7:
                count = ((Byte[])value).Length;
                return (Byte[])value;
            default:
            {
                var values = value is Int32[] numbers ? numbers : [Convert.ToInt32(value, CultureInfo.InvariantCulture)];
                count = values.Length;
                var data = new Byte[count * 4];
                for (var i = 0; i < count; i++) Write32(data, i * 4, values[i]);
                return data;
            }
        }
    }

    private static void Write16(Stream stream, Int32 value)
    {
        stream.WriteByte((Byte)value);
        stream.WriteByte((Byte)(value >> 8));
    }

    private static void Write32(Stream stream, Int32 value)
    {
        stream.WriteByte((Byte)value);
        stream.WriteByte((Byte)(value >> 8));
        stream.WriteByte((Byte)(value >> 16));
        stream.WriteByte((Byte)(value >> 24));
    }

    private static void Write16(Byte[] data, Int32 offset, Int32 value)
    {
        data[offset] = (Byte)value;
        data[offset + 1] = (Byte)(value >> 8);
    }

    private static void Write32(Byte[] data, Int32 offset, Int32 value)
    {
        data[offset] = (Byte)value;
        data[offset + 1] = (Byte)(value >> 8);
        data[offset + 2] = (Byte)(value >> 16);
        data[offset + 3] = (Byte)(value >> 24);
    }

    private String GetString(UInt16 tag) => _tags.TryGetValue(tag, out var value) ? value as String : null;

    private Int32? GetInt(UInt16 tag)
    {
        if (!_tags.TryGetValue(tag, out var value)) return null;
        if (value is Int32 number) return number;
        if (value is Int32[] array && array.Length > 0) return array[0];
        return null;
    }

    private Double? GetDouble(UInt16 tag)
    {
        if (!_tags.TryGetValue(tag, out var value)) return null;
        if (value is Double number) return number;
        if (value is Int32 integer) return integer;
        if (value is Double[] array && array.Length > 0) return array[0];
        return null;
    }

    private Double? GetGpsCoordinate(UInt16 refTag, UInt16 valueTag)
    {
        if (!_gpsTags.TryGetValue(valueTag, out var value) || value is not Double[] parts || parts.Length < 3) return null;
        if (!_gpsTags.TryGetValue(refTag, out var reference) || reference is not String text || text.Length == 0) return null;

        var result = parts[0] + parts[1] / 60 + parts[2] / 3600;
        return text[0] is 'S' or 'W' ? -result : result;
    }

    private static DateTime? ParseDateTime(String value)
    {
        if (value == null) return null;

        return DateTime.TryParseExact(value, "yyyy:MM:dd HH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.None, out var result)
            ? result
            : null;
    }

    private static Int32 TypeSize(Int32 type) => type switch
    {
        1 or 2 or 6 or 7 => 1,
        3 or 8 => 2,
        4 or 9 or 11 => 4,
        5 or 10 or 12 => 8,
        _ => 0,
    };

    private static Int32 ReadU16(ReadOnlySpan<Byte> data, Int32 offset, Boolean little)
    {
        if (offset + 2 > data.Length) throw new InvalidDataException("The EXIF data is truncated.");
        return little ? data[offset] | data[offset + 1] << 8 : data[offset] << 8 | data[offset + 1];
    }

    private static UInt32 ReadU32(ReadOnlySpan<Byte> data, Int32 offset, Boolean little)
    {
        if (offset + 4 > data.Length) throw new InvalidDataException("The EXIF data is truncated.");
        return little
            ? (UInt32)(data[offset] | data[offset + 1] << 8 | data[offset + 2] << 16 | data[offset + 3] << 24)
            : (UInt32)(data[offset] << 24 | data[offset + 1] << 16 | data[offset + 2] << 8 | data[offset + 3]);
    }
}
