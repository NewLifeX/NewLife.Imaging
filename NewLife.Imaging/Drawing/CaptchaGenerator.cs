using NewLife.Imaging.Processing;
using System.Security.Cryptography;
using System.Text;

namespace NewLife.Imaging.Drawing;

/// <summary>验证码图像生成器</summary>
/// <remarks>
/// 使用内置点阵字体或自定义字形来源绘制随机字符，叠加干扰线、噪点与波形扭曲，输出 RGB24 图像。
/// 默认字符来自系统加密随机源，避免可预测的验证码；图像生成不依赖 GDI+ 或任何原生库。
/// 字符集含中文时自动切换到内置中文字形子集，也可以通过 <see cref="CaptchaOptions.GlyphSource"/> 提供任意字集。
/// </remarks>
/// <example>
/// <code>
/// var captcha = CaptchaGenerator.Generate();
/// var png = captcha.ToPng();
/// // 校验时比较 captcha.Code，忽略大小写
///
/// // 中文验证码
/// var chinese = CaptchaGenerator.Generate(new CaptchaOptions { Chars = ChineseGlyphs.Chars });
/// </code>
/// </example>
public static class CaptchaGenerator
{
    /// <summary>生成验证码图像</summary>
    /// <param name="options">生成参数，为空时使用默认值</param>
    /// <returns>验证码文本与图像</returns>
    public static CaptchaResult Generate(CaptchaOptions options = null)
    {
        options ??= new CaptchaOptions();

        if (options.Width <= 0) throw new ArgumentOutOfRangeException(nameof(options), options.Width, "Width must be positive");
        if (options.Height <= 0) throw new ArgumentOutOfRangeException(nameof(options), options.Height, "Height must be positive");
        if (options.Length <= 0) throw new ArgumentOutOfRangeException(nameof(options), options.Length, "Length must be positive");
        if (options.Chars == null || options.Chars.Length == 0) throw new ArgumentException("Chars cannot be empty", nameof(options));
        if (options.FontScale <= 0) throw new ArgumentOutOfRangeException(nameof(options), options.FontScale, "FontScale must be positive");
        if (options.RotationAngle < 0) throw new ArgumentOutOfRangeException(nameof(options), options.RotationAngle, "RotationAngle cannot be negative");
        if (options.ShearAngle < 0) throw new ArgumentOutOfRangeException(nameof(options), options.ShearAngle, "ShearAngle cannot be negative");
        if (options.WaveAmplitude < 0) throw new ArgumentOutOfRangeException(nameof(options), options.WaveAmplitude, "WaveAmplitude cannot be negative");
        if (options.WaveFrequency < 0) throw new ArgumentOutOfRangeException(nameof(options), options.WaveFrequency, "WaveFrequency cannot be negative");
        if (options.SuperSampling < 1 || options.SuperSampling > 4) throw new ArgumentOutOfRangeException(nameof(options), options.SuperSampling, "SuperSampling must be between 1 and 4");

        var factor = options.SuperSampling;
        var renderOptions = factor == 1 ? options : CreateRenderOptions(options, factor);
        var random = options.Seed.HasValue ? new Random(options.Seed.Value) : new Random(Guid.NewGuid().GetHashCode());
        var frame = ImageFrame.Create(renderOptions.Width, renderOptions.Height, PixelFormat.Rgb24);
        var canvas = new ImageCanvas(frame);

        // 浅色背景，避免与深色字符混在一起
        canvas.Clear(ImageColor.FromRgb((Byte)random.Next(230, 256), (Byte)random.Next(230, 256), (Byte)random.Next(230, 256)));

        for (var i = 0; i < renderOptions.NoiseDots; i++)
        {
            var color = RandomColor(random, 120, 220);
            canvas.SetPixel(random.Next(renderOptions.Width), random.Next(renderOptions.Height), color);
        }

        for (var i = 0; i < renderOptions.NoiseLines; i++)
        {
            var color = RandomColor(random, 100, 200);
            var x0 = random.Next(renderOptions.Width);
            var y0 = random.Next(renderOptions.Height);
            var x1 = random.Next(renderOptions.Width);
            var y1 = random.Next(renderOptions.Height);

            // 一半直线、一半曲线，打断字符之间的直线连通性
            if ((i & 1) == 0)
                canvas.DrawLine(x0, y0, x1, y1, color);
            else
                canvas.DrawBezier(x0, y0, random.Next(renderOptions.Width), random.Next(renderOptions.Height), x1, y1, color);
        }

        var glyphs = renderOptions.GlyphSource ?? ResolveGlyphSource(renderOptions.Chars);
        var chars = FilterChars(renderOptions.Chars, glyphs);
        if (chars.Length == 0) throw new ArgumentException("Chars contains no supported glyphs", nameof(options));

        var code = CreateCode(renderOptions, random, chars);
        DrawCode(canvas, code, renderOptions, glyphs, random);

        if (renderOptions.WaveAmplitude > 0 && renderOptions.WaveFrequency > 0)
            canvas.DistortWave(renderOptions.WaveAmplitude, renderOptions.WaveFrequency, random.Next(2) == 1);

        var resultFrame = factor == 1 ? frame : ImageProcessor.Resize(frame, options.Width, options.Height, ImageResizeMode.Area);

        return new CaptchaResult { Code = code, Frame = resultFrame };
    }

    /// <summary>生成验证码并直接编码为 PNG</summary>
    /// <param name="options">生成参数，为空时使用默认值</param>
    /// <returns>PNG 文件字节数组</returns>
    public static Byte[] GeneratePng(CaptchaOptions options = null) => Generate(options).ToPng();

    private static CaptchaOptions CreateRenderOptions(CaptchaOptions options, Int32 factor) => new()
    {
        Width = options.Width * factor,
        Height = options.Height * factor,
        Length = options.Length,
        Chars = options.Chars,
        NoiseLines = options.NoiseLines * factor,
        NoiseDots = options.NoiseDots * factor * factor,
        FontScale = options.FontScale * factor,
        GlyphSource = options.GlyphSource,
        RotationAngle = options.RotationAngle,
        ShearAngle = options.ShearAngle,
        WaveAmplitude = options.WaveAmplitude * factor,
        WaveFrequency = options.WaveFrequency,
        Seed = options.Seed,
        SuperSampling = 1,
    };

    private static String CreateCode(CaptchaOptions options, Random random, String chars)
    {
        var code = new Char[options.Length];

        // 指定种子时使用可复现的伪随机序列，便于测试与问题定位
        if (options.Seed.HasValue)
        {
            for (var i = 0; i < code.Length; i++)
                code[i] = chars[random.Next(chars.Length)];

            return new String(code);
        }

        var buffer = new Byte[4];
        using var rng = RandomNumberGenerator.Create();
        for (var i = 0; i < code.Length; i++)
        {
            // 拒绝采样消除取模偏差
            var limit = UInt32.MaxValue - UInt32.MaxValue % (UInt32)chars.Length;
            UInt32 value;
            do
            {
                rng.GetBytes(buffer);
                value = BitConverter.ToUInt32(buffer, 0);
            } while (value >= limit);

            code[i] = chars[(Int32)(value % (UInt32)chars.Length)];
        }

        return new String(code);
    }

    private static void DrawCode(ImageCanvas canvas, String code, CaptchaOptions options, IGlyphSource glyphs, Random random)
    {
        var lineHeight = Math.Max(1, glyphs.LineHeight);
        var totalAdvance = 0f;
        foreach (var ch in code)
        {
            if (glyphs.TryGetGlyph(ch, out var glyph)) totalAdvance += glyph.Advance;
        }
        if (totalAdvance <= 0) return;

        // 同时受高度与宽度约束，避免中文等多字符集在窄图上被裁掉
        var maxHeightScale = (Single)options.Height / lineHeight;
        var maxWidthScale = (Single)Math.Max(0, options.Width - 4) / totalAdvance;
        var limit = Math.Min(maxHeightScale, maxWidthScale);
        var scale = Math.Min((Single)options.FontScale, limit);
        if (scale < 0.1f) scale = 0.1f;

        var textWidth = totalAdvance * scale;
        var x = (options.Width - textWidth) / 2;
        var y = (options.Height - lineHeight * scale) / 2;
        var jitterRange = Math.Max(0, (options.Height - lineHeight * scale) / 2);

        foreach (var ch in code)
        {
            if (!glyphs.TryGetGlyph(ch, out var glyph)) continue;

            var rotation = (Single)((random.NextDouble() * 2 - 1) * options.RotationAngle);
            var shear = (Single)((random.NextDouble() * 2 - 1) * options.ShearAngle) * (Single)Math.PI / 180;
            var jitter = jitterRange > 0 ? (Single)(random.NextDouble() * 2 - 1) * jitterRange : 0;

            canvas.DrawGlyph(glyphs, ch, x, y + jitter, RandomColor(random, 0, 90), scale, rotation, shear, 0);
            x += glyph.Advance * scale;
        }
    }

    private static IGlyphSource ResolveGlyphSource(String chars)
    {
        foreach (var ch in chars)
        {
            if (ch >= 0x2E80) return ChineseGlyphs.GlyphSource;
        }

        return BitmapFont.GlyphSource;
    }

    private static String FilterChars(String chars, IGlyphSource glyphs)
    {
        var builder = new StringBuilder(chars.Length);
        foreach (var ch in chars)
        {
            if (glyphs.TryGetGlyph(ch, out _)) builder.Append(ch);
        }

        return builder.ToString();
    }

    private static ImageColor RandomColor(Random random, Int32 min, Int32 max) => ImageColor.FromRgb(
        (Byte)random.Next(min, max + 1),
        (Byte)random.Next(min, max + 1),
        (Byte)random.Next(min, max + 1));
}
