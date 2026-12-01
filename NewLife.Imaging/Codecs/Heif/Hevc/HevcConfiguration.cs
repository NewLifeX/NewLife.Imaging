namespace NewLife.Imaging.Codecs.Heif.Hevc;

/// <summary>HEVCDecoderConfigurationRecord（hvcC）读取</summary>
/// <remarks>按 ISO/IEC 14496-15 8.3.3.1 解析参数集数组与 NAL 长度字段宽度。</remarks>
internal static class HevcConfiguration
{
    /// <summary>读取 NAL 长度字段字节数</summary>
    /// <param name="record">hvcC 负载</param>
    /// <returns>1~4 字节</returns>
    public static Int32 GetLengthSize(ReadOnlySpan<Byte> record) => record.Length > 21 ? (record[21] & 3) + 1 : 4;

    /// <summary>解析参数集 NAL 列表</summary>
    /// <param name="record">hvcC 负载</param>
    /// <returns>VPS/SPS/PPS 等 NAL 单元</returns>
    public static List<Byte[]> ReadNalUnits(ReadOnlySpan<Byte> record)
    {
        var result = new List<Byte[]>();
        if (record.Length < 23) return result;

        var count = record[22];
        var offset = 23;
        for (var i = 0; i < count; i++)
        {
            if (offset + 3 > record.Length) break;

            var number = (record[offset + 1] << 8) | record[offset + 2];
            offset += 3;
            for (var k = 0; k < number; k++)
            {
                if (offset + 2 > record.Length) return result;

                var length = (record[offset] << 8) | record[offset + 1];
                offset += 2;
                if (length <= 0 || offset + length > record.Length) return result;

                result.Add(record.Slice(offset, length).ToArray());
                offset += length;
            }
        }

        return result;
    }
}
