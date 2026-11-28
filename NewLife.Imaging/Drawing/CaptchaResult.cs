namespace NewLife.Imaging.Drawing;

/// <summary>验证码生成参数</summary>
public sealed class CaptchaOptions
{
    /// <summary>图像宽度（像素），默认 120</summary>
    public Int32 Width { get; set; } = 120;

    /// <summary>图像高度（像素），默认 40</summary>
    public Int32 Height { get; set; } = 40;

    /// <summary>验证码字符数，默认 4</summary>
    public Int32 Length { get; set; } = 4;

    /// <summary>字符集，默认排除易混淆的 0/O、1/I/L</summary>
    public String Chars { get; set; } = "23456789ABCDEFGHJKMNPQRSTUVWXYZ";

    /// <summary>干扰线条数，默认 6，设为 0 关闭</summary>
    public Int32 NoiseLines { get; set; } = 6;

    /// <summary>干扰点数，默认 60，设为 0 关闭</summary>
    public Int32 NoiseDots { get; set; } = 60;

    /// <summary>字符放大倍数，默认 3；过大会自动收缩以适配图像高度</summary>
    public Int32 FontScale { get; set; } = 3;
}

/// <summary>验证码生成结果</summary>
public sealed class CaptchaResult
{
    /// <summary>验证码文本，校验时忽略大小写</summary>
    public String Code { get; init; }

    /// <summary>验证码图像</summary>
    public ImageFrame Frame { get; init; }

    /// <summary>编码为 PNG 数据</summary>
    /// <returns>PNG 文件字节数组</returns>
    public Byte[] ToPng() => new Codecs.PngCodec().Encode(Frame);
}
