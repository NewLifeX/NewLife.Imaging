namespace NewLife.Imaging.Codecs.Heif;

/// <summary>HEIF 容器品牌识别</summary>
internal static class HeifImageSignature
{
    /// <summary>尝试识别 HEIC 或 AVIF 图像容器，不读取内容载荷</summary>
    /// <param name="data">图像数据，至少包含文件类型盒的特征和品牌</param>
    /// <param name="format">AVIF、HEIC 或 null</param>
    /// <returns>含 AVIF/AVIS 品牌，或主品牌为明确的 HEIC/HEVC 品牌时返回 true；单独的通用 mif1/msf1 标签不能证明存在 HEVC 图片</returns>
    public static Boolean TryDetect(ReadOnlySpan<Byte> data, out String format)
    {
        format = null;
        if (data.Length < 12) return false;

        var position = 4;
        if (data[4] != (Byte)'f' || data[5] != (Byte)'t' || data[6] != (Byte)'y' || data[7] != (Byte)'p')
        {
            position = -1;
            for (var offset = 8; offset <= Math.Min(data.Length - 12, 20); offset += 4)
            {
                if (data[offset] == (Byte)'f' && data[offset + 1] == (Byte)'t' && data[offset + 2] == (Byte)'y' && data[offset + 3] == (Byte)'p')
                {
                    position = offset;
                    break;
                }
            }
            if (position < 0) return false;
        }

        var ftyp = data.Slice(position - 4);
        var size = (UInt32)((ftyp[0] << 24) | (ftyp[1] << 16) | (ftyp[2] << 8) | ftyp[3]);
        if (size != 0 && size < 16) return false;

        var major = ReadUInt32(ftyp, 8);
        var end = size == 0 || size > ftyp.Length ? ftyp.Length : (Int32)size;
        for (var offset = 8; offset + 4 <= end; offset += 4)
        {
            if (ReadUInt32(ftyp, offset) is BrandAvif or BrandAvis)
            {
                format = "AVIF";
                return true;
            }
        }

        if (IsHeicBrand(major))
            format = "HEIC";

        return format != null;
    }

    private static Boolean IsHeicBrand(UInt32 brand) => brand is
        BrandHeic or BrandHeix or BrandHevc or BrandHevx or BrandHeim or BrandHeis or BrandHevm or BrandHevs;

    private const UInt32 BrandMif1 = 0x6d696631;
    private const UInt32 BrandMsf1 = 0x6d736631;
    private const UInt32 BrandAvif = 0x61766966;
    private const UInt32 BrandAvis = 0x61766973;
    private const UInt32 BrandHeic = 0x68656963;
    private const UInt32 BrandHeix = 0x68656978;
    private const UInt32 BrandHevc = 0x68657663;
    private const UInt32 BrandHevx = 0x68657678;
    private const UInt32 BrandHeim = 0x6865696d;
    private const UInt32 BrandHeis = 0x68656973;
    private const UInt32 BrandHevm = 0x6865766d;
    private const UInt32 BrandHevs = 0x68657673;

    private static UInt32 ReadUInt32(ReadOnlySpan<Byte> data, Int32 offset) =>
        ((UInt32)data[offset] << 24) | ((UInt32)data[offset + 1] << 16) | ((UInt32)data[offset + 2] << 8) | data[offset + 3];
}
