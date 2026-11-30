namespace NewLife.Imaging.Codecs.Heif.Hevc;

/// <summary>HEVC NAL 单元常量与封装</summary>
internal static class HevcNal
{
    /// <summary>视频参数集</summary>
    public const Int32 Vps = 32;

    /// <summary>序列参数集</summary>
    public const Int32 Sps = 33;

    /// <summary>图像参数集</summary>
    public const Int32 Pps = 34;

    /// <summary>IDR_N_LP 编码条带</summary>
    public const Int32 IdrNoLeadingPicture = 20;

    /// <summary>把 RBSP 封装成 NAL：2 字节头 + 防竞争字节</summary>
    /// <param name="nalType">NAL 类型</param>
    /// <param name="rbsp">已字节对齐的 RBSP</param>
    /// <returns>NAL 单元字节</returns>
    public static Byte[] Wrap(Int32 nalType, ReadOnlySpan<Byte> rbsp)
    {
        var escapes = 0;
        var zeros = 0;
        foreach (var value in rbsp)
        {
            if (zeros == 2 && value <= 3)
            {
                escapes++;
                zeros = 0;
            }

            zeros = value == 0 ? zeros + 1 : 0;
        }

        var output = new Byte[rbsp.Length + escapes + 2];
        output[0] = (Byte)(nalType << 1);
        output[1] = 1;
        var offset = 2;
        zeros = 0;
        foreach (var value in rbsp)
        {
            if (zeros == 2 && value <= 3)
            {
                output[offset++] = 3;
                zeros = 0;
            }

            output[offset++] = value;
            zeros = value == 0 ? zeros + 1 : 0;
        }

        return output;
    }

    /// <summary>在负载前写 4 字节大端长度，返回可放入 mdat 的片段</summary>
    /// <param name="nal">NAL 单元</param>
    /// <returns>带长度前缀的片段</returns>
    public static Byte[] WithLengthPrefix(ReadOnlySpan<Byte> nal)
    {
        var output = new Byte[nal.Length + 4];
        output[0] = (Byte)(nal.Length >> 24);
        output[1] = (Byte)(nal.Length >> 16);
        output[2] = (Byte)(nal.Length >> 8);
        output[3] = (Byte)nal.Length;
        nal.CopyTo(output.AsSpan(4));

        return output;
    }
}
