namespace XUnitTest;

/// <summary>构造用于测试的最小 TrueType 字体，避免依赖系统字体与字体授权</summary>
/// <remarks>
/// 字形：0 空（.notdef）、1 'A' 方形（全曲线上的点）、2 'B' 三角形（含一个控制点）、
/// 3 'C' 复合字形（引用 1 并右移 50 单位）、4 空格（无轮廓，步进 400）。
/// </remarks>
internal static class TestTrueTypeFont
{
    public const UInt16 UnitsPerEm = 1000;
    public const Int16 Ascender = 800;
    public const Int16 Descender = -200;

    /// <summary>构造测试字体字节（族名 TestFont）</summary>
    /// <returns>TrueType 字体文件内容</returns>
    public static Byte[] Build() => Build("TestFont");

    /// <summary>构造指定族名的测试字体字节</summary>
    /// <param name="familyName">写入 name 表的族名</param>
    /// <returns>TrueType 字体文件内容</returns>
    public static Byte[] Build(String familyName)
    {
        var tables = new List<(String Tag, Byte[] Data)>
        {
            ("head", BuildHead()),
            ("hhea", BuildHhea()),
            ("maxp", BuildMaxp()),
            ("hmtx", BuildHmtx()),
            ("cmap", BuildCmap()),
            ("loca", BuildLoca()),
            ("glyf", BuildGlyf()),
            ("kern", BuildKern()),
            ("post", BuildPost()),
            ("name", BuildName(familyName)),
            ("OS/2", BuildOS2()),
        };

        var offset = 12 + tables.Count * 16;
        var offsets = new List<Int32>();
        foreach (var table in tables)
        {
            offsets.Add(offset);
            offset += Align4(table.Data.Length);
        }

        var data = new Byte[offset];
        var writer = new BigEndianWriter(data);
        writer.WriteUInt32(0, 0x00010000);
        writer.WriteUInt16(4, (UInt16)tables.Count);
        writer.WriteUInt16(6, 0);
        writer.WriteUInt16(8, 0);
        writer.WriteUInt16(10, 0);

        for (var i = 0; i < tables.Count; i++)
        {
            var p = 12 + i * 16;
            var tag = tables[i].Tag;
            for (var j = 0; j < 4; j++) data[p + j] = (Byte)tag[j];
            writer.WriteUInt32(p + 4, 0);
            writer.WriteUInt32(p + 8, (UInt32)offsets[i]);
            writer.WriteUInt32(p + 12, (UInt32)tables[i].Data.Length);
        }

        for (var i = 0; i < tables.Count; i++) Buffer.BlockCopy(tables[i].Data, 0, data, offsets[i], tables[i].Data.Length);

        return data;
    }

    private static Int32 Align4(Int32 value) => (value + 3) / 4 * 4;

    private static Byte[] BuildHead()
    {
        var data = new Byte[54];
        var writer = new BigEndianWriter(data);
        writer.WriteUInt32(0, 0x00010000);
        writer.WriteUInt32(4, 0x00010000);
        writer.WriteUInt32(8, 0);
        writer.WriteUInt32(12, 0x5F0F3CF5);
        writer.WriteUInt16(16, 0x0003);
        writer.WriteUInt16(18, UnitsPerEm);
        writer.WriteInt64(20, 0);
        writer.WriteInt64(28, 0);
        writer.WriteInt16(36, 0);
        writer.WriteInt16(38, 0);
        writer.WriteInt16(40, 450);
        writer.WriteInt16(42, 700);
        writer.WriteUInt16(44, 0);
        writer.WriteUInt16(46, 8);
        writer.WriteInt16(48, 2);
        writer.WriteInt16(50, 0);
        writer.WriteInt16(52, 0);

        return data;
    }

    private static Byte[] BuildHhea()
    {
        var data = new Byte[36];
        var writer = new BigEndianWriter(data);
        writer.WriteUInt32(0, 0x00010000);
        writer.WriteInt16(4, Ascender);
        writer.WriteInt16(6, Descender);
        writer.WriteInt16(8, 0);
        writer.WriteUInt16(10, 600);
        writer.WriteUInt16(34, 5);

        return data;
    }

    private static Byte[] BuildMaxp()
    {
        var data = new Byte[32];
        var writer = new BigEndianWriter(data);
        writer.WriteUInt32(0, 0x00010000);
        writer.WriteUInt16(4, 5);
        writer.WriteUInt16(6, 4);
        writer.WriteUInt16(8, 1);
        writer.WriteUInt16(10, 4);
        writer.WriteUInt16(12, 1);
        writer.WriteUInt16(14, 2);
        writer.WriteUInt16(16, 0);
        writer.WriteUInt16(18, 0);
        writer.WriteUInt16(20, 0);
        writer.WriteUInt16(22, 0);
        writer.WriteUInt16(24, 0);
        writer.WriteUInt16(26, 0);
        writer.WriteUInt16(28, 1);
        writer.WriteUInt16(30, 1);

        return data;
    }

    private static Byte[] BuildHmtx()
    {
        var data = new Byte[20];
        var writer = new BigEndianWriter(data);
        UInt16[] advances = [500, 600, 600, 600, 400];
        for (var i = 0; i < advances.Length; i++)
        {
            writer.WriteUInt16(i * 4, advances[i]);
            writer.WriteInt16(i * 4 + 2, 0);
        }

        return data;
    }

    private static Byte[] BuildCmap()
    {
        var data = new Byte[12 + 40];
        var writer = new BigEndianWriter(data);
        writer.WriteUInt16(0, 0);
        writer.WriteUInt16(2, 1);
        writer.WriteUInt16(4, 3);
        writer.WriteUInt16(6, 1);
        writer.WriteUInt32(8, 12);

        var p = 12;
        writer.WriteUInt16(p, 4);
        writer.WriteUInt16(p + 2, 40);
        writer.WriteUInt16(p + 4, 0);
        writer.WriteUInt16(p + 6, 6);
        writer.WriteUInt16(p + 8, 4);
        writer.WriteUInt16(p + 10, 1);
        writer.WriteUInt16(p + 12, 2);

        // endCode：空格、A..C、结束段
        writer.WriteUInt16(p + 14, 0x20);
        writer.WriteUInt16(p + 16, 0x43);
        writer.WriteUInt16(p + 18, 0xFFFF);
        writer.WriteUInt16(p + 20, 0);

        writer.WriteUInt16(p + 22, 0x20);
        writer.WriteUInt16(p + 24, 0x41);
        writer.WriteUInt16(p + 26, 0xFFFF);

        // 0x20 -> 4、0x41..0x43 -> 1..3、结束段保持原值
        writer.WriteInt16(p + 28, 4 - 0x20);
        writer.WriteInt16(p + 30, 1 - 0x41);
        writer.WriteInt16(p + 32, 1);

        return data;
    }

    private static Byte[] BuildLoca()
    {
        // 短格式，偏移量除以 2
        Int32[] offsets = [0, 0, 34, 64, 82, 82];
        var data = new Byte[offsets.Length * 2];
        var writer = new BigEndianWriter(data);
        for (var i = 0; i < offsets.Length; i++) writer.WriteUInt16(i * 2, (UInt16)(offsets[i] / 2));

        return data;
    }

    private static Byte[] BuildGlyf()
    {
        var data = new Byte[82];
        var writer = new BigEndianWriter(data);

        // 字形 1：方形，四个曲线上的点
        var p = 0;
        writer.WriteInt16(p, 1);
        writer.WriteInt16(p + 2, 0);
        writer.WriteInt16(p + 4, 0);
        writer.WriteInt16(p + 6, 400);
        writer.WriteInt16(p + 8, 700);
        writer.WriteUInt16(p + 10, 3);
        writer.WriteUInt16(p + 12, 0);
        for (var i = 0; i < 4; i++) data[p + 14 + i] = 0x01;
        Int32[] xs = [0, 0, 400, 0];
        Int32[] ys = [0, 700, 0, -700];
        for (var i = 0; i < 4; i++)
        {
            writer.WriteInt16(p + 18 + i * 2, (Int16)xs[i]);
            writer.WriteInt16(p + 26 + i * 2, (Int16)ys[i]);
        }

        // 字形 2：三角形，中间点为控制点
        p = 34;
        writer.WriteInt16(p, 1);
        writer.WriteInt16(p + 2, 0);
        writer.WriteInt16(p + 4, 0);
        writer.WriteInt16(p + 6, 400);
        writer.WriteInt16(p + 8, 700);
        writer.WriteUInt16(p + 10, 2);
        writer.WriteUInt16(p + 12, 0);
        data[p + 14] = 0x01;
        data[p + 15] = 0x00;
        data[p + 16] = 0x01;
        writer.WriteInt16(p + 17, 0);
        writer.WriteInt16(p + 19, 200);
        writer.WriteInt16(p + 21, 200);
        writer.WriteInt16(p + 23, 0);
        writer.WriteInt16(p + 25, 700);
        writer.WriteInt16(p + 27, -700);

        // 字形 3：复合字形，引用字形 1 并右移 50
        p = 64;
        writer.WriteInt16(p, -1);
        writer.WriteInt16(p + 2, 50);
        writer.WriteInt16(p + 4, 0);
        writer.WriteInt16(p + 6, 450);
        writer.WriteInt16(p + 8, 700);
        writer.WriteUInt16(p + 10, 0x0003);
        writer.WriteUInt16(p + 12, 1);
        writer.WriteInt16(p + 14, 50);
        writer.WriteInt16(p + 16, 0);

        return data;
    }

    private static Byte[] BuildKern()
    {
        // Microsoft 版本 0，一个水平格式 0 子表：'A' + 'B' 字距 -100
        var data = new Byte[24];
        var writer = new BigEndianWriter(data);
        writer.WriteUInt16(0, 0);
        writer.WriteUInt16(2, 1);
        writer.WriteUInt16(4, 0);
        writer.WriteUInt16(6, 20);
        writer.WriteUInt16(8, 0x0001);
        writer.WriteUInt16(10, 1);
        writer.WriteUInt16(12, 6);
        writer.WriteUInt16(14, 0);
        writer.WriteUInt16(16, 0);
        writer.WriteUInt16(18, 1);
        writer.WriteUInt16(20, 2);
        writer.WriteInt16(22, -100);

        return data;
    }

    private static Byte[] BuildOS2()
    {
        var data = new Byte[96];
        var writer = new BigEndianWriter(data);
        writer.WriteUInt16(0, 4);
        writer.WriteInt16(2, 600);
        writer.WriteUInt16(4, 400);
        writer.WriteUInt16(6, 5);
        writer.WriteUInt16(8, 0);
        writer.WriteInt16(10, 650);
        writer.WriteInt16(12, 600);
        writer.WriteInt16(14, 0);
        writer.WriteInt16(16, 75);
        writer.WriteInt16(18, 650);
        writer.WriteInt16(20, 600);
        writer.WriteInt16(22, 0);
        writer.WriteInt16(24, 350);
        writer.WriteInt16(26, 50);
        writer.WriteInt16(28, 250);
        writer.WriteInt16(30, 0);
        writer.WriteUInt32(42, 1);
        writer.WriteUInt32(46, 0);
        writer.WriteUInt32(50, 0);
        writer.WriteUInt32(54, 0);
        data[58] = (Byte)'T';
        data[59] = (Byte)'E';
        data[60] = (Byte)'S';
        data[61] = (Byte)'T';
        writer.WriteUInt16(62, 0x40);
        writer.WriteUInt16(64, 0x20);
        writer.WriteUInt16(66, 0xFFFF);
        writer.WriteInt16(68, 800);
        writer.WriteInt16(70, -200);
        writer.WriteInt16(72, 0);
        writer.WriteUInt16(74, 800);
        writer.WriteUInt16(76, 200);
        writer.WriteUInt32(78, 1);
        writer.WriteUInt32(82, 0);
        writer.WriteInt16(86, 500);
        writer.WriteInt16(88, 700);
        writer.WriteUInt16(90, 0);
        writer.WriteUInt16(92, 0x20);
        writer.WriteUInt16(94, 2);

        return data;
    }

    private static Byte[] BuildPost()
    {
        // post 表版本 3.0：不携带字形名
        var data = new Byte[32];
        var writer = new BigEndianWriter(data);
        writer.WriteUInt32(0, 0x00030000);
        writer.WriteInt16(8, -100);
        writer.WriteInt16(10, 50);

        return data;
    }

    private static Byte[] BuildName(String family)
    {
        // name 表格式 0：一个 Windows Unicode 家族名记录
        var data = new Byte[18 + family.Length * 2];
        var writer = new BigEndianWriter(data);
        writer.WriteUInt16(0, 0);
        writer.WriteUInt16(2, 1);
        writer.WriteUInt16(4, 18);
        writer.WriteUInt16(6, 3);
        writer.WriteUInt16(8, 1);
        writer.WriteUInt16(10, 0x0409);
        writer.WriteUInt16(12, 1);
        writer.WriteUInt16(14, (UInt16)(family.Length * 2));
        writer.WriteUInt16(16, 0);
        for (var i = 0; i < family.Length; i++) writer.WriteUInt16(18 + i * 2, family[i]);

        return data;
    }

    private sealed class BigEndianWriter(Byte[] data)
    {
        public void WriteUInt16(Int32 offset, UInt16 value)
        {
            data[offset] = (Byte)(value >> 8);
            data[offset + 1] = (Byte)value;
        }

        public void WriteInt16(Int32 offset, Int16 value) => WriteUInt16(offset, (UInt16)value);

        public void WriteUInt32(Int32 offset, UInt32 value)
        {
            data[offset] = (Byte)(value >> 24);
            data[offset + 1] = (Byte)(value >> 16);
            data[offset + 2] = (Byte)(value >> 8);
            data[offset + 3] = (Byte)value;
        }

        public void WriteInt64(Int32 offset, Int64 value)
        {
            WriteUInt32(offset, (UInt32)(value >> 32));
            WriteUInt32(offset + 4, (UInt32)value);
        }
    }
}
