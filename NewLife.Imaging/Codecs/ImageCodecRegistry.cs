using NewLife.Imaging.Psd;

namespace NewLife.Imaging.Codecs;

/// <summary>图像编解码器注册表</summary>
/// <remarks>解码器与编码器分别注册，支持同一实现只实现其中一个角色。</remarks>
public sealed class ImageCodecRegistry
{
    private sealed class Entry
    {
        public IImageCodecInfo Codec { get; set; }
        public Int32 Priority { get; set; }
    }

    private readonly Object _lock = new();
    private readonly List<Entry> _entries = [];
    private Boolean _defaultsRegistered;

    /// <summary>创建注册表</summary>
    /// <param name="registerDefaults">是否注册内置编解码器</param>
    public ImageCodecRegistry(Boolean registerDefaults = false)
    {
        if (registerDefaults) RegisterDefaults();
    }

    #region 属性
    /// <summary>全部编解码器快照，按优先级降序排列</summary>
    public IReadOnlyList<IImageCodecInfo> Codecs
    {
        get
        {
            lock (_lock)
            {
                return _entries.OrderByDescending(e => e.Priority).Select(e => e.Codec).ToArray();
            }
        }
    }

    /// <summary>全部解码器快照</summary>
    public IReadOnlyList<IImageDecoder> Decoders
    {
        get
        {
            lock (_lock)
            {
                return _entries.OrderByDescending(e => e.Priority).Select(e => e.Codec).OfType<IImageDecoder>().ToArray();
            }
        }
    }

    /// <summary>全部编码器快照</summary>
    public IReadOnlyList<IImageEncoder> Encoders
    {
        get
        {
            lock (_lock)
            {
                return _entries.OrderByDescending(e => e.Priority).Select(e => e.Codec).OfType<IImageEncoder>().ToArray();
            }
        }
    }
    #endregion

    #region 注册
    /// <summary>注册内置编解码器；Windows 目标框架下追加系统图像管线（WIC）实现</summary>
    public void RegisterDefaults()
    {
        lock (_lock)
        {
            if (_defaultsRegistered) return;
            _defaultsRegistered = true;

            Add(new PngCodec());
            Add(new JpegCodec());
            Add(new GifCodec());
            Add(new BmpCodec());
            Add(new TiffCodec());
            Add(new WebPCodec());
            Add(new IcoCodec());
            Add(new AniCodec());
            Add(new QoiCodec());
            Add(new PnmCodec());
            Add(new TgaCodec());
            Add(new HdrCodec());
            Add(new ExrCodec());
            Add(new PsdCodec());
            Add(new Jbig2Codec());
            Add(new Jpeg2000Codec());

            // 纯托管 JPEG XL：编码为模块化无损，解码在未覆盖的码流上自动回退系统 libjxl
            Add(new JxlEncoder());
            Add(new JxlDecoder());

            // 主包内自研的纯托管 HEIC 编解码器，不依赖任何第三方编解码包或原生库，所有目标框架统一注册
            Add(new HeicDecoder());
            Add(new HeicEncoder());

            // 纯托管 AVIF 解码：覆盖 AV1 帧内（静态图）码流，不依赖第三方编解码库
            Add(new AvifDecoder());
            // 纯托管 AVIF 编码：最小合法码流（DC 预测、DCT 量化、单瓦片），系统 libheif/WIC 存在时同优先级叠加
            Add(new AvifEncoder());

#if NETCOREAPP3_0_OR_GREATER
            // 系统 libheif 是 HEIC/AVIF 唯一可用的纯系统路径，探测到就先注册，优先于 WIC（WIC 需要额外装图像扩展）
            if (LibHeifCodec.IsAvailable) Add(new LibHeifCodec(), 0);

            // JPEG 2000 与 JPEG XL 同样只做系统探测：找不到原生库时保留“不支持”的明确报错
            if (OpenJpegDecoder.IsAvailable) Add(new OpenJpegDecoder(), 0);
            if (LibJxlDecoder.IsAvailable) Add(new LibJxlDecoder(), 0);

            // 系统编码线与解码线并存：HEIC 仍由纯托管 HeicEncoder 默认承接，需要 x265 时可调用 LibHeifEncoder.RegisterHeic() 提升优先级
            if (LibHeifEncoder.IsAvailable)
            {
                Add(new LibHeifEncoder(), 0);
                Add(new LibHeifEncoder(true), 0);
            }
            if (OpenJpegEncoder.IsAvailable) Add(new OpenJpegEncoder(), 0);
            if (LibJxlEncoder.IsAvailable) Add(new LibJxlEncoder(), 0);

            // macOS 的 ImageIO 只做兜底：托管实现已经覆盖的格式仍由托管实现先命中
            if (MacImageIOCodec.IsAvailable) Add(new MacImageIOCodec(), 0);
#endif

#if WINDOWS
            // 系统图像管线与托管实现同优先级：托管先注册，同分时托管优先；AVIF 等托管没有的格式由系统承接。
            // 基准数据确认系统实现更快的格式，再把对应实例的优先级上调。
            if (WindowsImagingCodec.IsSupported)
            {
                foreach (var format in new[] { "jpeg", "png", "bmp", "gif", "tiff", "heic", "avif", "ico" })
                {
                    var codec = WindowsImagingCodec.Create(format);
                    if (codec != null) Add(codec, 0);
                }
            }
#endif
        }
    }

    /// <summary>注册编解码器</summary>
    /// <param name="codec">编解码器实例</param>
    public void Register(IImageCodecInfo codec) => Register(codec, 0, false);

    /// <summary>注册编解码器</summary>
    /// <param name="codec">编解码器实例</param>
    /// <param name="priority">优先级，数值越大越优先</param>
    /// <param name="replace">是否替换同类型的已有注册</param>
    public void Register(IImageCodecInfo codec, Int32 priority, Boolean replace = false)
    {
        if (codec == null) throw new ArgumentNullException(nameof(codec));

        lock (_lock)
        {
            Add(codec, priority, replace);
        }
    }

    /// <summary>注册解码器</summary>
    /// <param name="decoder">解码器实例</param>
    /// <param name="priority">优先级</param>
    /// <param name="replace">是否替换同类型的已有注册</param>
    public void RegisterDecoder(IImageDecoder decoder, Int32 priority = 0, Boolean replace = false)
    {
        if (decoder == null) throw new ArgumentNullException(nameof(decoder));

        lock (_lock)
        {
            Add(decoder, priority, replace);
        }
    }

    /// <summary>注册编码器</summary>
    /// <param name="encoder">编码器实例</param>
    /// <param name="priority">优先级</param>
    /// <param name="replace">是否替换同类型的已有注册</param>
    public void RegisterEncoder(IImageEncoder encoder, Int32 priority = 0, Boolean replace = false)
    {
        if (encoder == null) throw new ArgumentNullException(nameof(encoder));

        lock (_lock)
        {
            Add(encoder, priority, replace);
        }
    }
    #endregion

    #region 查找
    /// <summary>按扩展名查找编解码器</summary>
    /// <param name="extension">扩展名，可带前导点，也可传入包含扩展名的文件名</param>
    /// <returns>匹配的编解码器，未找到时返回空</returns>
    public IImageCodecInfo FindByExtension(String extension)
    {
        if (extension == null) throw new ArgumentNullException(nameof(extension));

        var ext = NormalizeExtension(extension);
        if (ext.Length == 0) return null;

        foreach (var codec in Codecs)
        {
            if (MatchesExtension(codec, ext)) return codec;
        }

        return null;
    }

    /// <summary>按数据特征查找解码器</summary>
    /// <param name="data">图像数据</param>
    /// <returns>首个可识别该数据的解码器，未找到时返回空</returns>
    public IImageDecoder FindDecoder(ReadOnlySpan<Byte> data) => FindDecoder(data, out _);

    private IImageDecoder FindDecoder(ReadOnlySpan<Byte> data, out String format)
    {
        foreach (var decoder in Decoders)
        {
            if (!decoder.Capabilities.HasFlag(ImageCodecCapabilities.Decode)) continue;
            if (decoder.TryDetectFormat(data, out format)) return decoder;
        }

        format = null;

        return null;
    }

    /// <summary>按格式名查找解码器</summary>
    /// <param name="format">格式名或扩展名，例如 PNG 或 png</param>
    /// <returns>匹配的解码器，未找到时返回空</returns>
    public IImageDecoder FindDecoder(String format)
    {
        if (format == null) throw new ArgumentNullException(nameof(format));

        var key = NormalizeExtension(format);
        foreach (var decoder in Decoders)
        {
            if (MatchesFormat(decoder, key)) return decoder;
        }

        return null;
    }

    /// <summary>按扩展名查找编码器</summary>
    /// <param name="extension">扩展名，可带前导点，也可传入包含扩展名的文件名</param>
    /// <returns>匹配的编码器，未找到时返回空</returns>
    public IImageEncoder FindEncoder(String extension)
    {
        if (extension == null) throw new ArgumentNullException(nameof(extension));

        var ext = NormalizeExtension(extension);
        if (ext.Length == 0) return null;

        foreach (var encoder in Encoders)
        {
            if (MatchesExtension(encoder, ext)) return encoder;
        }

        return null;
    }

    /// <summary>按格式名查找编码器</summary>
    /// <param name="format">格式名或扩展名</param>
    /// <returns>匹配的编码器，未找到时返回空</returns>
    public IImageEncoder FindEncoderByFormat(String format)
    {
        if (format == null) throw new ArgumentNullException(nameof(format));

        var key = NormalizeExtension(format);
        foreach (var encoder in Encoders)
        {
            if (MatchesFormat(encoder, key)) return encoder;
        }

        return null;
    }

    /// <summary>按 MIME 类型查找编码器</summary>
    /// <param name="mimeType">MIME 类型，例如 image/png</param>
    /// <returns>匹配的编码器，未找到时返回空</returns>
    public IImageEncoder FindEncoderByMimeType(String mimeType)
    {
        if (mimeType == null) throw new ArgumentNullException(nameof(mimeType));

        var index = mimeType.IndexOf('/');
        var subtype = index >= 0 ? mimeType.Substring(index + 1) : mimeType;
        if (subtype.Equals("jpeg", StringComparison.OrdinalIgnoreCase) || subtype.Equals("pjpeg", StringComparison.OrdinalIgnoreCase)) subtype = "jpg";
        if (subtype.Equals("x-icon", StringComparison.OrdinalIgnoreCase) || subtype.Equals("vnd.microsoft.icon", StringComparison.OrdinalIgnoreCase)) subtype = "ico";
        if (subtype.Equals("svg+xml", StringComparison.OrdinalIgnoreCase)) subtype = "svg";

        return FindEncoder(subtype);
    }

    /// <summary>查找能够读取文件头信息的解码器</summary>
    /// <param name="data">图像数据</param>
    /// <returns>匹配的解码器，未找到时返回空</returns>
    public IImageDecoder FindInfoProvider(ReadOnlySpan<Byte> data)
    {
        foreach (var decoder in Decoders)
        {
            if (!decoder.Capabilities.HasFlag(ImageCodecCapabilities.Info)) continue;
            if (decoder.TryReadInfo(data, out _)) return decoder;
        }

        return null;
    }

    /// <summary>尝试按数据特征识别实际格式，不解码像素</summary>
    /// <param name="data">图像数据，只需包含待识别格式所需的头部特征</param>
    /// <param name="format">识别出的实际格式名，如 JPEG、PNG；未识别时为 null</param>
    /// <returns>有解码器认出该数据时返回 true；不校验像素完整性或可解码性</returns>
    /// <remarks>枚举带解码能力的注册项；识别到首个匹配项即返回。调用方的识别器抛异常时异常会继续抛出。</remarks>
    /// <example>
    /// <code>
    /// var data = File.ReadAllBytes("upload.bin");
    /// if (registry.TryDetectFormat(data, out var format)) Console.WriteLine(format);
    /// </code>
    /// </example>
    public Boolean TryDetectFormat(ReadOnlySpan<Byte> data, out String format) => FindDecoder(data, out format) != null;
    #endregion

    #region 辅助
    private void Add(IImageCodecInfo codec, Int32 priority = 0, Boolean replace = false)
    {
        if (replace)
        {
            for (var i = _entries.Count - 1; i >= 0; i--)
            {
                if (_entries[i].Codec.GetType() == codec.GetType()) _entries.RemoveAt(i);
            }
        }
        else
        {
            foreach (var entry in _entries)
            {
                if (ReferenceEquals(entry.Codec, codec))
                {
                    entry.Priority = priority;
                    return;
                }
            }
        }

        _entries.Add(new Entry { Codec = codec, Priority = priority });
    }

    private static Boolean MatchesExtension(IImageCodecInfo codec, String ext)
    {
        var extensions = codec.Extensions;
        if (extensions == null) return false;

        foreach (var item in extensions)
        {
            if (item == null) continue;
            if (String.Equals(NormalizeExtension(item), ext, StringComparison.OrdinalIgnoreCase)) return true;
        }

        return false;
    }

    private static Boolean MatchesFormat(IImageCodecInfo codec, String key)
    {
        if (String.Equals(codec.Name, key, StringComparison.OrdinalIgnoreCase)) return true;

        return MatchesExtension(codec, key);
    }

    private static String NormalizeExtension(String extension)
    {
        var ext = extension.Trim();
        if (ext.Length == 0) return ext;

        var index = ext.LastIndexOf('.');
        if (index >= 0) ext = ext.Substring(index + 1);

        return ext.Trim().ToLowerInvariant();
    }
    #endregion
}
