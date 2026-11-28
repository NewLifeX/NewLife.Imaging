using System.ComponentModel;
using NewLife.Imaging.Processing;
using Xunit;

namespace XUnitTest;

/// <summary>三通道与四通道整像素转换的向量化实现对照测试</summary>
public class PixelConvertTests
{
    /// <summary>三通道展开为四通道：覆盖向量块边界与标量尾段</summary>
    [Fact]
    [DisplayName("三通道展开四通道_各宽度与红蓝顺序_与标量一致")]
    public void ExpandMatchesScalar()
    {
        var random = new Random(20261129);
        for (var width = 1; width <= 80; width++)
            foreach (var swap in new[] { false, true })
            {
                var source = new Byte[width * 3];
                random.NextBytes(source);

                var actual = new Byte[width * 4];
                ImageProcessor.ExpandToFourChannels(source, actual, swap);

                var expected = new Byte[width * 4];
                for (var x = 0; x < width; x++)
                {
                    var s = x * 3;
                    var d = x * 4;
                    expected[d] = source[s + (swap ? 2 : 0)];
                    expected[d + 1] = source[s + 1];
                    expected[d + 2] = source[s + (swap ? 0 : 2)];
                    expected[d + 3] = 255;
                }

                Assert.Equal(expected, actual);
            }
    }

    /// <summary>四通道压缩为三通道：覆盖向量块边界与标量尾段</summary>
    [Fact]
    [DisplayName("四通道压缩三通道_各宽度与红蓝顺序_与标量一致")]
    public void NarrowMatchesScalar()
    {
        var random = new Random(20261130);
        for (var width = 1; width <= 80; width++)
            foreach (var swap in new[] { false, true })
            {
                var source = new Byte[width * 4];
                random.NextBytes(source);

                var actual = new Byte[width * 3];
                ImageProcessor.NarrowToThreeChannels(source, actual, swap);

                var expected = new Byte[width * 3];
                for (var x = 0; x < width; x++)
                {
                    var s = x * 4;
                    var d = x * 3;
                    expected[d] = source[s + (swap ? 2 : 0)];
                    expected[d + 1] = source[s + 1];
                    expected[d + 2] = source[s + (swap ? 0 : 2)];
                }

                Assert.Equal(expected, actual);
            }
    }

    /// <summary>目标缓冲区末尾不得被写过：向量实现只能写满像素所需的字节</summary>
    [Fact]
    [DisplayName("压缩三通道_不越界写目标行尾")]
    public void NarrowDoesNotOverrun()
    {
        var width = 5;
        var source = new Byte[width * 4];
        new Random(7).NextBytes(source);

        // 尾部留 8 字节哨兵，确认只写前 width*3 字节
        var actual = new Byte[width * 3 + 8];
        actual.AsSpan().Fill(0xCC);
        ImageProcessor.NarrowToThreeChannels(source.AsSpan(0, width * 4), actual.AsSpan(0, width * 3), true);

        for (var i = width * 3; i < actual.Length; i++) Assert.Equal((Byte)0xCC, actual[i]);
    }
}
