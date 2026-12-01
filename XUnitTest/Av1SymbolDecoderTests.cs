using NewLife.Imaging.Codecs.Avif;
using System.ComponentModel;
using Xunit;

namespace XUnitTest;

/// <summary>AV1 符号解码器测试</summary>
/// <remarks>
/// 期望值由按 AV1 规范 8.2 节独立编写的一份参考实现（Python）生成，与本托管实现互为对照：
/// 覆盖多字母表混合解码、CDF 自适应开/关、定长字面量，以及码流耗尽后补零（SymbolMaxBits 为负）的路径。
/// </remarks>
public class Av1SymbolDecoderTests
{
    private static readonly Byte[] _data =
    [
        22, 5, 152, 3, 53, 25, 196, 11, 90, 62, 18, 135, 142, 70, 135, 189,
        171, 113, 137, 180, 169, 7, 79, 31, 98, 94, 191, 166, 174, 170, 222, 28,
        233, 28, 202, 220, 8, 3, 209, 169, 252, 85, 22, 174, 66, 16, 103, 68,
        169, 44, 108, 128, 199, 89, 42, 206, 37, 198, 49, 173, 144, 55, 242, 17,
        80, 218, 247, 239, 170, 100, 241, 52, 249, 157, 55, 156, 27, 101, 176, 76,
        173, 223, 216, 110, 102, 193, 42, 160, 38, 241, 117, 153, 111, 113, 147, 11,
    ];

    private static readonly UInt16[][] _cdfs =
    [
        [4403, 32768],
        [28283, 31328, 32768],
        [4274, 7798, 17834, 19420, 32768],
        [3381, 5079, 7735, 9939, 12979, 15692, 23633, 32768],
        [951, 8371, 11749, 15258, 17369, 20412, 21366, 22625, 24245, 24307, 26057, 27537, 27575, 30223, 30883, 32768],
    ];

    private static readonly Int32[] _counts = [20, 20, 20, 20, 10];

    [Fact]
    [DisplayName("逐符号解码与参考实现一致（CDF 自适应）")]
    public void DecodesAdaptiveSymbols()
    {
        var expected = new[]
        {
            0, 1, 1, 1, 1, 1, 0, 1, 1, 1, 1, 0, 1, 1, 1, 1,
            0, 1, 1, 0, 0, 0, 0, 0, 0, 1, 0, 0, 0, 1, 0, 0,
            0, 0, 0, 0, 0, 0, 0, 0, 4, 2, 4, 4, 4, 0, 4, 1,
            1, 2, 2, 2, 2, 2, 4, 4, 4, 2, 4, 2, 3, 4, 0, 3,
            5, 7, 7, 7, 4, 4, 5, 6, 4, 4, 4, 4, 7, 5, 6, 6,
            1, 10, 1, 15, 2, 1, 1, 1, 11, 1,
        };

        var decoder = new Av1SymbolDecoder(_data, 0, _data.Length);
        var actual = new List<Int32>();
        for (var i = 0; i < _cdfs.Length; i++)
        {
            var cdf = Clone(_cdfs[i]);
            for (var k = 0; k < _counts[i]; k++) actual.Add(decoder.ReadSymbol(cdf));
        }

        Assert.Equal(expected, actual);
        Assert.Equal(1, decoder.ReadLiteral(3));
        Assert.Equal(17, decoder.ReadLiteral(5));
        Assert.Equal(243, decoder.ReadLiteral(8));
        Assert.Equal(588, decoder.MaxBits);
    }

    [Fact]
    [DisplayName("关闭 CDF 自适应后解码序列变化且与参考实现一致")]
    public void DecodesWithoutAdaptation()
    {
        var expected = new[]
        {
            0, 1, 1, 1, 1, 1, 1, 0, 1, 1, 1, 1, 1, 1, 1, 1,
            1, 1, 1, 1, 0, 0, 1, 0, 0, 0, 0, 0, 0, 0, 0, 0,
            0, 0, 0, 0, 0, 0, 1, 0, 4, 2, 2, 4, 2, 4, 2, 4,
            4, 2, 4, 2, 4, 2, 4, 0, 2, 4, 4, 4, 7, 0, 5, 4,
            6, 0, 0, 5, 7, 3, 7, 5, 6, 7, 4, 3, 7, 7, 7, 4,
            1, 2, 3, 3, 13, 13, 13, 7, 1, 1,
        };

        var decoder = new Av1SymbolDecoder(_data, 0, _data.Length) { DisableCdfUpdate = true };
        var actual = new List<Int32>();
        for (var i = 0; i < _cdfs.Length; i++)
        {
            var cdf = Clone(_cdfs[i]);
            for (var k = 0; k < _counts[i]; k++) actual.Add(decoder.ReadSymbol(cdf));
        }

        Assert.Equal(expected, actual);

        // CDF 未被改写
        var fixedCdf = Clone(_cdfs[0]);
        var untouched = new Av1SymbolDecoder(_data, 0, _data.Length) { DisableCdfUpdate = true };
        untouched.ReadSymbol(fixedCdf);
        Assert.Equal(_cdfs[0], fixedCdf[.._cdfs[0].Length]);
        Assert.Equal(0, fixedCdf[^1]);
    }

    [Fact]
    [DisplayName("码流耗尽后以零补齐继续解码且 MaxBits 转负")]
    public void DecodesPastEndWithZeroPadding()
    {
        Byte[] data = [0x5A, 0x3C, 0x91];
        var cdf = new UInt16[] { 12233, 15172, 20094, 32768, 0 };
        var expected = new[] { 0, 3, 3, 3, 0, 0, 0, 0, 2, 2, 0, 3 };

        var decoder = new Av1SymbolDecoder(data, 0, data.Length);
        var actual = new Int32[expected.Length];
        for (var i = 0; i < actual.Length; i++) actual[i] = decoder.ReadSymbol(cdf);

        Assert.Equal(expected, actual);
        Assert.Equal(-11, decoder.MaxBits);
    }

    [Fact]
    [DisplayName("CDF 长度非法时拒绝解码")]
    public void RejectsShortCdf() =>
        Assert.Throws<ArgumentException>(() => new Av1SymbolDecoder(_data, 0, _data.Length).ReadSymbol([16384, 0]));

    private static UInt16[] Clone(UInt16[] cdf)
    {
        var result = new UInt16[cdf.Length + 1];
        Array.Copy(cdf, result, cdf.Length);

        return result;
    }
}
