using System.ComponentModel;
using System.Text;
using NewLife.Imaging;
using NewLife.Imaging.Codecs;
using NewLife.Imaging.Drawing;
using Xunit;

namespace XUnitTest;

/// <summary>验证码生成器单元测试</summary>
public class CaptchaTests
{
    [Fact]
    [DisplayName("默认参数生成四位验证码与标准 PNG")]
    public void GenerateDefault()
    {
        var captcha = CaptchaGenerator.Generate();

        Assert.Equal(4, captcha.Code.Length);
        Assert.All(captcha.Code, ch => Assert.Contains(ch, "23456789ABCDEFGHJKMNPQRSTUVWXYZ"));
        Assert.Equal(120, captcha.Frame.Width);
        Assert.Equal(40, captcha.Frame.Height);
        Assert.Equal(PixelFormat.Rgb24, captcha.Frame.Format);

        var png = captcha.ToPng();
        Assert.Equal(new Byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }, png[..8]);
        Assert.Equal("IHDR", Encoding.ASCII.GetString(png, 12, 4));

        // 背景、字符与干扰线应产生多种颜色
        var colors = new HashSet<Int32>();
        for (var i = 0; i < captcha.Frame.Data.Length; i += 3)
            colors.Add(captcha.Frame.Data.Span[i] << 16 | captcha.Frame.Data.Span[i + 1] << 8 | captcha.Frame.Data.Span[i + 2]);
        Assert.True(colors.Count > 3);
    }

    [Fact]
    [DisplayName("自定义尺寸与字符数生效且可解码")]
    public void GenerateCustomOptions()
    {
        var captcha = CaptchaGenerator.Generate(new CaptchaOptions
        {
            Width = 80,
            Height = 30,
            Length = 6,
            NoiseLines = 0,
            NoiseDots = 0,
        });

        Assert.Equal(6, captcha.Code.Length);
        Assert.Equal(80, captcha.Frame.Width);
        Assert.Equal(30, captcha.Frame.Height);

        var decoded = ImageCodecs.Decode(captcha.ToPng());
        Assert.Equal(80, decoded.Width);
        Assert.Equal(30, decoded.Height);
    }

    [Fact]
    [DisplayName("非法参数抛出异常")]
    public void RejectsInvalidOptions()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => CaptchaGenerator.Generate(new CaptchaOptions { Width = 0 }));
        Assert.Throws<ArgumentOutOfRangeException>(() => CaptchaGenerator.Generate(new CaptchaOptions { Height = 0 }));
        Assert.Throws<ArgumentOutOfRangeException>(() => CaptchaGenerator.Generate(new CaptchaOptions { Length = 0 }));
        Assert.Throws<ArgumentException>(() => CaptchaGenerator.Generate(new CaptchaOptions { Chars = "" }));
        Assert.Throws<ArgumentException>(() => CaptchaGenerator.Generate(new CaptchaOptions { Chars = null }));
    }
}

