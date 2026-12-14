using System.ComponentModel;

using NewLife.Imaging.Codecs.Avif;

using Xunit;

namespace XUnitTest;

/// <summary>AV1 正向变换与量化往返测试</summary>
/// <remarks>
/// 正变换按反变换算子求逆构造：正变换后直接交给解码端 <see cref="Av1Transforms.Inverse2D"/> 应近似还原残差。
/// 量化链路在低量化索引下误差应受控，这是 AV1 帧内编码器（CODEC-45b）量化链路正确性的判据。
/// </remarks>
public class Av1ForwardTransformTests
{
    [Theory]
    [DisplayName("4x4 正变换后反变换近似还原残差")]
    [InlineData(9)]
    [InlineData(0)]
    public void RoundTrips4x4(Int32 typeValue)
    {
        var type = (Av1TxType)typeValue;
        var residual = new Int32[16];
        for (var i = 0; i < residual.Length; i++) residual[i] = ((i % 4) * 8) + ((i / 4) * 3) - 10;

        var coeffs = new Int32[16];
        Av1ForwardTransforms.Forward2D(Av1TxSize.Tx4x4, type, false, 8, residual, coeffs);

        var reconstructed = new Int32[16];
        Av1Transforms.Inverse2D(Av1TxSize.Tx4x4, type, false, 8, coeffs, reconstructed);

        var max = 0;
        for (var i = 0; i < 16; i++)
        {
            var diff = Math.Abs(reconstructed[i] - residual[i]);
            if (diff > max) max = diff;
        }

        Assert.True(max <= 2, $"4x4 {type} 变换往返误差 {max} 过大");
    }

    [Theory]
    [DisplayName("8x8 正变换后反变换近似还原残差")]
    [InlineData(0)]
    [InlineData(3)]
    public void RoundTrips8x8(Int32 typeValue)
    {
        var type = (Av1TxType)typeValue;
        var residual = new Int32[64];
        for (var i = 0; i < 64; i++) residual[i] = ((i % 8) * 4) + ((i / 8) * 2) - 20;

        var coeffs = new Int32[64];
        Av1ForwardTransforms.Forward2D(Av1TxSize.Tx8x8, type, false, 8, residual, coeffs);

        var reconstructed = new Int32[64];
        Av1Transforms.Inverse2D(Av1TxSize.Tx8x8, type, false, 8, coeffs, reconstructed);

        var max = 0;
        for (var i = 0; i < 64; i++)
        {
            var diff = Math.Abs(reconstructed[i] - residual[i]);
            if (diff > max) max = diff;
        }

        Assert.True(max <= 2, $"8x8 {type} 变换往返误差 {max} 过大");
    }

    [Fact]
    [DisplayName("4x4 DCT 低量化索引量化链路误差受控")]
    public void QuantizeLowIndexControlled()
    {
        var residual = new Int32[16];
        for (var i = 0; i < residual.Length; i++) residual[i] = ((i % 4) * 8) + ((i / 4) * 3) - 10;

        var coeffs = new Int32[16];
        Av1ForwardTransforms.Forward2D(Av1TxSize.Tx4x4, Av1TxType.DctDct, false, 8, residual, coeffs);

        var quant = new Int32[16];
        Av1Quantizer.Quantize(coeffs, quant, Av1TxSize.Tx4x4, 8, 20, 0, null);

        var dequant = new Int32[16];
        var dc = Av1Quantizer.DcStep(8, 20);
        var ac = Av1Quantizer.AcStep(8, 20);
        var denom = Av1Quantizer.DqDenom(Av1TxSize.Tx4x4);
        for (var i = 0; i < 16; i++)
        {
            var q = i == 0 ? dc : ac;
            dequant[i] = quant[i] * q / denom;
        }

        var reconstructed = new Int32[16];
        Av1Transforms.Inverse2D(Av1TxSize.Tx4x4, Av1TxType.DctDct, false, 8, dequant, reconstructed);

        var max = 0;
        for (var i = 0; i < 16; i++)
        {
            var diff = Math.Abs(reconstructed[i] - residual[i]);
            if (diff > max) max = diff;
        }

        Assert.True(max <= 8, $"4x4 DCT 量化往返最大误差 {max} 过大");
    }

    [Fact]
    [DisplayName("32x32 DCT 正变换后反变换近似还原残差")]
    public void RoundTrips32x32Dct()
    {
        var residual = new Int32[32 * 32];
        for (var i = 0; i < residual.Length; i++) residual[i] = ((i % 32) * 2) + ((i / 32) * 2) - 40;

        var coeffs = new Int32[32 * 32];
        Av1ForwardTransforms.Forward2D(Av1TxSize.Tx32x32, Av1TxType.DctDct, false, 8, residual, coeffs);

        var reconstructed = new Int32[32 * 32];
        Av1Transforms.Inverse2D(Av1TxSize.Tx32x32, Av1TxType.DctDct, false, 8, coeffs, reconstructed);

        var max = 0;
        for (var i = 0; i < residual.Length; i++)
        {
            var diff = Math.Abs(reconstructed[i] - residual[i]);
            if (diff > max) max = diff;
        }

        Assert.True(max <= 4, $"32x32 DCT 往返误差 {max} 过大");
    }
}
