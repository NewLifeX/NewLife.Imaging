using System.ComponentModel;
using NewLife.Imaging;
using NewLife.Imaging.Drawing;
using NewLife.Imaging.Rendering;
using Xunit;

namespace XUnitTest;

/// <summary>字体提供器的目录扫描、族名匹配与文本覆盖度挑选测试</summary>
/// <remarks>
/// 测试只依赖以随机目录隔离的自定义字体目录，避免命中系统字体导致结果随环境变化；
/// 测试字体只收录 A/B/C 与空格，可构造「完整覆盖」与「覆盖不全」两类场景。
/// </remarks>
public class FontProviderTests
{
    #region 辅助
    private static String CreateFontDirectory(String family, String fileName = "test.ttf")
    {
        var dir = Path.Combine(Path.GetTempPath(), "imaging-fonts-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        File.WriteAllBytes(Path.Combine(dir, fileName), TestTrueTypeFont.Build(family));

        return dir;
    }

    private static void SafeDelete(String dir)
    {
        try { if (Directory.Exists(dir)) Directory.Delete(dir, true); } catch { }
    }
    #endregion

    #region 目录扫描与族名匹配
    [Fact]
    [DisplayName("扫描指定目录加载字体并按族名匹配")]
    public void ScanDirectoryAndMatchFamily()
    {
        var dir = CreateFontDirectory("ProviderFontA");
        try
        {
            var provider = new FontProvider([dir], false);

            Assert.True(provider.HasFonts);
            Assert.Single(provider.Fonts);

            var font = provider.FindFont("ProviderFontA");
            Assert.NotNull(font);
            Assert.Equal("ProviderFontA", font.FamilyName);

            // 忽略大小写
            Assert.NotNull(provider.FindFont("providerfonta"));

            // 不存在的族名返回 null
            Assert.Null(provider.FindFont("ProviderFontMissing"));
            Assert.Null(provider.FindFont(null));
        }
        finally
        {
            SafeDelete(dir);
        }
    }

    [Fact]
    [DisplayName("带样式后缀的族名去掉后缀后匹配")]
    public void MatchFamilyWithStyleSuffix()
    {
        var dir = CreateFontDirectory("ProviderFontB");
        try
        {
            var provider = new FontProvider([dir], false);

            Assert.NotNull(provider.FindFont("ProviderFontB-Bold"));
            Assert.NotNull(provider.FindFont("ProviderFontB-Oblique"));
        }
        finally
        {
            SafeDelete(dir);
        }
    }

    [Fact]
    [DisplayName("空目录不抛异常且无可用字体")]
    public void EmptyDirectoryHasNoFonts()
    {
        var dir = Path.Combine(Path.GetTempPath(), "imaging-fonts-empty-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var provider = new FontProvider([dir], false);

            Assert.False(provider.HasFonts);
            Assert.Empty(provider.Fonts);
            Assert.Null(provider.FindFont("TestFont"));
            Assert.Null(provider.GetFont(null, 16, "A"));
            Assert.Null(provider.GetFonts(null, 16, "A"));
            Assert.Null(provider.FindCoveringFont("A", 16));
        }
        finally
        {
            SafeDelete(dir);
        }
    }

    [Fact]
    [DisplayName("损坏字体文件被跳过且不影响其它字体")]
    public void BrokenFontFileIsSkipped()
    {
        var dir = CreateFontDirectory("ProviderFontC", "good.ttf");
        try
        {
            File.WriteAllBytes(Path.Combine(dir, "broken.ttf"), [1, 2, 3, 4, 5]);

            var provider = new FontProvider([dir], false);

            Assert.True(provider.HasFonts);
            Assert.Single(provider.Fonts);
        }
        finally
        {
            SafeDelete(dir);
        }
    }
    #endregion

    #region 文本覆盖度挑选
    [Fact]
    [DisplayName("指定族名完整覆盖文本时直接使用")]
    public void GetFontUsesSpecifiedFamilyWhenCovered()
    {
        var dir = CreateFontDirectory("ProviderFontD");
        try
        {
            var provider = new FontProvider([dir], false);

            // 测试字体只含 A/B/C 与空格，文本 "ABC" 可被完整覆盖
            var font = provider.GetFont("ProviderFontD", 24, "ABC");
            Assert.NotNull(font);
            Assert.Equal("ProviderFontD", font.Font.FamilyName);
            Assert.Equal(24, font.Size);
        }
        finally
        {
            SafeDelete(dir);
        }
    }

    [Fact]
    [DisplayName("未指定族名时挑选覆盖文本的字体")]
    public void GetFontPicksCoveringFont()
    {
        var dir = CreateFontDirectory("ProviderFontE");
        try
        {
            var provider = new FontProvider([dir], false);

            var font = provider.GetFont(null, 20, "A C");
            Assert.NotNull(font);
            Assert.Equal("ProviderFontE", font.Font.FamilyName);
        }
        finally
        {
            SafeDelete(dir);
        }
    }

    [Fact]
    [DisplayName("无字体完整覆盖时退化为覆盖字符最多的字体")]
    public void GetFontFallsBackToBestCoverage()
    {
        var dir = CreateFontDirectory("ProviderFontF");
        try
        {
            var provider = new FontProvider([dir], false);

            // "AZ" 中测试字体只收录 A，仍应给出字体而不是 null
            var font = provider.GetFont(null, 20, "AZ");
            Assert.NotNull(font);
        }
        finally
        {
            SafeDelete(dir);
        }
    }

    [Fact]
    [DisplayName("字号非正数时返回 null")]
    public void InvalidSizeReturnsNull()
    {
        var dir = CreateFontDirectory("ProviderFontG");
        try
        {
            var provider = new FontProvider([dir], false);

            Assert.Null(provider.GetFont(null, 0, "A"));
            Assert.Null(provider.GetFont(null, -1, "A"));
            Assert.Null(provider.GetFonts(null, 0, "A"));
        }
        finally
        {
            SafeDelete(dir);
        }
    }

    [Fact]
    [DisplayName("字体集合首个为指定族名")]
    public void GetFontsReturnsCollectionWithSpecifiedFirst()
    {
        var dir = CreateFontDirectory("ProviderFontH");
        try
        {
            var provider = new FontProvider([dir], false);

            var fonts = provider.GetFonts("ProviderFontH", 18, "AB");
            Assert.NotNull(fonts);
            Assert.NotEmpty(fonts.Fonts);
            Assert.Equal("ProviderFontH", fonts.DefaultFont.Font.FamilyName);
        }
        finally
        {
            SafeDelete(dir);
        }
    }

    [Fact]
    [DisplayName("按书写系统给出候选字体族")]
    public void PreferredFamiliesDependsOnScript()
    {
        var latin = FontProvider.GetPreferredFamilies("Hello");
        Assert.Contains("Arial", latin);

        var cjk = FontProvider.GetPreferredFamilies("你好世界");
        Assert.Contains("Microsoft YaHei", cjk);

        var mixed = FontProvider.GetPreferredFamilies("Hello 世界");
        Assert.Contains("Microsoft YaHei", mixed);
        Assert.Contains("Arial", mixed);
    }
    #endregion

    #region 渲染集成
    [Fact]
    [DisplayName("提供器返回的字体可直接绘制文字")]
    public void ProviderFontDrawsText()
    {
        var dir = CreateFontDirectory("ProviderFontI");
        try
        {
            var provider = new FontProvider([dir], false);
            var font = provider.GetFont("ProviderFontI", 40, "A");
            Assert.NotNull(font);

            var frame = ImageFrame.Create(80, 80, PixelFormat.Rgba32);
            var canvas = new RenderCanvas(frame);
            canvas.Clear(ImageColor.White);
            canvas.DrawText("A", 4, 60, font, new RenderPaint { Color = ImageColor.Black });

            var ink = 0;
            var pixels = frame.GetPixelSpan();
            for (var i = 0; i < pixels.Length; i += 4)
                if (pixels[i] < 128) ink++;

            Assert.True(ink > 20, "字形应被绘制为像素");
        }
        finally
        {
            SafeDelete(dir);
        }
    }

    [Fact]
    [DisplayName("CreateDefault 不抛异常且可重复使用")]
    public void CreateDefaultIsSafe()
    {
        var provider = FontProvider.CreateDefault();

        // 结果取决于运行环境是否安装 TrueType 字体，只要求不抛异常且可重复调用
        _ = provider.HasFonts;
        _ = provider.GetFont(null, 16, "Hello");
        Assert.NotNull(provider.Fonts);
    }
    #endregion
}
