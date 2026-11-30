namespace NewLife.Imaging.Codecs.Heif.Hevc;

/// <summary>HEVC 参数集与解码器配置记录</summary>
/// <remarks>
/// 按 H.265 7.3.2.1（VPS）、7.3.2.2（SPS）、7.3.2.3（PPS）与 7.3.6.1（条带头）写单层单条带码流；
/// 另按 ISO/IEC 14496-15 生成 hvcC 记录。编码器不使用 PCM、SAO、去块控制与 RDOQ，相关开关全部关闭。
/// </remarks>
internal static class HevcParameterSets
{
    /// <summary>生成 VPS</summary>
    /// <param name="settings">编码参数</param>
    /// <returns>VPS NAL</returns>
    public static Byte[] CreateVps(HevcPictureSettings settings)
    {
        var writer = new RbspWriter();
        writer.WriteBits(0, 4);
        writer.WriteBits(1, 1);
        writer.WriteBits(1, 1);
        writer.WriteBits(0, 6);
        writer.WriteBits(0, 3);
        writer.WriteBits(1, 1);
        writer.WriteBits(0xffff, 16);
        writer.WriteBytes(CreateProfileTierLevel(settings));
        writer.WriteBits(1, 1);
        writer.WriteUnsignedExpGolomb(0);
        writer.WriteUnsignedExpGolomb(0);
        writer.WriteUnsignedExpGolomb(0);
        writer.WriteBits(0, 6);
        writer.WriteUnsignedExpGolomb(0);
        writer.WriteBits(0, 1);
        writer.WriteBits(0, 1);
        writer.WriteTrailing();

        return HevcNal.Wrap(HevcNal.Vps, writer.ToArray());
    }

    /// <summary>生成 SPS</summary>
    /// <param name="settings">编码参数</param>
    /// <returns>SPS NAL</returns>
    public static Byte[] CreateSps(HevcPictureSettings settings)
    {
        var writer = new RbspWriter();
        writer.WriteBits(0, 4);
        writer.WriteBits(0, 3);
        writer.WriteBits(1, 1);
        writer.WriteBytes(CreateProfileTierLevel(settings));
        writer.WriteUnsignedExpGolomb(0);
        writer.WriteUnsignedExpGolomb((UInt32)settings.ChromaFormatIdc);
        writer.WriteUnsignedExpGolomb((UInt32)settings.Width);
        writer.WriteUnsignedExpGolomb((UInt32)settings.Height);
        writer.WriteBits(0, 1);
        writer.WriteUnsignedExpGolomb((UInt32)(settings.BitDepth - 8));
        writer.WriteUnsignedExpGolomb((UInt32)(settings.BitDepth - 8));
        writer.WriteUnsignedExpGolomb(4);
        writer.WriteBits(1, 1);
        writer.WriteUnsignedExpGolomb(0);
        writer.WriteUnsignedExpGolomb(0);
        writer.WriteUnsignedExpGolomb(0);
        writer.WriteUnsignedExpGolomb(0);
        writer.WriteUnsignedExpGolomb((UInt32)(settings.Log2CtbSize - 3));
        writer.WriteUnsignedExpGolomb(0);
        writer.WriteUnsignedExpGolomb((UInt32)(settings.Log2CtbSize - 2));
        writer.WriteUnsignedExpGolomb(0);
        writer.WriteUnsignedExpGolomb(0);
        writer.WriteBits(0, 1);
        writer.WriteBits(0, 1);
        writer.WriteBits(0, 1);
        writer.WriteBits(0, 1);
        writer.WriteUnsignedExpGolomb(0);
        writer.WriteBits(0, 1);
        writer.WriteBits(0, 1);
        writer.WriteBits(1, 1);
        writer.WriteBits(1, 1);
        WriteVideoUsability(writer);
        writer.WriteBits(0, 1);
        writer.WriteTrailing();

        return HevcNal.Wrap(HevcNal.Sps, writer.ToArray());
    }

    /// <summary>生成 PPS</summary>
    /// <param name="settings">编码参数</param>
    /// <returns>PPS NAL</returns>
    public static Byte[] CreatePps(HevcPictureSettings settings)
    {
        var writer = new RbspWriter();
        writer.WriteUnsignedExpGolomb(0);
        writer.WriteUnsignedExpGolomb(0);
        writer.WriteBits(0, 1);
        writer.WriteBits(0, 1);
        writer.WriteBits(0, 3);
        writer.WriteBits(0, 1);
        writer.WriteBits(0, 1);
        writer.WriteUnsignedExpGolomb(0);
        writer.WriteUnsignedExpGolomb(0);
        writer.WriteSignedExpGolomb(settings.Qp - 26);
        writer.WriteBits(0, 1);
        writer.WriteBits(0, 1);
        writer.WriteBits(0, 1);
        writer.WriteSignedExpGolomb(0);
        writer.WriteSignedExpGolomb(0);
        writer.WriteBits(0, 1);
        writer.WriteBits(0, 2);
        writer.WriteBits(0, 1);
        writer.WriteBits(0, 1);
        writer.WriteBits(0, 1);
        writer.WriteBits(0, 1);
        writer.WriteBits(0, 1);
        writer.WriteBits(0, 1);
        writer.WriteBits(0, 1);
        writer.WriteUnsignedExpGolomb(0);
        writer.WriteBits(0, 1);
        writer.WriteBits(0, 1);
        writer.WriteTrailing();

        return HevcNal.Wrap(HevcNal.Pps, writer.ToArray());
    }

    /// <summary>生成 IDR 条带头（已字节对齐），随后可追加 CABAC 数据</summary>
    /// <param name="settings">编码参数</param>
    /// <returns>位写入器</returns>
    public static RbspWriter CreateSliceHeader(HevcPictureSettings settings)
    {
        var writer = new RbspWriter();
        writer.WriteBits(1, 1);
        writer.WriteBits(0, 1);
        writer.WriteUnsignedExpGolomb(0);
        writer.WriteUnsignedExpGolomb(2);
        writer.WriteSignedExpGolomb(0);
        writer.WriteTrailing();

        return writer;
    }

    /// <summary>生成 HEVCDecoderConfigurationRecord（hvcC）</summary>
    /// <param name="vps">VPS NAL</param>
    /// <param name="sps">SPS NAL</param>
    /// <param name="pps">PPS NAL</param>
    /// <param name="settings">编码参数</param>
    /// <returns>hvcC 负载</returns>
    public static Byte[] CreateConfigurationRecord(Byte[] vps, Byte[] sps, Byte[] pps, HevcPictureSettings settings)
    {
        var output = new List<Byte>(64 + vps.Length + sps.Length + pps.Length)
        {
            1,
        };
        output.AddRange(CreateProfileTierLevel(settings));
        output.Add(0xf0);
        output.Add(0x00);
        output.Add(0xfc);
        output.Add((Byte)(0xfc | (settings.ChromaFormatIdc & 3)));
        output.Add((Byte)(0xf8 | (settings.BitDepth - 8)));
        output.Add((Byte)(0xf8 | (settings.BitDepth - 8)));
        output.Add(0x00);
        output.Add(0x00);
        output.Add(0x0f);
        output.Add(3);
        foreach (var nal in new[] { vps, sps, pps })
        {
            output.Add((Byte)(0x80 | ((nal[0] >> 1) & 0x3f)));
            output.Add(0x00);
            output.Add(0x01);
            output.Add((Byte)(nal.Length >> 8));
            output.Add((Byte)nal.Length);
            output.AddRange(nal);
        }

        return [.. output];
    }

    private static Byte[] CreateProfileTierLevel(HevcPictureSettings settings)
    {
        var monochrome = settings.ChromaFormatIdc == 0;
        var tenBit = settings.BitDepth > 8;
        var writer = new RbspWriter(16);
        writer.WriteBits(0, 2);
        writer.WriteBits(0, 1);
        writer.WriteBits(monochrome ? 4u : tenBit ? 2u : 1u, 5);
        writer.WriteBits(monochrome ? 1u << 27 : tenBit ? 1u << 29 : (1u << 30) | (1u << 29), 32);
        writer.WriteBits(1, 1);
        writer.WriteBits(0, 1);
        writer.WriteBits(0, 1);
        writer.WriteBits(1, 1);
        if (monochrome)
        {
            writer.WriteBits(tenBit ? 0b110111001u : 0b111111001u, 9);
            writer.WriteBits(0, 32);
            writer.WriteBits(0, 2);
        }
        else
        {
            writer.WriteBits(0, 32);
            writer.WriteBits(0, 11);
        }

        writer.WriteBits(0, 1);
        writer.WriteBits((UInt32)SelectLevel(settings.Width, settings.Height), 8);

        return writer.ToArray();
    }

    private static void WriteVideoUsability(RbspWriter writer)
    {
        writer.WriteBits(0, 1);
        writer.WriteBits(0, 1);
        writer.WriteBits(1, 1);
        writer.WriteBits(5, 3);
        writer.WriteBits(1, 1);
        writer.WriteBits(1, 1);
        writer.WriteBits(1, 8);
        writer.WriteBits(13, 8);
        writer.WriteBits(6, 8);
        writer.WriteBits(0, 1);
        writer.WriteBits(0, 3);
        writer.WriteBits(0, 1);
        writer.WriteBits(0, 1);
        writer.WriteBits(0, 1);
    }

    private static Int32 SelectLevel(Int32 width, Int32 height)
    {
        var samples = (Int64)width * height;

        return samples <= 36864 ? 30
            : samples <= 122880 ? 60
            : samples <= 245760 ? 63
            : samples <= 552960 ? 90
            : samples <= 983040 ? 93
            : samples <= 2228224 ? 120
            : samples <= 8912896 ? 150
            : 180;
    }
}
