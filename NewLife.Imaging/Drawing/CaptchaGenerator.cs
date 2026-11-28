using System.Security.Cryptography;

namespace NewLife.Imaging.Drawing;

/// <summary>验证码图像生成器</summary>
/// <remarks>
/// 使用内置 8x8 点阵字体绘制随机字符，叠加随机线条与噪点，输出 RGB24 图像。
/// 字符随机数来自系统加密随机源，避免可预测的验证码；图像生成不依赖 GDI+ 或任何原生库。
/// </remarks>
/// <example>
/// <code>
/// var captcha = CaptchaGenerator.Generate();
/// var png = captcha.ToPng();
/// // 校验时比较 captcha.Code，忽略大小写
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

        var random = new Random(Guid.NewGuid().GetHashCode());
        var frame = ImageFrame.Create(options.Width, options.Height, PixelFormat.Rgb24);
        var canvas = new ImageCanvas(frame);

        // 浅色背景，避免与深色字符混在一起
        canvas.Clear(ImageColor.FromRgb((Byte)random.Next(230, 256), (Byte)random.Next(230, 256), (Byte)random.Next(230, 256)));

        for (var i = 0; i < options.NoiseDots; i++)
        {
            var color = RandomColor(random, 120, 220);
            canvas.SetPixel(random.Next(options.Width), random.Next(options.Height), color);
        }

        for (var i = 0; i < options.NoiseLines; i++)
        {
            var color = RandomColor(random, 100, 200);
            canvas.DrawLine(random.Next(options.Width), random.Next(options.Height), random.Next(options.Width), random.Next(options.Height), color);
        }

        var code = CreateCode(options, random);
        var scale = Math.Max(1, Math.Min(options.FontScale, options.Height / BitmapFont.CharHeight));
        var textWidth = code.Length * BitmapFont.CharWidth * scale;
        var x = Math.Max(0, (options.Width - textWidth) / 2);
        var y = Math.Max(0, (options.Height - BitmapFont.CharHeight * scale) / 2);

        foreach (var ch in code)
        {
            var jitter = Math.Max(0, options.Height - BitmapFont.CharHeight * scale) / 2;
            canvas.DrawText(ch.ToString(), x, y + (jitter > 0 ? random.Next(-jitter, jitter + 1) : 0), RandomColor(random, 0, 90), scale);
            x += BitmapFont.CharWidth * scale;
        }

        return new CaptchaResult { Code = code, Frame = frame };
    }

    /// <summary>生成验证码并直接编码为 PNG</summary>
    /// <param name="options">生成参数，为空时使用默认值</param>
    /// <returns>PNG 文件字节数组</returns>
    public static Byte[] GeneratePng(CaptchaOptions options = null) => Generate(options).ToPng();

    private static String CreateCode(CaptchaOptions options, Random random)
    {
        var chars = options.Chars;
        var code = new Char[options.Length];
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

    private static ImageColor RandomColor(Random random, Int32 min, Int32 max) => ImageColor.FromRgb(
        (Byte)random.Next(min, max + 1),
        (Byte)random.Next(min, max + 1),
        (Byte)random.Next(min, max + 1));
}
