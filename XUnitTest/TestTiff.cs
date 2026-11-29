using System;

namespace XUnitTest;

/// <summary>最小 TIFF 构造器：未压缩、单条带、8 位样本，供调色板与 ICC 覆盖测试使用</summary>
internal static class TestTiff
{
    /// <summary>创建 8 位调色板 TIFF（Photometric=3，ColorMap 768 项）</summary>
    /// <param name="indices">调色板索引</param>
    /// <param name="colorMap">768 项 16 位颜色映射（R 256、G 256、B 256）</param>
    /// <returns>TIFF 字节数组</returns>
    public static Byte[] CreatePalette(Byte[] indices, UInt16[] colorMap)
    {
        if (indices == null) throw new ArgumentNullException(nameof(indices));
        if (colorMap == null || colorMap.Length < 768) throw new ArgumentException("Color map must contain 768 entries", nameof(colorMap));

        const Int32 tagCount = 11;
        var pixelOffset = 8 + 2 + tagCount * 12 + 4;
        var mapOffset = (pixelOffset + indices.Length + 1) & ~1;
        var data = new Byte[mapOffset + 768 * 2];

        WriteHeader(data);
        WriteU16(data, 8, tagCount);
        var entry = 10;
        WriteEntry(data, entry, 256, 4, 1, indices.Length); entry += 12;
        WriteEntry(data, entry, 257, 4, 1, 1); entry += 12;
        WriteEntry(data, entry, 258, 3, 1, 8); entry += 12;
        WriteEntry(data, entry, 259, 3, 1, 1); entry += 12;
        WriteEntry(data, entry, 262, 3, 1, 3); entry += 12;
        WriteEntry(data, entry, 273, 4, 1, pixelOffset); entry += 12;
        WriteEntry(data, entry, 277, 3, 1, 1); entry += 12;
        WriteEntry(data, entry, 278, 4, 1, 1); entry += 12;
        WriteEntry(data, entry, 279, 4, 1, indices.Length); entry += 12;
        WriteEntry(data, entry, 284, 3, 1, 1); entry += 12;
        WriteEntry(data, entry, 320, 3, 768, mapOffset); entry += 12;
        WriteU16(data, entry, 0);

        indices.CopyTo(data, pixelOffset);
        for (var i = 0; i < 768; i++) WriteU16(data, mapOffset + i * 2, colorMap[i]);

        return data;
    }

    /// <summary>创建带 ICC 标签（34675）的 8 位灰度 TIFF</summary>
    /// <param name="icc">ICC 原始配置字节</param>
    /// <returns>TIFF 字节数组</returns>
    public static Byte[] CreateWithIcc(Byte[] icc)
    {
        if (icc == null) throw new ArgumentNullException(nameof(icc));

        const Int32 width = 2;
        const Int32 height = 1;
        const Int32 tagCount = 11;
        var pixelOffset = 8 + 2 + tagCount * 12 + 4;
        var iccOffset = (pixelOffset + width * height + 1) & ~1;
        var data = new Byte[iccOffset + icc.Length];

        WriteHeader(data);
        WriteU16(data, 8, tagCount);
        var entry = 10;
        WriteEntry(data, entry, 256, 4, 1, width); entry += 12;
        WriteEntry(data, entry, 257, 4, 1, height); entry += 12;
        WriteEntry(data, entry, 258, 3, 1, 8); entry += 12;
        WriteEntry(data, entry, 259, 3, 1, 1); entry += 12;
        WriteEntry(data, entry, 262, 3, 1, 1); entry += 12;
        WriteEntry(data, entry, 273, 4, 1, pixelOffset); entry += 12;
        WriteEntry(data, entry, 277, 3, 1, 1); entry += 12;
        WriteEntry(data, entry, 278, 4, 1, height); entry += 12;
        WriteEntry(data, entry, 279, 4, 1, width * height); entry += 12;
        WriteEntry(data, entry, 284, 3, 1, 1); entry += 12;
        WriteEntry(data, entry, 34675, 1, icc.Length, iccOffset); entry += 12;
        WriteU16(data, entry, 0);

        data[pixelOffset] = 10;
        data[pixelOffset + 1] = 20;
        icc.CopyTo(data, iccOffset);

        return data;
    }

    private static void WriteHeader(Byte[] data)
    {
        data[0] = (Byte)'I';
        data[1] = (Byte)'I';
        WriteU16(data, 2, 42);
        WriteU32(data, 4, 8);
    }

    private static void WriteEntry(Byte[] data, Int32 offset, Int32 tag, Int32 type, Int32 count, Int32 value)
    {
        WriteU16(data, offset, tag);
        WriteU16(data, offset + 2, type);
        WriteU32(data, offset + 4, count);
        WriteU32(data, offset + 8, value);
    }

    private static void WriteU16(Byte[] data, Int32 offset, Int32 value)
    {
        data[offset] = (Byte)value;
        data[offset + 1] = (Byte)(value >> 8);
    }

    private static void WriteU32(Byte[] data, Int32 offset, Int32 value)
    {
        data[offset] = (Byte)value;
        data[offset + 1] = (Byte)(value >> 8);
        data[offset + 2] = (Byte)(value >> 16);
        data[offset + 3] = (Byte)(value >> 24);
    }
}
