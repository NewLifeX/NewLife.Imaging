using System.Buffers;

using NewLife.Imaging.Processing;

namespace NewLife.Imaging.Codecs;

/// <summary>解码器基类，提供流式、缓冲解码与信息读取的默认实现</summary>
public abstract class ImageDecoder : IImageDecoder
{
    #region 属性
    /// <summary>显示名称</summary>
    public abstract String Name { get; }

    /// <summary>支持的扩展名</summary>
    public abstract IReadOnlyList<String> Extensions { get; }

    /// <inheritdoc />
#if NETCOREAPP3_0_OR_GREATER
    public virtual String MediaType => null;
#else
    public virtual String MediaType { get; }
#endif

    /// <summary>能力标志</summary>
    public virtual ImageCodecCapabilities Capabilities => ImageCodecCapabilities.Decode | ImageCodecCapabilities.Info;
    #endregion

    #region 解码
    /// <summary>识别实际格式</summary>
    /// <param name="data">待检测的图像数据</param>
    /// <param name="format">识别出的实际格式</param>
    /// <returns>可识别时返回 true</returns>
    public abstract Boolean TryDetectFormat(ReadOnlySpan<Byte> data, out String format);

    /// <summary>将图像数据解码为图像帧</summary>
    /// <param name="data">图像数据</param>
    /// <param name="options">解码选项</param>
    /// <returns>解码得到的图像帧</returns>
    public abstract ImageFrame Decode(ReadOnlyMemory<Byte> data, ImageDecodeOptions options = null);

    /// <summary>从流异步解码；默认把流读入内存后调用内存解码</summary>
    /// <param name="stream">图像流</param>
    /// <param name="options">解码选项</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>解码得到的图像帧</returns>
    public virtual async Task<ImageFrame> DecodeAsync(Stream stream, ImageDecodeOptions options = null, CancellationToken cancellationToken = default)
    {
        var data = await ReadAllAsync(stream, cancellationToken).ConfigureAwait(false);

        return Decode(data, options);
    }

    /// <summary>解码到调用方缓冲；默认解码后转换像素格式并逐行复制</summary>
    /// <param name="data">图像数据</param>
    /// <param name="destination">目标缓冲</param>
    /// <param name="stride">目标行跨度</param>
    /// <param name="format">目标像素格式</param>
    /// <param name="options">解码选项</param>
    /// <returns>目标缓冲足够且解码成功时返回 true</returns>
    public virtual Boolean TryDecodeInto(ReadOnlyMemory<Byte> data, Span<Byte> destination, Int32 stride, PixelFormat format, ImageDecodeOptions options = null)
    {
        if (data.IsEmpty || destination.IsEmpty) return false;

        ImageFrame frame;
        try
        {
            frame = Decode(data, options);
            if (options != null && options.MaxPixels > 0 && (Int64)frame.Width * frame.Height > options.MaxPixels) return false;
        }
        catch (InvalidDataException)
        {
            return false;
        }

        var converted = frame.Format == format ? frame : ImageProcessor.Convert(frame, format);
        var rowBytes = converted.Width * format.GetBytesPerPixel();
        var rowStride = stride <= 0 ? rowBytes : stride;
        if (rowStride < rowBytes || destination.Length < (Int64)rowStride * converted.Height) return false;

        for (var y = 0; y < converted.Height; y++)
        {
            converted.GetRowSpan(y).CopyTo(destination.Slice(y * rowStride, rowBytes));
        }

        return true;
    }
    #endregion

    #region 信息与元数据
    /// <summary>读取文件头信息；默认不支持</summary>
    /// <param name="data">图像数据</param>
    /// <param name="info">解析得到的文件头信息</param>
    /// <returns>解析成功时返回 true</returns>
    public virtual Boolean TryReadInfo(ReadOnlySpan<Byte> data, out ImageFileInfo info)
    {
        info = null;

        return false;
    }

    /// <summary>从流异步读取文件头信息</summary>
    /// <param name="stream">图像流</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>文件头信息；无法识别时返回空</returns>
    /// <remarks>最多读取 64KB 前缀，不回退读取剩余文件。尾部索引或非文件头信息可能不完整，按格式能力返回；需要完整解码用 DecodeAsync。</remarks>
    public virtual async Task<ImageFileInfo> ReadInfoAsync(Stream stream, CancellationToken cancellationToken = default)
    {
        if (stream == null) throw new ArgumentNullException(nameof(stream));

        var prefix = ArrayPool<Byte>.Shared.Rent(ImageFile.DefaultPrefixLength);
        try
        {
            var read = 0;
            while (read < ImageFile.DefaultPrefixLength)
            {
                var count = await stream.ReadAsync(prefix, read, ImageFile.DefaultPrefixLength - read, cancellationToken).ConfigureAwait(false);
                if (count <= 0) break;
                if (count > ImageFile.DefaultPrefixLength - read) throw new InvalidDataException("The stream returned more bytes than requested.");

                read += count;
            }

            return TryReadInfo(prefix.AsSpan(0, read), out var info) ? info : null;
        }
        finally
        {
            ArrayPool<Byte>.Shared.Return(prefix);
        }
    }

    /// <summary>读取元数据；默认不支持</summary>
    /// <param name="data">图像数据</param>
    /// <param name="metadata">解析得到的元数据</param>
    /// <returns>解析成功时返回 true</returns>
    public virtual Boolean TryReadMetadata(ReadOnlySpan<Byte> data, out ImageMetadata metadata)
    {
        metadata = null;

        return false;
    }

    /// <summary>从流异步读取元数据</summary>
    /// <param name="stream">图像流</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>元数据；没有或无法识别时返回空</returns>
    /// <remarks>用 ImageCodecs.ReadMetadataAsync 的有界窗口读取流；直接调用解码器的此方法可能需读取整份图像。</remarks>
    public virtual async Task<ImageMetadata> ReadMetadataAsync(Stream stream, CancellationToken cancellationToken = default)
    {
        var data = await ReadAllAsync(stream, cancellationToken).ConfigureAwait(false);

        return TryReadMetadata(data, out var metadata) ? metadata : null;
    }
    #endregion

    #region 辅助
    /// <summary>按解码选项转换像素格式</summary>
    /// <param name="frame">解码得到的帧</param>
    /// <param name="options">解码选项</param>
    /// <returns>目标格式的帧；无需转换时返回原帧</returns>
    /// <remarks>依次应用区域裁剪、整数分母缩放与像素格式转换。</remarks>
    protected static ImageFrame ApplyOptions(ImageFrame frame, ImageDecodeOptions options)
    {
        if (frame == null || options == null) return frame;
        if (options.MaxPixels > 0 && (Int64)frame.Width * frame.Height > options.MaxPixels)
            throw new InvalidDataException($"Image exceeds MaxPixels ({options.MaxPixels}).");

        var result = frame;
        if (options.Region is ImageRect region)
        {
            if (region.X < 0 || region.Y < 0 || region.Width <= 0 || region.Height <= 0)
                throw new ArgumentOutOfRangeException(nameof(options), "The decode region is invalid.");
            if ((Int64)region.X + region.Width > result.Width || (Int64)region.Y + region.Height > result.Height)
                throw new ArgumentOutOfRangeException(nameof(options), "The decode region exceeds the image.");

            result = ImageProcessor.Crop(result, region.X, region.Y, region.Width, region.Height);
        }

        if (options.ScaleDenominator < 1)
            throw new ArgumentOutOfRangeException(nameof(options), options.ScaleDenominator, "ScaleDenominator must be positive");
        if (options.ScaleDenominator > 1)
        {
            var width = Math.Max(1, result.Width / options.ScaleDenominator);
            var height = Math.Max(1, result.Height / options.ScaleDenominator);
            if (width != result.Width || height != result.Height) result = ImageProcessor.Resize(result, width, height, ImageResizeMode.Area);
        }

        return result.Format == options.Format ? result : ImageProcessor.Convert(result, options.Format);
    }

    /// <summary>把流读入内存，供默认异步实现使用</summary>
    /// <param name="stream">图像流</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>完整数据</returns>
    internal static async Task<Byte[]> ReadAllAsync(Stream stream, CancellationToken cancellationToken)
    {
        if (stream == null) throw new ArgumentNullException(nameof(stream));

        if (stream is MemoryStream memory) return memory.ToArray();

        if (stream.CanSeek && stream.Length >= stream.Position && stream.Length - stream.Position <= Int32.MaxValue)
        {
            var length = (Int32)(stream.Length - stream.Position);
            var data = new Byte[length];
            var offset = 0;
            while (offset < length)
            {
                var count = await stream.ReadAsync(data, offset, length - offset, cancellationToken).ConfigureAwait(false);
                if (count <= 0) break;

                offset += count;
            }

            if (offset == length) return data;

            var partial = new Byte[offset];
            Buffer.BlockCopy(data, 0, partial, 0, offset);

            return partial;
        }

        using var buffer = new MemoryStream();
        await stream.CopyToAsync(buffer, 81920, cancellationToken).ConfigureAwait(false);

        return buffer.ToArray();
    }
    #endregion
}

/// <summary>编码器基类，提供流式编码的默认实现</summary>
public abstract class ImageEncoder : IImageEncoder
{
    #region 属性
    /// <summary>显示名称</summary>
    public abstract String Name { get; }

    /// <summary>支持的扩展名</summary>
    public abstract IReadOnlyList<String> Extensions { get; }

    /// <inheritdoc />
#if NETCOREAPP3_0_OR_GREATER
    public virtual String MediaType => null;
#else
    public virtual String MediaType { get; }
#endif

    /// <summary>能力标志</summary>
    public virtual ImageCodecCapabilities Capabilities => ImageCodecCapabilities.Encode;
    #endregion

    #region 编码
    /// <summary>将图像帧编码写入目标缓冲</summary>
    /// <param name="frame">图像帧</param>
    /// <param name="writer">目标写入器</param>
    /// <param name="options">编码选项</param>
    public abstract void Encode(ImageFrame frame, IBufferWriter<Byte> writer, ImageEncodeOptions options = null);

    /// <summary>将图像帧编码写入流；默认编码到内存后写入流</summary>
    /// <param name="frame">图像帧</param>
    /// <param name="stream">目标流</param>
    /// <param name="options">编码选项</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>异步任务</returns>
    public virtual Task EncodeAsync(ImageFrame frame, Stream stream, ImageEncodeOptions options = null, CancellationToken cancellationToken = default)
        => WriteAsync(this, frame, stream, options, cancellationToken);
    #endregion

    #region 辅助
    /// <summary>按 <see cref="ImageEncodeOptions.PreserveMetadata"/> 裁剪元数据</summary>
    /// <param name="metadata">待写入的元数据</param>
    /// <param name="options">编码选项</param>
    /// <returns>允许写入的元数据；需要剥离原始块时返回只保留结构化字段的副本</returns>
    internal static ImageMetadata ApplyPreservePolicy(ImageMetadata metadata, ImageEncodeOptions options)
    {
        if (metadata == null || options == null || options.PreserveMetadata) return metadata;

        var result = new ImageMetadata
        {
            Orientation = metadata.Orientation,
            DpiX = metadata.DpiX,
            DpiY = metadata.DpiY,
            Comment = metadata.Comment,
            FrameCount = metadata.FrameCount,
            FrameDelays = metadata.FrameDelays,
            LoopCount = metadata.LoopCount,
        };
        foreach (var item in metadata.Text) result.Text[item.Key] = item.Value;

        return result;
    }

    /// <summary>把编码结果写入流</summary>
    /// <param name="encoder">编码器</param>
    /// <param name="frame">图像帧</param>
    /// <param name="stream">目标流</param>
    /// <param name="options">编码选项</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>异步任务</returns>
    internal static async Task WriteAsync(IImageEncoder encoder, ImageFrame frame, Stream stream, ImageEncodeOptions options, CancellationToken cancellationToken)
    {
        if (encoder == null) throw new ArgumentNullException(nameof(encoder));
        if (frame == null) throw new ArgumentNullException(nameof(frame));
        if (stream == null) throw new ArgumentNullException(nameof(stream));

        using var writer = new CodecBufferWriter();
        encoder.Encode(frame, writer, options);
        var data = writer.ToArray();
        await stream.WriteAsync(data, 0, data.Length, cancellationToken).ConfigureAwait(false);
        await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
    }
    #endregion
}

/// <summary>读写编解码器基类，同时具备解码与编码能力</summary>
/// <remarks>仅用于真正同时支持读写同一格式的编解码器；只有解码或只有编码的实现应继承对应基类。</remarks>
public abstract class ImageCodec : ImageDecoder, IImageEncoder
{
    /// <summary>能力标志</summary>
    public override ImageCodecCapabilities Capabilities => ImageCodecCapabilities.Decode | ImageCodecCapabilities.Encode | ImageCodecCapabilities.Info;

    /// <summary>将图像帧编码写入目标缓冲</summary>
    /// <param name="frame">图像帧</param>
    /// <param name="writer">目标写入器</param>
    /// <param name="options">编码选项</param>
    public abstract void Encode(ImageFrame frame, IBufferWriter<Byte> writer, ImageEncodeOptions options = null);

    /// <summary>将图像帧编码写入流</summary>
    /// <param name="frame">图像帧</param>
    /// <param name="stream">目标流</param>
    /// <param name="options">编码选项</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>异步任务</returns>
    public virtual Task EncodeAsync(ImageFrame frame, Stream stream, ImageEncodeOptions options = null, CancellationToken cancellationToken = default)
        => ImageEncoder.WriteAsync(this, frame, stream, options, cancellationToken);
}
