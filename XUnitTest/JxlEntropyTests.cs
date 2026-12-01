using System.ComponentModel;

using NewLife.Imaging.Codecs.Jxl;

using Xunit;

namespace XUnitTest;

/// <summary>JPEG XL 熵编码基础测试</summary>
/// <remarks>
/// <see cref="JxlHybridUintConfig"/> 的用例取自 libjxl <c>HybridUintConfig</c> 注释中的示例；
/// 直方图与 rANS 用例做写出/读回对拍，rANS 额外校验终止状态。
/// </remarks>
public class JxlEntropyTests
{
    [Theory]
    [InlineData(0u, 0, 0, 0u)]
    [InlineData(15u, 15, 0, 0u)]
    [InlineData(16u, 16, 2, 0u)]
    [InlineData(17u, 16, 2, 1u)]
    [InlineData(20u, 17, 2, 0u)]
    [InlineData(24u, 18, 2, 0u)]
    [InlineData(28u, 19, 2, 0u)]
    [InlineData(32u, 20, 3, 0u)]
    [InlineData(65535u, 63, 13, 8191u)]
    [DisplayName("混合整数按 libjxl 示例拆分 token 与附加位")]
    public void HybridUintMatchesReference(UInt32 value, Int32 token, Int32 extraBits, UInt32 extra)
    {
        var config = new JxlHybridUintConfig(4, 2, 0);
        config.Encode(value, out var actualToken, out var actualExtra, out var actualBits);
        Assert.Equal(token, actualToken);
        Assert.Equal(extraBits, actualBits);
        Assert.Equal(extra, actualExtra);
        Assert.Equal(value, config.Decode(actualToken, actualExtra));
    }

    [Theory]
    [InlineData(0, 0, 0)]
    [InlineData(1, 0, 0)]
    [InlineData(3, 2, 1)]
    [InlineData(4, 2, 0)]
    [InlineData(8, 3, 2)]
    [DisplayName("混合整数在多种配置下往返一致")]
    public void HybridUintRoundTrips(Int32 splitExponent, Int32 msb, Int32 lsb)
    {
        var config = new JxlHybridUintConfig(splitExponent, msb, lsb);
        var random = new Random(splitExponent * 31 + msb * 7 + lsb);
        for (var i = 0; i < 2000; i++)
        {
            var value = (UInt32)random.Next(0, 1 << 20);
            config.Encode(value, out var token, out var extra, out var bits);
            Assert.True(bits >= 0);
            Assert.Equal(value, config.Decode(token, extra));
        }
    }

    [Theory]
    [InlineData(8, 4, 2, 0)]
    [InlineData(8, 5, 1, 1)]
    [InlineData(5, 5, 0, 0)]
    [InlineData(6, 2, 1, 1)]
    [DisplayName("混合整数配置按 libjxl 规则读写一致")]
    public void HybridUintConfigRoundTrips(Int32 logAlpha, Int32 splitExponent, Int32 msb, Int32 lsb)
    {
        var writer = new JxlBitWriter();
        new JxlHybridUintConfig(splitExponent, msb, lsb).Write(writer, logAlpha);

        var reader = new JxlBitReader(writer.ToArray());
        var actual = JxlHybridUintConfig.Read(reader, logAlpha);
        Assert.Equal(splitExponent, actual.SplitExponent);
        Assert.Equal(msb, actual.MsbInToken);
        Assert.Equal(lsb, actual.LsbInToken);
        Assert.Equal(writer.BitCount, reader.Position);
    }

    [Fact]
    [DisplayName("平铺直方图写出后读回为等概率计数")]
    public void FlatHistogramRoundTrips()
    {
        foreach (var size in new[] { 2, 4, 8, 16, 256 })
        {
            var writer = new JxlBitWriter();
            JxlAnsHistogram.WriteFlat(writer, size);

            var reader = new JxlBitReader(writer.ToArray());
            Assert.True(JxlAnsHistogram.TryRead(reader, out var counts));
            Assert.Equal(size, counts.Length);
            Assert.All(counts, e => Assert.Equal(JxlAnsHistogram.Total / size, e));
            Assert.Equal(writer.BitCount, reader.Position);
        }
    }

    [Fact]
    [DisplayName("单符号与双符号直方图往返一致")]
    public void SimpleHistogramRoundTrips()
    {
        var writer = new JxlBitWriter();
        JxlAnsHistogram.WriteSingle(writer, 37);
        var reader = new JxlBitReader(writer.ToArray());
        Assert.True(JxlAnsHistogram.TryRead(reader, out var single));
        Assert.Equal(38, single.Length);
        Assert.Equal(JxlAnsHistogram.Total, single[37]);

        writer = new JxlBitWriter();
        JxlAnsHistogram.WriteDouble(writer, 3, 1000, 200);
        reader = new JxlBitReader(writer.ToArray());
        Assert.True(JxlAnsHistogram.TryRead(reader, out var pair));
        Assert.Equal(201, pair.Length);
        Assert.Equal(1000, pair[3]);
        Assert.Equal(JxlAnsHistogram.Total - 1000, pair[200]);
    }

    [Fact]
    [DisplayName("计数归一化后总和为概率表大小")]
    public void NormalizeKeepsTotal()
    {
        var counts = JxlAnsHistogram.Normalize([7, 1, 1, 1]);
        Assert.Equal(JxlAnsHistogram.Total, counts.Sum());
        Assert.All(counts, e => Assert.True(e > 0));
        Assert.True(counts[0] > counts[1]);
    }

    [Theory]
    [InlineData(2, 1)]
    [InlineData(4, 37)]
    [InlineData(16, 200)]
    [InlineData(256, 1000)]
    [DisplayName("平铺直方图的 rANS 编解码往返一致且终止状态正确")]
    public void AnsRoundTrips(Int32 alphabetSize, Int32 count)
    {
        var random = new Random(alphabetSize * 131 + count);
        var symbols = new Int32[count];
        for (var i = 0; i < count; i++) symbols[i] = random.Next(alphabetSize);

        var writer = new JxlBitWriter();
        JxlAnsHistogram.WriteFlat(writer, alphabetSize);
        var histogramBits = writer.BitCount;

        var encoder = new JxlAnsEncoder(alphabetSize);
        for (var i = count - 1; i >= 0; i--) encoder.Encode(symbols[i]);
        encoder.Write(writer);

        var reader = new JxlBitReader(writer.ToArray(), histogramBits);
        var decoder = new JxlAnsDecoder(reader, alphabetSize);
        for (var i = 0; i < count; i++) Assert.Equal(symbols[i], decoder.Decode());
        Assert.Equal(JxlAnsDecoder.Signature, decoder.State);
    }

    [Fact]
    [DisplayName("退化字母表上的 rANS 不改变状态")]
    public void AnsSingleSymbolKeepsState()
    {
        var writer = new JxlBitWriter();
        var encoder = new JxlAnsEncoder(1);
        for (var i = 0; i < 100; i++) encoder.Encode(0);
        encoder.Write(writer);

        var reader = new JxlBitReader(writer.ToArray());
        var decoder = new JxlAnsDecoder(reader, 1);
        for (var i = 0; i < 100; i++) Assert.Equal(0, decoder.Decode());
        Assert.Equal(JxlAnsDecoder.Signature, decoder.State);
        Assert.Equal(writer.BitCount, reader.Position);
    }

    [Fact]
    [DisplayName("非 2 的幂字母表被拒绝")]
    public void RejectsNonPowerOfTwoAlphabet()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => JxlAnsHistogram.WriteFlat(new JxlBitWriter(), 3));
        Assert.Throws<ArgumentOutOfRangeException>(() => new JxlAnsEncoder(100));
    }
}
