using System.ComponentModel;

using NewLife.Imaging.Codecs.Jxl;

using Xunit;

namespace XUnitTest;

/// <summary>JPEG XL 前缀码（Huffman）测试</summary>
public class JxlHuffmanTests
{
    [Fact]
    [DisplayName("简单码按规范码分配并正确解码")]
    public void ReadsSimpleCode()
    {
        // selector=1（简单码），num_symbols=2，符号 {2, 0}，字母表 5 → max_bits=3
        var writer = new JxlBitWriter();
        writer.WriteBits(1, 2);
        writer.WriteBits(1, 2);
        writer.WriteBits(2, 3);
        writer.WriteBits(0, 3);

        var reader = new JxlBitReader(writer.ToArray());
        var table = JxlHuffmanDecoder.Read(reader, 5);

        // 规范码：符号 0 → 码字 0（1 位），符号 2 → 码字 1（1 位）
        var values = new JxlBitWriter();
        values.WriteBits(0, 1);
        values.WriteBits(1, 1);
        values.WriteBits(0, 1);

        var symbols = new JxlBitReader(values.ToArray());
        Assert.Equal(0, table.ReadSymbol(symbols));
        Assert.Equal(2, table.ReadSymbol(symbols));
        Assert.Equal(0, table.ReadSymbol(symbols));
    }

    [Fact]
    [DisplayName("单符号码表不消耗位")]
    public void SingleSymbolTakesNoBits()
    {
        var table = JxlHuffmanTable.Single(7);
        var reader = new JxlBitReader([0xFF]);

        Assert.Equal(7, table.ReadSymbol(reader));
        Assert.Equal(0, reader.Position);
    }

    [Fact]
    [DisplayName("等长码表按规范码的位反转码字解码")]
    public void BuildsCanonicalCodes()
    {
        // 四个符号码长都是 2：规范码 0/1/2/3 位反转后为 0/2/1/3
        var table = JxlHuffmanTable.FromLengths([2, 2, 2, 2]);

        var writer = new JxlBitWriter();
        writer.WriteBits(0, 2);
        writer.WriteBits(2, 2);
        writer.WriteBits(1, 2);
        writer.WriteBits(3, 2);

        var reader = new JxlBitReader(writer.ToArray());
        Assert.Equal(0, table.ReadSymbol(reader));
        Assert.Equal(1, table.ReadSymbol(reader));
        Assert.Equal(2, table.ReadSymbol(reader));
        Assert.Equal(3, table.ReadSymbol(reader));
    }
}
