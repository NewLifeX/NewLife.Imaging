using System.ComponentModel;
using NewLife.Imaging.Codecs.Jpeg;
using Xunit;

namespace XUnitTest;

/// <summary>JPEG 定点 DCT 的测试</summary>
public class JpegDctTests
{
    [Fact]
    [DisplayName("正向DCT_向量实现与标量实现逐系数一致")]
    public void ForwardVectorMatchesScalar()
    {
        var random = new Random(20261129);
        var vector = new Int32[64];
        var scalar = new Int32[64];
        for (var round = 0; round < 64; round++)
        {
            for (var i = 0; i < 64; i++) scalar[i] = random.Next(-128, 128);
            Array.Copy(scalar, vector, 64);

            JpegDct.Forward(vector);
            JpegDct.ForwardScalar(scalar);

            for (var i = 0; i < 64; i++)
                Assert.True(scalar[i] == vector[i], $"round={round} index={i} scalar={scalar[i]} vector={vector[i]}");
        }
    }

    [Fact]
    [DisplayName("正向DCT_单个系数激励与手算结果一致")]
    public void ForwardImpulse()
    {
        // 只有 (0,1) 位置为 1，两趟变换后第一行为 [1,1,1,0,-1,-1,-1,-1]
        var scalar = new Int32[64];
        scalar[1] = 1;
        JpegDct.ForwardScalar(scalar);
        Assert.Equal(new[] { 1, 1, 1, 0, -1, -1, -1, -1 }, scalar[..8]);

        var vector = new Int32[64];
        vector[1] = 1;
        JpegDct.Forward(vector);
        Assert.Equal(scalar, vector);
    }
}
