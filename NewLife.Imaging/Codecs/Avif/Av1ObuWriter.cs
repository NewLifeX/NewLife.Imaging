using System;

namespace NewLife.Imaging.Codecs.Avif;

/// <summary>AV1 OBU 封装写出器，与 <see cref="AvifContainer"/> 的 OBU 枚举对称</summary>
/// <remarks>
/// 按 5.3.2 写出 OBU 头（forbidden 0 + 类型 + 扩展标志 + 长度标志）与 leb128 长度，
/// 再加负载，供 AVIF 容器引用。
/// </remarks>
internal static class Av1ObuWriter
{
    /// <summary>写出一个带长度字段的 OBU</summary>
    /// <param name="type">OBU 类型</param>
    /// <param name="payload">负载字节</param>
    /// <returns>完整 OBU 字节（头 + 长度 + 负载）</returns>
    public static Byte[] Write(Av1ObuType type, Byte[] payload)
    {
        if (payload == null) throw new ArgumentNullException(nameof(payload));

        var writer = new Av1BitWriter(payload.Length + 8);

        // obu_header：forbidden(1)=0 | type(4) | extension_flag(1)=0 | has_size_field(1)=1 | reserved(1)=0
        writer.WriteBits(0, 1);
        writer.WriteBits((UInt32)type, 4);
        writer.WriteBits(0, 1);
        writer.WriteBits(1, 1);
        writer.WriteBits(0, 1);

        writer.WriteLeb128((UInt32)payload.Length);

        var header = writer.ToArray();
        var result = new Byte[header.Length + payload.Length];
        Array.Copy(header, result, header.Length);
        Array.Copy(payload, 0, result, header.Length, payload.Length);

        return result;
    }

    /// <summary>写出序列头 OBU</summary>
    /// <param name="sequence">序列参数</param>
    /// <returns>OBU 字节</returns>
    public static Byte[] WriteSequenceHeader(Av1SequenceInfo sequence) =>
        Write(Av1ObuType.SequenceHeader, Av1SequenceHeaderWriter.Write(sequence));
}
