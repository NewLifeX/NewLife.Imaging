using System.ComponentModel;
using NewLife.Imaging.Codecs.Avif;
using Xunit;

namespace XUnitTest;

/// <summary>AVIF 高位深色度上采样的单元测试</summary>
/// <remarks>
/// 高位深样本难以随包分发，这里直接验证上采样核与位深无关的数值性质：
/// 4 抽头双线性权重、边缘钳位、奇偶行相位，以及 10/12 位下的数值范围不塌缩。
/// </remarks>
public class AvifColorConverterTests
{
    [Fact]
    [DisplayName("2×1 上采样到 4×1 时偶数位取左邻、奇数位取右邻")]
    public void UpsampleHorizontalUsesBilinearNeighbors()
    {
        // 源 [0, 100]，目标 4 列
        var plane = new Int32[] { 0, 100 };
        var result = AvifColorConverter.Upsample(plane, 2, 2, 1, 4, 1);

        // x=0: u=0，邻位钳位到 0 → (3*0+0+2)>>2 = 0
        // x=1: u=0，邻位=1 → (3*0+100+2)>>2 = 25
        // x=2: u=1，邻位=0 → (3*100+0+2)>>2 = 75
        // x=3: u=1，邻位钳位到 1 → (3*100+100+2)>>2 = 100
        Assert.Equal([0, 25, 75, 100], result);
    }

    [Fact]
    [DisplayName("1×2 上采样到 1×2 之外的纵向权重与横向一致")]
    public void UpsampleVerticalUsesBilinearNeighbors()
    {
        var plane = new Int32[] { 0, 100 };
        var result = AvifColorConverter.Upsample(plane, 1, 1, 2, 1, 4);

        Assert.Equal([0, 25, 75, 100], result);
    }

    [Fact]
    [DisplayName("10 位上采样保持高位深动态范围不塌缩到 8 位")]
    public void UpsampleKeepsTenBitRange()
    {
        var plane = new Int32[] { 0, 1023 };
        var result = AvifColorConverter.Upsample(plane, 2, 2, 1, 4, 1);

        // x=1: (3*0 + 1023 + 2) >> 2 = 256；x=2: (3*1023 + 0 + 2) >> 2 = 767
        Assert.Equal([0, 256, 767, 1023], result);
        Assert.True(result[3] > 255, "10 位上采样结果被压回 8 位范围");
    }

    [Fact]
    [DisplayName("12 位上采样相邻取值差不超过 1")]
    public void UpsampleIsMonotonicForTwelveBit()
    {
        var plane = new Int32[8];
        for (var i = 0; i < plane.Length; i++) plane[i] = i * 585;

        var result = AvifColorConverter.Upsample(plane, 8, 8, 1, 16, 1);

        Assert.Equal(16, result.Length);
        for (var i = 1; i < result.Length; i++)
            Assert.InRange(result[i] - result[i - 1], 0, 586);

        Assert.Equal(0, result[0]);
        Assert.True(result[result.Length - 1] > 2048, "12 位上采样结果被压回低动态范围");
    }

    [Fact]
    [DisplayName("行距大于有效宽度时上采样不串行")]
    public void UpsampleRespectsStride()
    {
        // 有效宽度 2，行距 4，填充字节必须被忽略
        var plane = new Int32[] { 0, 100, 9999, 9999 };
        var result = AvifColorConverter.Upsample(plane, 4, 2, 1, 4, 1);

        Assert.Equal([0, 25, 75, 100], result);
    }

    [Fact]
    [DisplayName("源尺寸等于目标尺寸时原样返回不复制")]
    public void UpsampleReturnsSameInstanceWhenNoScaling()
    {
        var plane = new Int32[] { 1, 2, 3, 4 };
        var result = AvifColorConverter.Upsample(plane, 2, 2, 2, 2, 2);

        Assert.Same(plane, result);
    }

    [Fact]
    [DisplayName("空平面返回空结果不抛异常")]
    public void UpsampleHandlesEmptyPlane()
    {
        var result = AvifColorConverter.Upsample([], 0, 0, 0, 0, 0);

        Assert.Empty(result);
    }

    [Fact]
    [DisplayName("带环路恢复的帧被判定为尚未支持")]
    public void LoopRestorationFrameIsUnsupported()
    {
        var frame = new Av1FrameInfo { UsesLr = true };

        Assert.True(AvifImageDecoder.IsUnsupportedFrame(new Av1SequenceInfo(), frame));
    }

    [Fact]
    [DisplayName("开启超分辨率的序列被判定为尚未支持")]
    public void SuperResSequenceIsUnsupported()
    {
        var sequence = new Av1SequenceInfo { EnableSuperRes = true };

        Assert.True(AvifImageDecoder.IsUnsupportedFrame(sequence, new Av1FrameInfo()));
    }

    [Fact]
    [DisplayName("普通帧与空帧不被误判为不支持")]
    public void PlainFrameIsSupported()
    {
        Assert.False(AvifImageDecoder.IsUnsupportedFrame(new Av1SequenceInfo(), new Av1FrameInfo()));
        Assert.False(AvifImageDecoder.IsUnsupportedFrame(new Av1SequenceInfo(), null));
    }
}
