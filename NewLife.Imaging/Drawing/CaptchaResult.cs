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

    /// <summary>字形来源，为空时按字符集自动选择；含中文时使用内置中文字形子集</summary>
    /// <remarks>可传入自定义 <see cref="IGlyphSource"/> 以支持任意字集或业务专用字形。</remarks>
    public IGlyphSource GlyphSource { get; set; }

    /// <summary>单字符最大旋转角度（度），默认 18，设为 0 关闭</summary>
    public Single RotationAngle { get; set; } = 18;

    /// <summary>单字符最大错切角度（度），默认 8，设为 0 关闭</summary>
    public Single ShearAngle { get; set; } = 8;

    /// <summary>波形扭曲最大位移（像素），默认 1.5，设为 0 关闭</summary>
    public Single WaveAmplitude { get; set; } = 1.5f;

    /// <summary>波形扭曲波数，默认 1.5，沿图像高度方向</summary>
    public Single WaveFrequency { get; set; } = 1.5f;

    /// <summary>随机种子，设置后字符、颜色、位置与扭曲可复现，便于测试</summary>
    /// <remarks>为空时字符使用系统加密随机源，图像扰动使用系统随机种子。</remarks>
    public Int32? Seed { get; set; }

    /// <summary>超采样倍数，默认 2；内部按 N 倍尺寸绘制后面积平均缩小，1 表示关闭</summary>
    /// <remarks>超采样让点阵字形在放大后仍有平滑边缘，取值范围 1~4。</remarks>
    public Int32 SuperSampling { get; set; } = 2;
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
