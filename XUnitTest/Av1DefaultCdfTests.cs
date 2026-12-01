using NewLife.Imaging.Codecs.Avif;
using System.ComponentModel;
using System.Reflection;
using Xunit;

namespace XUnitTest;

/// <summary>AV1 默认 CDF 表测试</summary>
/// <remarks>
/// 表数据由 AV1 规范附录 A 机械提取，这里校验其结构不变量（行宽一致、末项 32768、计数位为 0、单调递增），
/// 并抽查若干与规范原文一致的数值，防止提取或改写时出错。
/// </remarks>
public class Av1DefaultCdfTests
{
    [Fact]
    [DisplayName("所有默认 CDF 表结构与规范一致")]
    public void AllTablesAreWellFormed()
    {
        var type = typeof(Av1SymbolDecoder).Assembly.GetType("NewLife.Imaging.Codecs.Avif.Av1DefaultCdf", true);
        var tables = type.GetFields(BindingFlags.Public | BindingFlags.Static)
            .Where(e => e.FieldType == typeof(UInt16[]))
            .ToArray();

        Assert.Equal(95, tables.Length);

        foreach (var field in tables)
        {
            var name = field.Name;
            var rows = (Int32)type.GetField(name + "Rows", BindingFlags.Public | BindingFlags.Static).GetRawConstantValue();
            var width = (Int32)type.GetField(name + "Width", BindingFlags.Public | BindingFlags.Static).GetRawConstantValue();
            var data = (UInt16[])field.GetValue(null);

            Assert.Equal(rows * width, data.Length);
            Assert.True(width >= 3, $"{name} 列数过小：{width}");

            for (var r = 0; r < rows; r++)
            {
                var row = data.AsSpan(r * width, width);
                Assert.Equal(32768, row[width - 2]);
                Assert.Equal(0, row[width - 1]);
                for (var i = 0; i < width - 2; i++) Assert.True(row[i] < row[i + 1], $"{name} 第 {r} 行未单调递增");
            }
        }
    }

    [Fact]
    [DisplayName("默认 CDF 数值与规范原文抽查一致")]
    public void SpotChecksMatchSpec()
    {
        Assert.Equal(25, Av1DefaultCdf.IntraFrameYModeRows);
        Assert.Equal(14, Av1DefaultCdf.IntraFrameYModeWidth);
        Assert.Equal(new UInt16[] { 15588, 17027, 19338, 20218, 20682, 21110, 21825, 23244, 24189, 28165, 29093, 30466, 32768, 0 }, Av1DefaultCdf.IntraFrameYMode[..14]);

        Assert.Equal(4, Av1DefaultCdf.YModeRows);
        Assert.Equal(14, Av1DefaultCdf.YModeWidth);
        Assert.Equal(new UInt16[] { 22801, 23489, 24293, 24756, 25601, 26123, 26606, 27418, 27945, 29228, 29685, 30349, 32768, 0 }, Av1DefaultCdf.YMode[..14]);

        // 分区表按块尺寸不同列数唯一：8x8 5 列、16x16/32x32/64x64 11 列、128x128 9 列
        Assert.Equal(5, Av1DefaultCdf.PartitionW8Width);
        Assert.Equal(11, Av1DefaultCdf.PartitionW16Width);
        Assert.Equal(11, Av1DefaultCdf.PartitionW32Width);
        Assert.Equal(11, Av1DefaultCdf.PartitionW64Width);
        Assert.Equal(9, Av1DefaultCdf.PartitionW128Width);
        Assert.Equal(4, Av1DefaultCdf.PartitionW8Rows);

        // segment_id_predicted 的规范原文写作 128 * 128
        Assert.Equal(16384, Av1DefaultCdf.SegmentIdPredicted[0]);
        Assert.Equal(3, Av1DefaultCdf.SegmentIdPredictedRows);
        Assert.Equal(3, Av1DefaultCdf.SegmentIdPredictedWidth);
    }

    [Fact]
    [DisplayName("用默认 CDF 的副本解码符号落在字母表范围内")]
    public void DecodesSymbolsWithinAlphabet()
    {
        // 语义检查：默认表可直接作为 read_symbol 的输入，解码结果不会越界，且副本被自适应改写而原表不变
        var original = Av1DefaultCdf.YMode[..Av1DefaultCdf.YModeWidth].ToArray();
        var cdf = original.ToArray();
        var decoder = new Av1SymbolDecoder([0x00, 0x1F, 0x80, 0xFF] , 0, 4);

        for (var i = 0; i < 8; i++)
        {
            var symbol = decoder.ReadSymbol(cdf);
            Assert.InRange(symbol, 0, Av1DefaultCdf.YModeWidth - 2);
        }

        Assert.Equal(original.ToArray()[..^1], Av1DefaultCdf.YMode[..(Av1DefaultCdf.YModeWidth - 1)]);
        Assert.NotEqual(original, cdf);
    }
}
