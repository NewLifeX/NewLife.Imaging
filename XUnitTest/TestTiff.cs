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

    /// <summary>创建未压缩单条带 TIFF，可指定位深、样本数、光度解释与字节序</summary>
    /// <param name="width">宽度</param>
    /// <param name="height">高度</param>
    /// <param name="bitsPerSample">每样本位数</param>
    /// <param name="samplesPerPixel">每像素样本数</param>
    /// <param name="photometric">光度解释（1 灰度、2 RGB、5 CMYK）</param>
    /// <param name="pixels">按文件字节序排列的原始像素字节</param>
    /// <param name="littleEndian">是否小端</param>
    /// <returns>TIFF 字节数组</returns>
    public static Byte[] Create(Int32 width, Int32 height, Int32 bitsPerSample, Int32 samplesPerPixel, Int32 photometric, Byte[] pixels, Boolean littleEndian = true)
    {
        if (pixels == null) throw new ArgumentNullException(nameof(pixels));

        var expected = width * height * bitsPerSample / 8 * samplesPerPixel;
        if (pixels.Length < expected) throw new ArgumentException($"Pixel data must contain at least {expected} bytes", nameof(pixels));

        const Int32 tagCount = 10;
        var pixelOffset = 8 + 2 + tagCount * 12 + 4;
        var bitsOffset = 0;
        if (samplesPerPixel > 2)
        {
            bitsOffset = pixelOffset;
            pixelOffset += (samplesPerPixel * 2 + 1) & ~1;
        }

        var data = new Byte[pixelOffset + expected];

        WriteHeader(data, littleEndian);
        WriteU16(data, 8, tagCount, littleEndian);
        var entry = 10;
        WriteEntry(data, entry, 256, 4, 1, width, littleEndian); entry += 12;
        WriteEntry(data, entry, 257, 4, 1, height, littleEndian); entry += 12;
        // 两个以内的样本值直接放进值字段；四个字节内小端与大端的打包结果相同
        WriteEntry(data, entry, 258, 3, samplesPerPixel, bitsOffset != 0 ? bitsOffset : bitsPerSample | (samplesPerPixel > 1 ? bitsPerSample << 16 : 0), littleEndian); entry += 12;
        WriteEntry(data, entry, 259, 3, 1, 1, littleEndian); entry += 12;
        WriteEntry(data, entry, 262, 3, 1, photometric, littleEndian); entry += 12;
        WriteEntry(data, entry, 273, 4, 1, pixelOffset, littleEndian); entry += 12;
        WriteEntry(data, entry, 277, 3, 1, samplesPerPixel, littleEndian); entry += 12;
        WriteEntry(data, entry, 278, 4, 1, height, littleEndian); entry += 12;
        WriteEntry(data, entry, 279, 4, 1, expected, littleEndian); entry += 12;
        WriteEntry(data, entry, 284, 3, 1, 1, littleEndian); entry += 12;
        WriteU16(data, entry, 0, littleEndian);

        if (bitsOffset != 0)
        {
            for (var i = 0; i < samplesPerPixel; i++) WriteU16(data, bitsOffset + i * 2, bitsPerSample, littleEndian);
        }

        Array.Copy(pixels, 0, data, pixelOffset, expected);

        return data;
    }

    private static void WriteHeader(Byte[] data)
    {
        data[0] = (Byte)'I';
        data[1] = (Byte)'I';
        WriteU16(data, 2, 42);
        WriteU32(data, 4, 8);
    }

    private static void WriteEntry(Byte[] data, Int32 offset, Int32 tag, Int32 type, Int32 count, Int32 value) => WriteEntry(data, offset, tag, type, count, value, true);

    private static void WriteEntry(Byte[] data, Int32 offset, Int32 tag, Int32 type, Int32 count, Int32 value, Boolean little)
    {
        WriteU16(data, offset, tag, little);
        WriteU16(data, offset + 2, type, little);
        WriteU32(data, offset + 4, count, little);
        // 值字段按 TIFF 约定左对齐：单样本 SHORT 在大端下占值字段前两字节
        var shift = !little && type == 3 && count == 1 ? 16 : 0;
        WriteU32(data, offset + 8, value << shift, little);
    }

    private static void WriteHeader(Byte[] data, Boolean little)
    {
        data[0] = (Byte)(little ? 'I' : 'M');
        data[1] = data[0];
        WriteU16(data, 2, 42, little);
        WriteU32(data, 4, 8, little);
    }

    private static void WriteU16(Byte[] data, Int32 offset, Int32 value)
    {
        data[offset] = (Byte)value;
        data[offset + 1] = (Byte)(value >> 8);
    }

    private static void WriteU16(Byte[] data, Int32 offset, Int32 value, Boolean little)
    {
        if (little)
        {
            data[offset] = (Byte)value;
            data[offset + 1] = (Byte)(value >> 8);
        }
        else
        {
            data[offset] = (Byte)(value >> 8);
            data[offset + 1] = (Byte)value;
        }
    }

    private static void WriteU32(Byte[] data, Int32 offset, Int32 value)
    {
        data[offset] = (Byte)value;
        data[offset + 1] = (Byte)(value >> 8);
        data[offset + 2] = (Byte)(value >> 16);
        data[offset + 3] = (Byte)(value >> 24);
    }

    private static void WriteU32(Byte[] data, Int32 offset, Int32 value, Boolean little)
    {
        if (little)
        {
            WriteU32(data, offset, value);
            return;
        }

        data[offset] = (Byte)(value >> 24);
        data[offset + 1] = (Byte)(value >> 16);
        data[offset + 2] = (Byte)(value >> 8);
        data[offset + 3] = (Byte)value;
    }
}
