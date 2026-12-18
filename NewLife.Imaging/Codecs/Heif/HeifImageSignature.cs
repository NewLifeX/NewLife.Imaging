namespace NewLife.Imaging.Codecs.Heif;

/// <summary>HEIF 容器品牌识别</summary>
internal static class HeifImageSignature
{
    /// <summary>尝试识别 HEIC 或 AVIF 图像容器，不读取内容载荷</summary>
    /// <param name="data">图像数据，至少包含文件类型盒的特征和品牌</param>
    /// <param name="format">AVIF、HEIC 或 null</param>
    /// <returns>含 AVIF/AVIS 品牌或主品牌为 HEIC/通用 HEIF 时返回 true；兼容 mif1 不单独证明存在 HEVC 图片</returns>
    public static Boolean TryDetect(ReadOnlySpan<Byte> data, out String format)
    {
        format = null;
        if (data.Length < 12 || data[4] != (Byte)'f' || data[5] != (Byte)'t' || data[6] != (Byte)'y' || data[7] != (Byte)'p') return false;

        var size = (UInt32)((data[0] << 24) | (data[1] << 16) | (data[2] << 8) | data[3]);
        if (size < 16 || (Int64)size > data.Length) return false;

        var major = ReadUInt32(data, 8);
        for (var offset = 8; offset + 4 <= size; offset += 4)
        {
            if (ReadUInt32(data, offset) is BrandAvif or BrandAvis)
            {
                format = "AVIF";
                return true;
            }
        }

        if (IsHeicBrand(major) || major is BrandMif1 or BrandMsf1)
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
