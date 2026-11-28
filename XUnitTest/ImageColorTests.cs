using System.ComponentModel;
using NewLife.Imaging.Drawing;
using Xunit;

namespace XUnitTest;

/// <summary>绘制颜色单元测试</summary>
public class ImageColorTests
{
    [Fact]
    [DisplayName("静态颜色与工厂方法返回预期分量")]
    public void StaticColorsAndFactories()
    {
        Assert.Equal(new ImageColor(255, 255, 255, 255), ImageColor.White);
        Assert.Equal(new ImageColor(0, 0, 0, 255), ImageColor.Black);
        Assert.Equal(new ImageColor(255, 0, 0, 255), ImageColor.Red);
        Assert.Equal(new ImageColor(0, 255, 0, 255), ImageColor.Green);
        Assert.Equal(new ImageColor(0, 0, 255, 255), ImageColor.Blue);
        Assert.Equal(new ImageColor(0, 0, 0, 0), ImageColor.Transparent);

        Assert.Equal((Byte)255, ImageColor.FromRgb(1, 2, 3).A);
        Assert.Equal(new ImageColor(1, 2, 3, 9), ImageColor.FromArgb(9, 1, 2, 3));
    }

    [Fact]
    [DisplayName("颜色相等性、哈希与十六进制格式一致")]
    public void EqualityAndFormatting()
    {
        var color = ImageColor.FromArgb(0x80, 0x12, 0x34, 0x56);
        var same = ImageColor.FromArgb(0x80, 0x12, 0x34, 0x56);

        Assert.Equal(color, same);
        Assert.True(color.Equals(same));
        Assert.Equal(color.GetHashCode(), same.GetHashCode());
        Assert.NotEqual(color, ImageColor.FromRgb(0x12, 0x34, 0x56));

        Assert.Equal("#80123456", color.ToString());
    }
}
