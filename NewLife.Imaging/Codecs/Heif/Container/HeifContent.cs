namespace NewLife.Imaging.Codecs.Heif.Container;

/// <summary>HEIF 容器中的一个 HEVC 编码图（单图或网格）</summary>
internal sealed class HeifCodedImage
{
    /// <summary>显示宽度</summary>
    public Int32 DisplayWidth { get; set; }

    /// <summary>显示高度</summary>
    public Int32 DisplayHeight { get; set; }

    /// <summary>每块编码宽度</summary>
    public Int32 CodedWidth { get; set; }

    /// <summary>每块编码高度</summary>
    public Int32 CodedHeight { get; set; }

    /// <summary>网格列数</summary>
    public Int32 Columns { get; set; } = 1;

    /// <summary>网格行数</summary>
    public Int32 Rows { get; set; } = 1;

    /// <summary>hvcC 负载</summary>
    public Byte[] Configuration { get; set; }

    /// <summary>带 4 字节长度前缀的 IDR 负载，行优先</summary>
    public List<Byte[]> Payloads { get; set; } = [];

    /// <summary>像素通道数：彩色 3，单色 1</summary>
    public Int32 Channels { get; set; } = 3;

    /// <summary>位深</summary>
    public Int32 BitDepth { get; set; } = 8;

    /// <summary>是否网格编码</summary>
    public Boolean IsGrid => Columns * Rows > 1;
}

/// <summary>HEIF 增益图内容</summary>
internal sealed class HeifGainMapContent
{
    /// <summary>增益图编码</summary>
    public HeifCodedImage Map { get; set; }

    /// <summary>ISO 21496-1 元数据（不含 tmap 版本字节）</summary>
    public Byte[] Metadata { get; set; }

    /// <summary>tmap 显示宽度</summary>
    public Int32 Width { get; set; }

    /// <summary>tmap 显示高度</summary>
    public Int32 Height { get; set; }
}

/// <summary>HEIF 文件内容</summary>
internal sealed class HeifContent
{
    /// <summary>主图</summary>
    public HeifCodedImage Primary { get; set; }

    /// <summary>Alpha 辅助图</summary>
    public HeifCodedImage Alpha { get; set; }

    /// <summary>缩略图</summary>
    public HeifCodedImage Thumbnail { get; set; }

    /// <summary>缩略图 Alpha</summary>
    public HeifCodedImage ThumbnailAlpha { get; set; }

    /// <summary>ICC 配置</summary>
    public Byte[] IccProfile { get; set; }

    /// <summary>EXIF 原始数据（不含 Exif\0\0 前缀）</summary>
    public Byte[] Exif { get; set; }

    /// <summary>XMP 原始数据</summary>
    public Byte[] Xmp { get; set; }

    /// <summary>增益图</summary>
    public HeifGainMapContent GainMap { get; set; }
}
