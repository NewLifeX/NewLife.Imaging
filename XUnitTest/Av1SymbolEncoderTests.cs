using System.ComponentModel;
using NewLife.Imaging.Codecs.Avif;
using Xunit;

namespace XUnitTest;

/// <summary>AV1 符号编码器与解码器的往返测试</summary>
/// <remarks>
/// 符号编码器与解码器必须精确互逆：任意符号序列编码后再解码，应逐个还原。
/// 这是 AV1 帧内编码器（CODEC-45a）正确性的基础。
/// </remarks>
public class Av1SymbolEncoderTests
{
    private static UInt16[] BinaryCdf() => [1 << 14, 1 << 15, 0];

    private static UInt16[] UniformCdf(Int32 n)
    {
        var cdf = new UInt16[n + 1];
        for (var i = 0; i < n; i++) cdf[i] = (UInt16)((i + 1) << 15 / n);
        cdf[n] = 0;

        return cdf;
    }

    private static Byte[] Encode(Int32[] symbols, UInt16[] cdf)
    {
        // 测试统一在禁用 CDF 自适应的口径下做往返（两侧 CDF 保持静态）
        var encoder = new Av1SymbolEncoder { DisableCdfUpdate = true };
        var length = encoder.WriteSymbols(cdf, symbols);

        return encoder.GetBytes(length).ToArray();
    }

    [Fact]
    [DisplayName("单符号编码后能还原")]
    public void RoundTripsSingleSymbol()
    {
        foreach (var symbol in new[] { 0, 1 })
        {
            var data = Encode([symbol], BinaryCdf());
            var decoder = new Av1SymbolDecoder(data, 0, data.Length) { DisableCdfUpdate = true };

            Assert.Equal(symbol, decoder.ReadSymbol(BinaryCdf(), false));
        }
    }

    [Theory]
    [DisplayName("符号序列编码后逐个还原")]
    [InlineData(new[] { 0, 1 })]
    [InlineData(new[] { 1, 0 })]
    [InlineData(new[] { 0, 0 })]
    [InlineData(new[] { 1, 1 })]
    [InlineData(new[] { 0, 1, 0 })]
    [InlineData(new[] { 1, 0, 1 })]
    [InlineData(new[] { 1, 1, 1, 0, 0, 1 })]
    [InlineData(new[] { 0, 0, 0, 0, 0, 0 })]
    [InlineData(new[] { 1, 1, 1, 1, 1, 1 })]
    [InlineData(new[] { 0, 1, 0, 1, 1, 0, 1, 1 })]
    public void RoundTripsBinarySymbols(Int32[] symbols)
    {
        var data = Encode(symbols, BinaryCdf());

        Assert.NotEmpty(data);
        var decoder = new Av1SymbolDecoder(data, 0, data.Length) { DisableCdfUpdate = true };
        for (var i = 0; i < symbols.Length; i++)
            Assert.Equal(symbols[i], decoder.ReadSymbol(BinaryCdf(), false));
    }

    [Fact]
    [DisplayName("多符号字母表编码后逐个还原")]
    public void RoundTripsMultiSymbols()
    {
        var symbols = new[] { 0, 4, 2, 2, 0, 3, 4, 1, 1, 4, 3, 0, 2, 4, 4, 3 };
        var data = Encode(symbols, UniformCdf(5));

        var decoder = new Av1SymbolDecoder(data, 0, data.Length) { DisableCdfUpdate = true };
        for (var i = 0; i < symbols.Length; i++)
            Assert.Equal(symbols[i], decoder.ReadSymbol(UniformCdf(5), false));
    }

    [Fact]
    [DisplayName("长序列往返保持一致")]
    public void RoundTripsLongSequence()
    {
        var random = new Random(20261214);
        var symbols = new Int32[120];
        for (var i = 0; i < symbols.Length; i++) symbols[i] = random.Next(2);

        var data = Encode(symbols, BinaryCdf());

        var decoder = new Av1SymbolDecoder(data, 0, data.Length) { DisableCdfUpdate = true };
        for (var i = 0; i < symbols.Length; i++)
            Assert.Equal(symbols[i], decoder.ReadSymbol(BinaryCdf(), false));
    }

    [Fact]
    [DisplayName("启用 CDF 自适应时编码与解码状态同步")]
    public void RoundTripsWithAdaptation()
    {
        var symbols = new[] { 1, 1, 1, 0, 1, 1, 0, 0, 1, 1, 1, 1, 0, 1, 1, 1 };

        var encoder = new Av1SymbolEncoder();
        var length = encoder.WriteSymbols(BinaryCdf(), symbols);
        var data = encoder.GetBytes(length).ToArray();

        // 解码端自适应；两类 CDF 状态不同，但必须解出同一序列
        var decoderCdf = BinaryCdf();
        var decoder = new Av1SymbolDecoder(data, 0, data.Length);
        for (var i = 0; i < symbols.Length; i++)
            Assert.Equal(symbols[i], decoder.ReadSymbol(decoderCdf));

        // 自适应确实发生了（与初始值不同）
        Assert.NotEqual(1 << 14, (Int32)decoderCdf[0]);
    }

    [Fact]
    [DisplayName("编码器拒绝越界符号")]
    public void EncoderRejectsOutOfRangeSymbol()
    {
        var encoder = new Av1SymbolEncoder();
        var cdf = UniformCdf(4);

        Assert.Throws<ArgumentOutOfRangeException>(() => encoder.WriteSymbols(cdf, [4]));
        Assert.Throws<ArgumentOutOfRangeException>(() => encoder.WriteSymbols(cdf, [-1]));
    }

    [Fact]
    [DisplayName("空 CDF 参数被拒绝")]
    public void EncoderRejectsNullCdf()
    {
        var encoder = new Av1SymbolEncoder();

        Assert.Throws<ArgumentNullException>(() => encoder.WriteSymbols(null, [0]));
        Assert.Throws<ArgumentNullException>(() => encoder.WriteSymbols(BinaryCdf(), null));
    }
}
