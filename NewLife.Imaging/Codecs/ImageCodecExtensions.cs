using System.Buffers;

namespace NewLife.Imaging.Codecs;

/// <summary>编解码器便捷扩展</summary>
/// <remarks>数组、流、缓冲写入与多帧读写都通过扩展方法复用同一套核心契约。</remarks>
public static class ImageCodecExtensions
{
    #region 解码
    /// <summary>检查数据是否为当前解码器可识别的格式</summary>
    /// <param name="decoder">解码器</param>
    /// <param name="data">待检测的图像数据</param>
    /// <returns>可识别时返回 true</returns>
    public static Boolean CanDecode(this IImageDecoder decoder, ReadOnlySpan<Byte> data)
    {
        if (decoder == null) throw new ArgumentNullException(nameof(decoder));

        return decoder.Capabilities.HasFlag(ImageCodecCapabilities.Decode) && decoder.TryDetectFormat(data, out _);
    }

    /// <summary>按像素格式解码</summary>
    /// <param name="decoder">解码器</param>
    /// <param name="data">图像数据</param>
    /// <param name="format">目标像素格式</param>
    /// <returns>解码后的图像帧</returns>
    public static ImageFrame Decode(this IImageDecoder decoder, ReadOnlyMemory<Byte> data, PixelFormat format)
    {
        if (decoder == null) throw new ArgumentNullException(nameof(decoder));

        return decoder.Decode(data, new ImageDecodeOptions { Format = format });
    }
    #endregion

    #region 编码
    /// <summary>将图像帧编码为字节数组</summary>
    /// <param name="encoder">编码器</param>
    /// <param name="frame">图像帧</param>
    /// <param name="options">编码选项</param>
    /// <returns>编码后的字节数组</returns>
    public static Byte[] Encode(this IImageEncoder encoder, ImageFrame frame, ImageEncodeOptions options = null)
    {
        if (encoder == null) throw new ArgumentNullException(nameof(encoder));
        if (frame == null) throw new ArgumentNullException(nameof(frame));

        using var writer = new CodecBufferWriter();
        encoder.Encode(frame, writer, options);

        return writer.ToArray();
    }

    /// <summary>按质量将图像帧编码为字节数组</summary>
    /// <param name="encoder">编码器</param>
    /// <param name="frame">图像帧</param>
    /// <param name="quality">编码质量</param>
    /// <returns>编码后的字节数组</returns>
    public static Byte[] Encode(this IImageEncoder encoder, ImageFrame frame, Int32 quality)
    {
        if (encoder == null) throw new ArgumentNullException(nameof(encoder));

        return encoder.Encode(frame, quality < 0 ? null : new ImageEncodeOptions { Quality = quality });
    }

    /// <summary>将图像帧编码写入目标缓冲</summary>
    /// <param name="encoder">编码器</param>
    /// <param name="frame">图像帧</param>
    /// <param name="writer">目标写入器</param>
    /// <param name="quality">编码质量</param>
    public static void Encode(this IImageEncoder encoder, ImageFrame frame, IBufferWriter<Byte> writer, Int32 quality = -1)
    {
        if (encoder == null) throw new ArgumentNullException(nameof(encoder));
        if (writer == null) throw new ArgumentNullException(nameof(writer));

        encoder.Encode(frame, writer, quality < 0 ? null : new ImageEncodeOptions { Quality = quality });
    }

    /// <summary>将图像帧同步编码到流</summary>
    /// <param name="encoder">编码器</param>
    /// <param name="frame">图像帧</param>
    /// <param name="stream">目标流</param>
    /// <param name="quality">编码质量</param>
    public static void Encode(this IImageEncoder encoder, ImageFrame frame, Stream stream, Int32 quality = -1)
    {
        if (encoder == null) throw new ArgumentNullException(nameof(encoder));
        if (stream == null) throw new ArgumentNullException(nameof(stream));

        using var writer = new StreamBufferWriter(stream);
        encoder.Encode(frame, writer, quality < 0 ? null : new ImageEncodeOptions { Quality = quality });
        writer.Flush();
    }

    /// <summary>尝试将图像帧编码到指定缓冲区</summary>
    /// <param name="encoder">编码器</param>
    /// <param name="frame">图像帧</param>
    /// <param name="destination">目标缓冲区</param>
    /// <param name="written">成功时返回写入的字节数</param>
    /// <param name="quality">编码质量</param>
    /// <returns>缓冲区足够时返回 true；不足时返回 false</returns>
    public static Boolean TryEncode(this IImageEncoder encoder, ImageFrame frame, Span<Byte> destination, out Int32 written, Int32 quality = -1)
    {
        if (encoder == null) throw new ArgumentNullException(nameof(encoder));

        written = 0;
        using var buffer = new CodecBufferWriter(Math.Max(1024, destination.Length / 2));
        encoder.Encode(frame, buffer, quality < 0 ? null : new ImageEncodeOptions { Quality = quality });
        if (buffer.Length > destination.Length) return false;

        buffer.WrittenSpan.CopyTo(destination);
        written = buffer.Length;
        return true;
    }
    #endregion

    #region 多帧
    /// <summary>写入一帧</summary>
    /// <param name="writer">帧写入器</param>
    /// <param name="frame">图像帧</param>
    /// <param name="options">帧选项</param>
    public static void WriteFrame(this IImageFrameWriter writer, ImageFrame frame, ImageFrameEncodeOptions options = null)
    {
        if (writer == null) throw new ArgumentNullException(nameof(writer));
        if (frame == null) throw new ArgumentNullException(nameof(frame));

        writer.BeginFrame(frame.Width, frame.Height, frame.Format, options);
        writer.WriteRows(frame.GetPixelSpan(), frame.Height, frame.Stride);
        writer.CommitFrame();
    }

    /// <summary>把多帧编码为字节数组</summary>
    /// <param name="encoder">多帧编码器</param>
    /// <param name="frames">帧列表</param>
    /// <param name="options">编码选项</param>
    /// <returns>编码后的字节数组</returns>
    public static Byte[] EncodeFrames(this IImageFrameEncoder encoder, IReadOnlyList<ImageFrame> frames, ImageEncodeOptions options = null)
    {
        if (encoder == null) throw new ArgumentNullException(nameof(encoder));
        if (frames == null) throw new ArgumentNullException(nameof(frames));

        using var buffer = new CodecBufferWriter();
        using var writer = encoder.CreateWriter(buffer, options);
        foreach (var frame in frames)
        {
            writer.WriteFrame(frame);
        }

        writer.Commit();

        return buffer.ToArray();
    }
    #endregion
}

/// <summary>把目标流适配为 <see cref="IBufferWriter{Byte}"/>，写入时直接落到流</summary>
internal sealed class StreamBufferWriter : IBufferWriter<Byte>, IDisposable
{
    private readonly Stream _stream;
    private Byte[] _buffer;
    private Int32 _committed;

    public StreamBufferWriter(Stream stream, Int32 bufferSize = 65536)
    {
        _stream = stream ?? throw new ArgumentNullException(nameof(stream));
        _buffer = ArrayPool<Byte>.Shared.Rent(Math.Max(1024, bufferSize));
    }

    public void Advance(Int32 count)
    {
        if (count < 0) throw new ArgumentOutOfRangeException(nameof(count), count, "Count must not be negative");
        if (_committed + count > _buffer.Length) throw new ArgumentOutOfRangeException(nameof(count), count, "Advance exceeds the writable buffer");

        _committed += count;
    }

    public Memory<Byte> GetMemory(Int32 sizeHint = 0)
    {
        Ensure(sizeHint);

        return new Memory<Byte>(_buffer, _committed, _buffer.Length - _committed);
    }

    public Span<Byte> GetSpan(Int32 sizeHint = 0)
    {
        Ensure(sizeHint);

        return new Span<Byte>(_buffer, _committed, _buffer.Length - _committed);
    }

    /// <summary>把已确认的数据写入目标流</summary>
    public void Flush()
    {
        if (_committed == 0) return;

        _stream.Write(_buffer, 0, _committed);
        _committed = 0;
    }

    public void Dispose()
    {
        try
        {
            Flush();
        }
        finally
        {
            var buffer = _buffer;
            if (buffer != null)
            {
                _buffer = null;
                ArrayPool<Byte>.Shared.Return(buffer);
            }
        }
    }

    private void Ensure(Int32 size)
    {
        if (size <= 0) return;

        if (_committed > 0) Flush();
        if (_buffer.Length >= size) return;

        var buffer = ArrayPool<Byte>.Shared.Rent(size);
        ArrayPool<Byte>.Shared.Return(_buffer);
        _buffer = buffer;
    }
}
