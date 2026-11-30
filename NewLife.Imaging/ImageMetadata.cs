namespace NewLife.Imaging;

/// <summary>图像元数据</summary>
/// <remarks>只读取不影响像素解码的附属信息；EXIF/IPTC 同时保留原始字节和常用标签模型，XMP/ICC 按原始字节透传，不做色彩管理。</remarks>
public sealed class ImageMetadata
{
    #region 属性
    /// <summary>EXIF 方向，1 表示正常方向</summary>
    public Int32 Orientation { get; set; } = 1;

    /// <summary>水平分辨率（DPI），未知时为 0</summary>
    public Double DpiX { get; set; }

    /// <summary>垂直分辨率（DPI），未知时为 0</summary>
    public Double DpiY { get; set; }

    /// <summary>注释文本，例如 JPEG COM</summary>
    public String Comment { get; set; }

    /// <summary>ICC 配置文件原始字节，未知时为空</summary>
    public Byte[] IccProfile { get; set; }

    private Byte[] _exif;

    /// <summary>EXIF 原始字节（不含 Exif\0\0 前缀），未知时为空</summary>
    public Byte[] Exif
    {
        get => _exif;
        set
        {
            _exif = value;
            ExifProfile = value == null || value.Length == 0 ? null : NewLife.Imaging.ExifProfile.Parse(value);
        }
    }

    /// <summary>解析后的 EXIF 标签模型，未知时为空</summary>
    public ExifProfile ExifProfile { get; private set; }

    private Byte[] _xmp;

    /// <summary>XMP 原始 XML 字节，未知时为空</summary>
    public Byte[] Xmp
    {
        get => _xmp;
        set
        {
            _xmp = value;
            XmpProfile = value == null || value.Length == 0 ? null : NewLife.Imaging.XmpProfile.Parse(value);
        }
    }

    /// <summary>解析后的 XMP 标签模型，未知时为空</summary>
    public XmpProfile XmpProfile { get; private set; }

    /// <summary>XMP XML 文本</summary>
    public String XmpText => Xmp == null || Xmp.Length == 0 ? null : System.Text.Encoding.UTF8.GetString(Xmp);

    private Byte[] _iptc;

    /// <summary>IPTC 原始字节，未知时为空</summary>
    public Byte[] Iptc
    {
        get => _iptc;
        set
        {
            _iptc = value;
            IptcProfile = value == null || value.Length == 0 ? null : NewLife.Imaging.IptcProfile.Parse(value);
        }
    }

    /// <summary>解析后的 IPTC 标签模型，未知时为空</summary>
    public IptcProfile IptcProfile { get; private set; }

    /// <summary>文本块，键为关键字</summary>
    public IDictionary<String, String> Text { get; } = new Dictionary<String, String>(StringComparer.Ordinal);

    /// <summary>动画帧数，非动画格式为 1</summary>
    public Int32 FrameCount { get; set; } = 1;

    /// <summary>各帧延时（毫秒），非动画格式为空</summary>
    public Int32[] FrameDelays { get; set; } = [];

    /// <summary>循环次数，0 表示无限循环；非动画格式为 0</summary>
    public Int32 LoopCount { get; set; }

    /// <summary>PNG cICP 色彩原色/传递函数/矩阵/范围原始 4 字节</summary>
    public Byte[] Cicp { get; set; }

    /// <summary>PNG mDCV 主显示色域原始 24 字节</summary>
    public Byte[] Mdcv { get; set; }

    /// <summary>PNG cLLI 内容亮度原始 4 字节</summary>
    public Byte[] Clli { get; set; }

    /// <summary>cICP 色彩原色代码；未知时为 0</summary>
    public Byte ColorPrimaries => Cicp is { Length: >= 1 } ? Cicp[0] : (Byte)0;

    /// <summary>cICP 传递函数代码；16 为 PQ，18 为 HLG，未知时为 0</summary>
    public Byte TransferFunction => Cicp is { Length: >= 2 } ? Cicp[1] : (Byte)0;

    /// <summary>cICP 矩阵系数代码；未知时为 0</summary>
    public Byte MatrixCoefficients => Cicp is { Length: >= 3 } ? Cicp[2] : (Byte)0;

    /// <summary>cICP 是否使用全范围量化</summary>
    public Boolean FullRange => Cicp is { Length: >= 4 } && Cicp[3] == 1;

    /// <summary>是否为 HDR 信号；PQ/HLG 传递函数或存在 mDCV/cLLI 时为 true</summary>
    public Boolean IsHdr => TransferFunction is 16 or 18 || Mdcv is { Length: >= 24 } || Clli is { Length: >= 4 };
    #endregion

    #region 方法
    /// <summary>将当前 EXIF 标签模型序列化回原始块</summary>
    /// <returns>更新后的 EXIF 原始字节；标签模型为空时返回原值</returns>
    public Byte[] SaveExif()
    {
        if (ExifProfile != null) Exif = ExifProfile.ToByteArray();

        return Exif;
    }

    /// <summary>将当前 XMP 标签模型序列化回原始块</summary>
    /// <returns>更新后的 XMP 原始字节；标签模型为空时返回原值</returns>
    public Byte[] SaveXmp()
    {
        if (XmpProfile != null) Xmp = XmpProfile.ToByteArray();

        return Xmp;
    }

    /// <summary>将当前 IPTC 标签模型序列化回原始块</summary>
    /// <returns>更新后的 IPTC 原始字节；标签模型为空时返回原值</returns>
    public Byte[] SaveIptc()
    {
        if (IptcProfile != null) Iptc = IptcProfile.ToByteArray();

        return Iptc;
    }

    /// <summary>已格式化的元数据摘要</summary>
    /// <returns>方向、DPI、帧数与文本块数量</returns>
    public override String ToString() => $"Orientation={Orientation} Dpi={DpiX}x{DpiY} Frames={FrameCount} Text={Text.Count}";
    #endregion
}
