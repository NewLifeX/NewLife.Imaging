using System.Buffers;
using NewLife.Data;
using NewLife.Imaging.Processing;

namespace NewLife.Imaging.Codecs;

/// <summary>图像编解码器静态入口</summary>
/// <remarks>默认注册内置编解码器；自定义实现可注册到 <see cref="Default"/> 或独立注册表。</remarks>
public static class ImageCodecs
{
    #region 属性
    /// <summary>默认注册表</summary>
    public static ImageCodecRegistry Default { get; } = new(true);

    /// <summary>已注册的编解码器快照</summary>
    public static IReadOnlyList<IImageCodecInfo> Codecs => Default.Codecs;

    /// <summary>已注册的解码器快照</summary>
    public static IReadOnlyList<IImageDecoder> Decoders => Default.Decoders;

    /// <summary>已注册的编码器快照</summary>
    public static IReadOnlyList<IImageEncoder> Encoders => Default.Encoders;
    #endregion

    #region 注册
    /// <summary>注册内置的纯托管编解码器，重复调用不会重复注册</summary>
    public static void RegisterDefaults() => Default.RegisterDefaults();

    /// <summary>注册编解码器</summary>
    /// <param name="codec">编解码器实例</param>
    public static void Register(IImageCodecInfo codec) => Default.Register(codec);

    /// <summary>按优先级注册编解码器</summary>
    /// <param name="codec">编解码器实例</param>
    /// <param name="priority">优先级，数值越大越优先</param>
    /// <param name="replace">是否替换同类型的已有注册</param>
    public static void Register(IImageCodecInfo codec, Int32 priority, Boolean replace = false) => Default.Register(codec, priority, replace);

    /// <summary>注册解码器</summary>
    /// <param name="decoder">解码器实例</param>
    /// <param name="priority">优先级</param>
    /// <param name="replace">是否替换同类型已有注册</param>
    public static void RegisterDecoder(IImageDecoder decoder, Int32 priority = 0, Boolean replace = false) => Default.RegisterDecoder(decoder, priority, replace);

    /// <summary>注册编码器</summary>
    /// <param name="encoder">编码器实例</param>
    /// <param name="priority">优先级</param>
    /// <param name="replace">是否替换同类型已有注册</param>
    public static void RegisterEncoder(IImageEncoder encoder, Int32 priority = 0, Boolean replace = false) => Default.RegisterEncoder(encoder, priority, replace);
    #endregion

    #region 查找
    /// <summary>按扩展名查找编解码器</summary>
    /// <param name="extension">扩展名，可带前导点，也可传入包含扩展名的文件名</param>
    /// <returns>匹配的编解码器，未找到时返回空</returns>
    public static IImageCodecInfo FindByExtension(String extension) => Default.FindByExtension(extension);

    /// <summary>按数据特征查找解码器</summary>
    /// <param name="data">图像数据</param>
    /// <returns>首个可识别该数据的解码器，未找到时返回空</returns>
    public static IImageDecoder FindByData(ReadOnlySpan<Byte> data) => Default.FindDecoder(data);

    /// <summary>按格式名查找解码器</summary>
    /// <param name="format">格式名或扩展名</param>
    /// <returns>匹配的解码器，未找到时返回空</returns>
    public static IImageDecoder FindDecoder(String format) => Default.FindDecoder(format);

    /// <summary>按扩展名查找编码器</summary>
    /// <param name="extension">扩展名</param>
    /// <returns>匹配的编码器，未找到时返回空</returns>
    public static IImageEncoder FindEncoder(String extension) => Default.FindEncoder(extension);

    /// <summary>按格式名查找编码器</summary>
    /// <param name="format">格式名或扩展名</param>
    /// <returns>匹配的编码器，未找到时返回空</returns>
    public static IImageEncoder FindEncoderByFormat(String format) => Default.FindEncoderByFormat(format);

    /// <summary>按 MIME 类型查找编码器</summary>
    /// <param name="mimeType">MIME 类型</param>
    /// <returns>匹配的编码器，未找到时返回空</returns>
    public static IImageEncoder FindEncoderByMimeType(String mimeType) => Default.FindEncoderByMimeType(mimeType);
    #endregion

    #region 解码
    /// <summary>按数据特征识别格式并解码</summary>
    /// <param name="data">图像数据</param>
    /// <param name="options">解码选项</param>
    /// <returns>解码后的图像帧</returns>
    /// <exception cref="NotSupportedException">没有解码器能够识别该数据</exception>
    public static ImageFrame Decode(ReadOnlyMemory<Byte> data, ImageDecodeOptions options = null)
    {
        Report(options?.Progress, 0, 1, "decode");
        var decoder = Default.FindDecoder(data.Span) ?? throw new NotSupportedException("Unsupported image format.");
        var frame = decoder.Decode(data, options);
        if (frame == null) throw new InvalidOperationException($"{decoder.Name} decoder returned no image.");
        if (options != null && options.MaxPixels > 0 && (Int64)frame.Width * frame.Height > options.MaxPixels)
            throw new InvalidDataException($"Image exceeds MaxPixels ({options.MaxPixels}).");

        if (options != null && options.ApplyOrientation && decoder.TryReadMetadata(data.Span, out var metadata) && metadata != null)
            frame = ImageProcessor.AutoOrient(frame, metadata.Orientation);

        var format = options?.Format ?? PixelFormat.Rgba32;
        var result = frame.Format == format ? frame : ImageProcessor.Convert(frame, format);
        Report(options?.Progress, 1, 1, "decode");

        return result;
    }

    /// <summary>按数据特征识别格式并解码</summary>
    /// <param name="data">图像数据</param>
    /// <param name="format">目标像素格式</param>
    /// <returns>解码后的图像帧</returns>
    public static ImageFrame Decode(ReadOnlyMemory<Byte> data, PixelFormat format) => Decode(data, new ImageDecodeOptions { Format = format });

    /// <summary>按数据特征识别格式并解码，输出像素由池化数据包承载</summary>
    /// <param name="data">图像数据</param>
    /// <param name="options">解码选项；<see cref="ImageDecodeOptions.OutputBuffer"/> 会被忽略</param>
    /// <returns>图像帧租约；释放租约即归还像素内存</returns>
    /// <remarks>
    /// 先用文件头推算目标格式所需的字节数，再用 <see cref="OwnerPacket"/> 租用缓冲解码，
    /// 解码器可直接写入该缓冲时不会再分配输出数组。头部不可读或尺寸异常时退化为普通解码，
    /// 返回的帧自带数组，释放租约无副作用。
    /// </remarks>
    public static ImageFrameLease DecodeOwned(ReadOnlyMemory<Byte> data, ImageDecodeOptions options = null)
    {
        var format = options?.Format ?? PixelFormat.Rgba32;
        var length = 0L;
        if (TryReadInfo(data.Span, out var info) && info != null && info.Width > 0 && info.Height > 0)
            length = (Int64)info.Width * info.Height * format.GetBytesPerPixel();

        if (length is <= 0 or > Int32.MaxValue)
        {
            var plain = Decode(data, options);

            return new ImageFrameLease(plain, new FixedMemoryOwner(plain.Data));
        }

        var packet = new OwnerPacket((Int32)length);
        try
        {
            var frame = Decode(data, CopyWithBuffer(options, format, packet.GetMemory()));

            return new ImageFrameLease(frame, new ImageMemory.PacketMemoryOwner(packet));
        }
        catch
        {
            packet.Dispose();
            throw;
        }
    }

    /// <summary>复制解码选项并替换输出缓冲</summary>
    private static ImageDecodeOptions CopyWithBuffer(ImageDecodeOptions options, PixelFormat format, Memory<Byte> buffer) => new()
    {
        Format = format,
        MaxPixels = options?.MaxPixels ?? 0,
        MaxFrames = options?.MaxFrames ?? 0,
        ApplyOrientation = options?.ApplyOrientation ?? false,
        Region = options?.Region,
        ScaleDenominator = options?.ScaleDenominator ?? 1,
        Pool = options?.Pool,
        Progress = options?.Progress,
        OutputBuffer = buffer,
    };

    /// <summary>包装帧自带数组的所有者，释放时无操作</summary>
    private sealed class FixedMemoryOwner(Memory<Byte> memory) : IMemoryOwner<Byte>
    {
        public Memory<Byte> Memory => memory;

        public void Dispose() { }
    }

    /// <summary>从流异步解码</summary>
    /// <param name="stream">图像流</param>
    /// <param name="options">解码选项</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>解码后的图像帧</returns>
    public static async Task<ImageFrame> DecodeAsync(Stream stream, ImageDecodeOptions options = null, CancellationToken cancellationToken = default)
    {
        if (stream == null) throw new ArgumentNullException(nameof(stream));

        Report(options?.Progress, 0, 1, "read");
        var data = await ImageDecoder.ReadAllAsync(stream, cancellationToken).ConfigureAwait(false);

        return Decode(data, options);
    }

    /// <summary>解码到调用方缓冲</summary>
    /// <param name="data">图像数据</param>
    /// <param name="destination">目标缓冲</param>
    /// <param name="stride">目标行跨度</param>
    /// <param name="format">目标像素格式</param>
    /// <param name="options">解码选项</param>
    /// <returns>目标缓冲足够且解码成功时返回 true</returns>
    public static Boolean DecodeInto(ReadOnlyMemory<Byte> data, Span<Byte> destination, Int32 stride, PixelFormat format, ImageDecodeOptions options = null)
    {
        var decoder = Default.FindDecoder(data.Span);

        return decoder != null && decoder.TryDecodeInto(data, destination, stride, format, options);
    }

    /// <summary>尝试按数据特征识别格式并解码</summary>
    /// <param name="data">图像数据</param>
    /// <param name="frame">解码后的图像帧</param>
    /// <param name="format">目标像素格式</param>
    /// <returns>解码成功时返回 true</returns>
    public static Boolean TryDecode(ReadOnlyMemory<Byte> data, out ImageFrame frame, PixelFormat format = PixelFormat.Rgba32)
    {
        try
        {
            frame = Decode(data, format);
            return true;
        }
        catch (Exception ex) when (ex is InvalidDataException || ex is NotSupportedException || ex is ArgumentException)
        {
            frame = null;
            return false;
        }
    }

    /// <summary>读取图像文件头信息，不解码像素</summary>
    /// <param name="data">图像数据</param>
    /// <param name="info">解析得到的文件头信息</param>
    /// <returns>解析成功时返回 true</returns>
    public static Boolean TryReadInfo(ReadOnlySpan<Byte> data, out ImageFileInfo info)
    {
        try
        {
            var decoder = Default.FindInfoProvider(data) ?? Default.FindDecoder(data);
            if (decoder != null && decoder.TryReadInfo(data, out info)) return true;
        }
        catch (Exception ex) when (ex is InvalidDataException || ex is ArgumentException)
        {
        }

        info = null;
        return false;
    }

    /// <summary>从流异步读取图像文件头信息</summary>
    /// <param name="stream">图像流</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>文件头信息；无法识别时返回空</returns>
    /// <remarks>最多读取 64KB 文件头，不加载整图；尺寸/DPI 等依赖文件头的信息可能为空，为兼容旧行为，多帧数未必准确。</remarks>
    public static async Task<ImageFileInfo> ReadInfoAsync(Stream stream, CancellationToken cancellationToken = default)
    {
        if (stream == null) throw new ArgumentNullException(nameof(stream));

        var prefix = await ReadPrefixAsync(stream, ImageFile.DefaultPrefixLength, cancellationToken).ConfigureAwait(false);
        var decoder = Default.FindInfoProvider(prefix) ?? Default.FindDecoder(prefix);
        return decoder != null ? await decoder.ReadInfoAsync(new MemoryStream(prefix, false), cancellationToken).ConfigureAwait(false) : null;
    }

    /// <summary>从流异步读取图像文件头信息，先读指定前缀，不足时回读剩余数据</summary>
    /// <param name="stream">图像流，从当前位置开始读取</param>
    /// <param name="prefixLength">前缀字节数；头部信息落在前缀之外时回退读取剩余数据</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>文件头信息；无法识别时返回空</returns>
    /// <remarks>尺寸与方向通常在前几十字节内，读前缀即可命中；TIFF 尾部 IFD 等场景自动回退，不会返回错误结果。</remarks>
    public static async Task<ImageFileInfo> ReadInfoAsync(Stream stream, Int32 prefixLength, CancellationToken cancellationToken = default)
    {
        if (stream == null) throw new ArgumentNullException(nameof(stream));

        var data = await ReadPrefixAsync(stream, prefixLength, cancellationToken).ConfigureAwait(false);
        if (TryReadInfo(data, out var info)) return info;

        // 前缀未命中：头部信息可能在文件尾部（如 TIFF IFD），把剩余数据接上再解析
        data = await ReadRestAsync(stream, data, cancellationToken).ConfigureAwait(false);

        return TryReadInfo(data, out info) ? info : null;
    }

    /// <summary>读取图像元数据，不解码像素</summary>
    /// <param name="data">图像数据</param>
    /// <param name="metadata">解析得到的元数据</param>
    /// <returns>解析成功时返回 true</returns>
    public static Boolean TryReadMetadata(ReadOnlySpan<Byte> data, out ImageMetadata metadata)
    {
        try
        {
            var decoder = Default.FindDecoder(data);
            if (decoder != null && decoder.TryReadMetadata(data, out metadata)) return true;
        }
        catch (Exception ex) when (ex is InvalidDataException || ex is ArgumentException)
        {
        }

        metadata = null;
        return false;
    }

    /// <summary>从流异步读取图像元数据</summary>
    /// <param name="stream">图像流</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>元数据；没有或无法识别时返回空</returns>
    public static async Task<ImageMetadata> ReadMetadataAsync(Stream stream, CancellationToken cancellationToken = default)
    {
        if (stream == null) throw new ArgumentNullException(nameof(stream));

        var data = await ImageDecoder.ReadAllAsync(stream, cancellationToken).ConfigureAwait(false);

        return TryReadMetadata(data, out var metadata) ? metadata : null;
    }

    /// <summary>从流异步读取图像元数据，先读指定前缀，不足时回读剩余数据</summary>
    /// <param name="stream">图像流，从当前位置开始读取</param>
    /// <param name="prefixLength">前缀字节数；EXIF/XMP 落在前缀之外时回退读取剩余数据</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>元数据；没有或无法识别时返回空</returns>
    public static async Task<ImageMetadata> ReadMetadataAsync(Stream stream, Int32 prefixLength, CancellationToken cancellationToken = default)
    {
        if (stream == null) throw new ArgumentNullException(nameof(stream));

        var data = await ReadPrefixAsync(stream, prefixLength, cancellationToken).ConfigureAwait(false);
        if (TryReadMetadata(data, out var metadata)) return metadata;

        // 元数据可能在文件尾部（如 PNG 尾部文本块、TIFF 尾部 IFD），把剩余数据接上再解析
        data = await ReadRestAsync(stream, data, cancellationToken).ConfigureAwait(false);

        return TryReadMetadata(data, out metadata) ? metadata : null;
    }

    /// <summary>检测图像格式名称</summary>
    /// <param name="data">图像数据</param>
    /// <returns>格式名称，无法识别时返回 Unknown</returns>
    public static String DetectFormat(ReadOnlySpan<Byte> data)
    {
        var decoder = Default.FindDecoder(data);
        if (decoder == null) return "Unknown";

        return decoder.TryDetectFormat(data, out var format) ? format : decoder.Name;
    }

    /// <summary>尝试按数据特征识别实际格式，不解码像素</summary>
    /// <param name="data">图像数据，只需包含格式所需的头部特征</param>
    /// <param name="format">识别出的实际格式名，如 JPEG、PNG；未识别时为 null</param>
    /// <returns>有解码器认出该数据时返回 true；不校验像素完整性或可解码性，也不返回 MIME</returns>
    /// <remarks>数据头解析遇到损坏、索引越界、参数或溢出异常时视为未识别并返回 false；不吞掉无可用内存等系统错误。</remarks>
    /// <example>
    /// <code>
    /// if (ImageCodecs.TryDetectFormat(bytes, out var format)) Console.WriteLine($"Detected {format}");
    /// </code>
    /// </example>
    public static Boolean TryDetectFormat(ReadOnlySpan<Byte> data, out String format)
    {
        try
        {
            return Default.TryDetectFormat(data, out format);
        }
        catch (Exception ex) when (ex is InvalidDataException || ex is ArgumentException || ex is IndexOutOfRangeException || ex is OverflowException)
        {
            format = null;
            return false;
        }
    }

    /// <summary>创建只探测当前已注册图像格式的文件头读取器</summary>
    /// <param name="capacity">一次预读的最多字节数，默认 512；读取后可复用来处理多个文件</param>
    /// <returns>文件头探测器；可重复使用，结束时应释放预读缓冲，不关闭调用方的流</returns>
    /// <remarks>按注册表顺序只探测文件头，不要求 Seek/Length；流不能提供有效格式时不会补读到末尾。</remarks>
    /// <example>
    /// <code>
    /// await using var file = File.OpenRead("upload.bin");
    /// using var probe = ImageCodecs.CreateFormatDetector();
    /// var match = await probe.DetectAsync(file);
    /// if (match != null) Console.WriteLine(match.MediaType);
    /// </code>
    /// </example>
    public static ImageFormatDetector CreateFormatDetector(Int32 capacity = 512) => new(Default, capacity, null);

    /// <summary>从流异步探测图片格式与 MIME，有界预读文件头</summary>
    /// <param name="stream">从当前位置读取的只读流；不要求支持随机定位</param>
    /// <param name="capacity">预读容量；识别成功后立即停止，默认最多 512 字节。容量是读取上界，不是每次请求大小</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>识别出的格式和 MIME；数据不足、未知或超过容量时为空</returns>
    /// <remarks>MIME 由实际格式得出，不使用上传声明或文件扩展名。临时探测缓冲随方法结束归还；未登记的格式不补造 MIME。</remarks>
    public static async Task<ImageFormatMatch> TryDetectFormatAsync(Stream stream, Int32 capacity = 512, CancellationToken cancellationToken = default)
    {
        if (stream == null) throw new ArgumentNullException(nameof(stream));
        if (!stream.CanRead) throw new ArgumentException("The stream must be readable.", nameof(stream));

        using var detector = new ImageFormatDetector(null, capacity);
        return await detector.DetectAsync(stream, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>从文件探测图片格式与 MIME，只读取文件头的有限片段</summary>
    /// <param name="path">图像文件路径，不使用扩展名判断</param>
    /// <param name="capacity">预读容量；默认 512 字节</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>识别出的格式和 MIME；无法识别或超过预读容量时为空</returns>
    /// <remarks>只从文件读取头部片段，不解码图片、不访问文件尾部；截断的像素数据不会由此发现。</remarks>
    public static async Task<ImageFormatMatch> TryDetectFormatAsync(String path, Int32 capacity = 512, CancellationToken cancellationToken = default)
    {
        if (path == null) throw new ArgumentNullException(nameof(path));
        if (capacity <= 0) throw new ArgumentOutOfRangeException(nameof(capacity));

        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1, FileOptions.Asynchronous | FileOptions.SequentialScan);
        return await TryDetectFormatAsync(stream, capacity, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>判断数据是否为已注册解码器可识别的图像</summary>
    /// <param name="data">图像数据</param>
    /// <returns>可识别时返回 true</returns>
    public static Boolean CanDecode(ReadOnlySpan<Byte> data) => Default.FindDecoder(data) != null;
    #endregion

    #region 编码
    /// <summary>按格式编码单帧</summary>
    /// <param name="frame">图像帧</param>
    /// <param name="format">格式名或扩展名</param>
    /// <param name="options">编码选项</param>
    /// <returns>编码后的字节数组</returns>
    public static Byte[] Encode(ImageFrame frame, String format, ImageEncodeOptions options = null)
    {
        var encoder = Default.FindEncoderByFormat(format) ?? throw new NotSupportedException($"Unsupported image format: {format}.");

        Report(options?.Progress, 0, 1, "encode");
        var data = encoder.Encode(frame, options);
        Report(options?.Progress, 1, 1, "encode");

        return data;
    }

    /// <summary>按格式异步编码单帧到流</summary>
    /// <param name="frame">图像帧</param>
    /// <param name="stream">目标流</param>
    /// <param name="format">格式名或扩展名</param>
    /// <param name="options">编码选项</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>异步任务</returns>
    public static async Task EncodeAsync(ImageFrame frame, Stream stream, String format, ImageEncodeOptions options = null, CancellationToken cancellationToken = default)
    {
        var encoder = Default.FindEncoderByFormat(format) ?? throw new NotSupportedException($"Unsupported image format: {format}.");

        Report(options?.Progress, 0, 1, "encode");
        await encoder.EncodeAsync(frame, stream, options, cancellationToken).ConfigureAwait(false);
        Report(options?.Progress, 1, 1, "encode");
    }

    /// <summary>按格式编码多帧</summary>
    /// <param name="frames">帧列表</param>
    /// <param name="format">格式名或扩展名</param>
    /// <param name="options">编码选项</param>
    /// <returns>编码后的字节数组</returns>
    public static Byte[] Encode(IReadOnlyList<ImageFrame> frames, String format, ImageEncodeOptions options = null)
    {
        var encoder = Default.FindEncoderByFormat(format) as IImageFrameEncoder ?? throw new NotSupportedException($"Format does not support multi-frame encoding: {format}.");

        Report(options?.Progress, 0, 1, "encode");
        var data = encoder.EncodeFrames(frames, options);
        Report(options?.Progress, 1, 1, "encode");

        return data;
    }

    /// <summary>按格式异步编码多帧到流</summary>
    /// <param name="frames">帧列表</param>
    /// <param name="stream">目标流</param>
    /// <param name="format">格式名或扩展名</param>
    /// <param name="options">编码选项</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>异步任务</returns>
    public static async Task EncodeFramesAsync(IReadOnlyList<ImageFrame> frames, Stream stream, String format, ImageEncodeOptions options = null, CancellationToken cancellationToken = default)
    {
        var encoder = Default.FindEncoderByFormat(format) as IImageFrameEncoder ?? throw new NotSupportedException($"Format does not support multi-frame encoding: {format}.");

        Report(options?.Progress, 0, 1, "encode");
        await encoder.EncodeFramesAsync(frames, stream, options, cancellationToken).ConfigureAwait(false);
        Report(options?.Progress, 1, 1, "encode");
    }
    #endregion

    #region 多帧解码
    /// <summary>打开内存多帧读取器</summary>
    /// <param name="data">图像数据</param>
    /// <param name="options">解码选项</param>
    /// <returns>多帧读取器</returns>
    public static IImageFrameReader OpenFrames(ReadOnlyMemory<Byte> data, ImageDecodeOptions options = null)
    {
        var codec = Default.FindDecoder(data.Span) ?? throw new NotSupportedException("Unsupported image format.");
        if (codec is IImageFrameDecoder decoder) return decoder.OpenFrames(data, options);

        var frame = codec.Decode(data, options);
        var info = codec.TryReadInfo(data.Span, out var fileInfo) ? fileInfo : new ImageFileInfo(frame.Width, frame.Height, codec.Name, 1);

        return new StillFrameReader(frame, info);
    }

    /// <summary>从流异步打开多帧读取器</summary>
    /// <param name="stream">图像流</param>
    /// <param name="options">解码选项</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>多帧读取器</returns>
    public static async Task<IImageFrameReader> OpenFramesAsync(Stream stream, ImageDecodeOptions options = null, CancellationToken cancellationToken = default)
    {
        if (stream == null) throw new ArgumentNullException(nameof(stream));

        Report(options?.Progress, 0, 1, "read");
        var data = await ImageDecoder.ReadAllAsync(stream, cancellationToken).ConfigureAwait(false);
        var reader = OpenFrames(data, options);
        Report(options?.Progress, 1, 1, "decode");

        return reader;
    }
    #endregion

    #region 辅助
    private static void Report(IProgress<ImageProgress> progress, Int32 processed, Int32 total, String stage) => progress?.Report(new ImageProgress(processed, total, stage));

    /// <summary>从流读取不超过指定长度的前缀</summary>
    /// <param name="stream">图像流</param>
    /// <param name="length">最大字节数</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>读到的前缀，可能短于请求长度</returns>
    private static async Task<Byte[]> ReadPrefixAsync(Stream stream, Int32 length, CancellationToken cancellationToken)
    {
        if (length <= 0) throw new ArgumentOutOfRangeException(nameof(length), "Prefix length must be positive.");

        var buffer = new Byte[length];
        var offset = 0;
        while (offset < length)
        {
            var count = await stream.ReadAsync(buffer, offset, length - offset, cancellationToken).ConfigureAwait(false);
            if (count <= 0) break;
            offset += count;
        }

        if (offset == length) return buffer;

        var partial = new Byte[offset];
        Buffer.BlockCopy(buffer, 0, partial, 0, offset);

        return partial;
    }

    /// <summary>把已读前缀与流内剩余数据拼成完整字节</summary>
    /// <param name="stream">图像流，从当前位置读到末尾</param>
    /// <param name="prefix">已经读出的前缀</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>完整数据</returns>
    private static async Task<Byte[]> ReadRestAsync(Stream stream, Byte[] prefix, CancellationToken cancellationToken)
    {
        using var buffer = new MemoryStream(prefix.Length + 81920);
        buffer.Write(prefix, 0, prefix.Length);

        var chunk = new Byte[81920];
        while (true)
        {
            var count = await stream.ReadAsync(chunk, 0, chunk.Length, cancellationToken).ConfigureAwait(false);
            if (count <= 0) break;
            buffer.Write(chunk, 0, count);
        }

        return buffer.ToArray();
    }
    #endregion
}

/// <summary>把单帧解码器适配为逐行读取器</summary>
internal sealed class StillFrameReader : IImageFrameReader
{
    private readonly ImageFrame _frame;
    private Int32 _row;

    public StillFrameReader(ImageFrame frame, ImageFileInfo info)
    {
        _frame = frame ?? throw new ArgumentNullException(nameof(frame));
        Info = info ?? new ImageFileInfo(frame.Width, frame.Height, null, 1);
    }

    public ImageFileInfo Info { get; }

    public Int32 FrameCount => 1;

    public Int32? LoopCount => null;

    public ImageFrameInfo GetFrameInfo(Int32 index)
    {
        if (index != 0) throw new ArgumentOutOfRangeException(nameof(index), index, "Frame index is out of range.");
        return new ImageFrameInfo(_frame.Width, _frame.Height, _frame.Format, null);
    }

    public ImageFrame DecodeFrame(Int32 index, ImageDecodeOptions options = null)
    {
        if (index != 0) throw new ArgumentOutOfRangeException(nameof(index), index, "Frame index is out of range.");
        if (options?.Format != null && options.Format != _frame.Format) return ImageProcessor.Convert(_frame, options.Format);

        return _frame;
    }

    public Int32 ReadRows(Span<Byte> destination, Int32 rowCount)
    {
        if (destination.IsEmpty || rowCount <= 0 || _row >= _frame.Height) return 0;

        var count = Math.Min(rowCount, _frame.Height - _row);
        var rowBytes = _frame.Width * _frame.Format.GetBytesPerPixel();
        if (destination.Length < count * rowBytes) throw new ArgumentException("Destination is too small.", nameof(destination));

        for (var i = 0; i < count; i++)
        {
            _frame.GetRowSpan(_row + i).CopyTo(destination.Slice(i * rowBytes, rowBytes));
        }

        _row += count;
        return count;
    }

    public void Dispose() { }
}
