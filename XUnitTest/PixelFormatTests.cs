using System.ComponentModel;
using NewLife.Imaging;
using Xunit;

namespace XUnitTest;

/// <summary>像素格式单元测试</summary>
public class PixelFormatTests
{
    [Theory]
    [InlineData(PixelFormat.Gray8, 1)]
    [InlineData(PixelFormat.Rgb24, 3)]
    [InlineData(PixelFormat.Bgr24, 3)]
    [InlineData(PixelFormat.Rgba32, 4)]
    [InlineData(PixelFormat.Bgra32, 4)]
    [InlineData(PixelFormat.GrayFloat32, 4)]
    [DisplayName("像素格式返回正确的每像素字节数")]
    public void GetBytesPerPixelReturnsExpectedValue(PixelFormat format, Int32 expected) => Assert.Equal(expected, format.GetBytesPerPixel());

    [Fact]
    [DisplayName("未定义像素格式抛出异常")]
    public void UndefinedPixelFormatThrows() => Assert.Throws<ArgumentOutOfRangeException>(() => ((PixelFormat)0).GetBytesPerPixel());
}
