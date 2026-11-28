using System.Buffers;

using NewLife.Imaging.Codecs.WebP;
using NewLife.Imaging.Processing;

namespace NewLife.Imaging.Codecs;

/// <summary>WebP 多帧读写</summary>
public sealed partial class WebPCodec
{
    #region 多帧解码
    /// <summary>打开 WebP 多帧读取器</summary>
    /// <param name="data">WebP 数据</param>
    /// <param name="options">解码选项</param>
    /// <returns>多帧读取器</returns>
    public IImageFrameReader OpenFrames(ReadOnlyMemory<Byte> data, ImageDecodeOptions options = null) => new WebPFrameReader(data, options);

    /// <summary>从流异步读取多帧并返回内存读取器</summary>
    /// <param name="stream">WebP 流</param>
    /// <param name="options">解码选项</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>多帧读取器</returns>
    public async Task<IImageFrameReader> OpenFramesAsync(Stream stream, ImageDecodeOptions options = null, CancellationToken cancellationToken = default)
    {
        var data = await ImageDecoder.ReadAllAsync(stream, cancellationToken).ConfigureAwait(false);

        return OpenFrames(data, options);
    }
    #endregion

    #region 多帧编码
    /// <summary>创建 WebP 多帧写入器</summary>
    /// <param name="writer">目标写入器</param>
    /// <param name="options">编码选项</param>
    /// <returns>多帧写入器</returns>
    public IImageFrameWriter CreateWriter(IBufferWriter<Byte> writer, ImageEncodeOptions options = null)
    {
        // 与单帧编码一致：显式要求有损直接报错
        if (options is WebpEncodeOptions { Lossless: false })
            throw new NotSupportedException("Lossy WebP encoding is not supported yet; use Lossless = true.");

        return new WebPFrameWriter(this, writer, options);
    }

    /// <summary>将多帧异步写入流</summary>
    /// <param name="frames">帧列表</param>
    /// <param name="stream">目标流</param>
    /// <param name="options">编码选项</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>异步任务</returns>
    public async Task EncodeFramesAsync(IReadOnlyList<ImageFrame> frames, Stream stream, ImageEncodeOptions options = null, CancellationToken cancellationToken = default)
    {
        if (frames == null) throw new ArgumentNullException(nameof(frames));
        if (stream == null) throw new ArgumentNullException(nameof(stream));

        using var buffer = new CodecBufferWriter();
        using (var writer = CreateWriter(buffer, options))
        {
            foreach (var frame in frames)
            {
                writer.BeginFrame(frame.Width, frame.Height, frame.Format);
                writer.WriteRows(frame.GetPixelSpan(), frame.Height, frame.Stride);
                writer.CommitFrame();
            }
            writer.Commit();
        }

        var data = buffer.ToArray();
        await stream.WriteAsync(data, 0, data.Length, cancellationToken).ConfigureAwait(false);
        await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
    }
    #endregion

    #region 读取器
    private sealed class WebPFrameReader : IImageFrameReader
    {
        private readonly List<ImageFrame> _frames;
        private readonly Int32[] _delays;
        private Int32 _row;

        public WebPFrameReader(ReadOnlyMemory<Byte> data, ImageDecodeOptions options)
        {
            if (WebPDecoder.IsAnimation(data.Span))
            {
                var animation = WebPAnimation.Decode(data);
                _frames = animation.Frames;
                _delays = [.. animation.Delays];
                LoopCount = animation.LoopCount;
            }
            else
            {
                _frames = [WebPDecoder.Decode(data)];
                _delays = [];
                LoopCount = null;
            }

            var frame = _frames[0];
            var isAnimation = WebPDecoder.IsAnimation(data.Span);
            var read = isAnimation ? WebPAnimation.TryReadInfo(data.Span, out var fileInfo) : WebPDecoder.TryReadInfo(data.Span, out fileInfo);
            Info = read ? fileInfo : new ImageFileInfo(frame.Width, frame.Height, "WEBP", _frames.Count);

            if (options != null && options.MaxFrames > 0 && _frames.Count > options.MaxFrames)
            {
                _frames.RemoveRange(options.MaxFrames, _frames.Count - options.MaxFrames);
                if (_delays.Length > options.MaxFrames) Array.Resize(ref _delays, options.MaxFrames);
            }
        }

        public ImageFileInfo Info { get; }

        public Int32 FrameCount => _frames.Count;

        public Int32? LoopCount { get; }

        public ImageFrameInfo GetFrameInfo(Int32 index)
        {
            var frame = GetFrame(index);
            var duration = index < _delays.Length ? TimeSpan.FromMilliseconds(_delays[index]) : (TimeSpan?)null;

            return new ImageFrameInfo(frame.Width, frame.Height, frame.Format, duration);
        }

        public ImageFrame DecodeFrame(Int32 index, ImageDecodeOptions options = null)
        {
            var frame = GetFrame(index);
            if (options?.Format != null && options.Format != frame.Format) return ImageProcessor.Convert(frame, options.Format);

            return frame;
        }

        public Int32 ReadRows(Span<Byte> destination, Int32 rowCount)
        {
            if (destination.IsEmpty || rowCount <= 0) return 0;

            var frame = _frames[0];
            if (_row >= frame.Height) return 0;

            var count = Math.Min(rowCount, frame.Height - _row);
            var rowBytes = frame.Width * frame.Format.GetBytesPerPixel();
            if (destination.Length < count * rowBytes) throw new ArgumentException("Destination is too small.", nameof(destination));

            for (var i = 0; i < count; i++)
            {
                frame.GetRowSpan(_row + i).CopyTo(destination.Slice(i * rowBytes, rowBytes));
            }

            _row += count;
            return count;
        }

        public void Dispose() { }

        private ImageFrame GetFrame(Int32 index)
        {
            if (index < 0 || index >= _frames.Count) throw new ArgumentOutOfRangeException(nameof(index), index, "Frame index is out of range");

            return _frames[index];
        }
    }
    #endregion

    #region 写入器
    private sealed class WebPFrameWriter : IImageFrameWriter
    {
        private readonly WebPCodec _codec;
        private readonly IBufferWriter<Byte> _writer;
        private readonly ImageEncodeOptions _options;
        private readonly List<ImageFrame> _frames = [];
        private readonly List<Int32> _delays = [];
        private readonly List<ImageFrameEncodeOptions> _frameOptions = [];
        private ImageFrameEncodeOptions _frameOption;
        private ImageFrame _current;
        private Int32 _row;
        private Int32 _delay;
        private Boolean _committed;

        public WebPFrameWriter(WebPCodec codec, IBufferWriter<Byte> writer, ImageEncodeOptions options)
        {
            _codec = codec ?? throw new ArgumentNullException(nameof(codec));
            _writer = writer ?? throw new ArgumentNullException(nameof(writer));
            _options = options;
        }

        public Boolean IsStreaming => false;

        public Int32 MaxFrames => Int32.MaxValue;

        public void BeginFrame(Int32 width, Int32 height, PixelFormat format, ImageFrameEncodeOptions options = null)
        {
            if (_current != null) throw new InvalidOperationException("The previous frame has not been committed.");
            if (_committed) throw new InvalidOperationException("The writer has already been committed.");

            _current = new ImageFrame(width, height, format);
            _row = 0;
            _frameOption = options;
            _delay = options?.Duration is { } duration ? (Int32)Math.Max(0, duration.TotalMilliseconds) : 100;
        }

        public void WriteRows(ReadOnlySpan<Byte> rows, Int32 rowCount, Int32 stride = 0)
        {
            if (_current == null) throw new InvalidOperationException("BeginFrame must be called before WriteRows.");

            var frame = _current;
            var rowBytes = frame.Width * frame.Format.GetBytesPerPixel();
            var sourceStride = stride <= 0 ? rowBytes : stride;
            var count = Math.Min(rowCount, frame.Height - _row);
            if (rows.Length < count * sourceStride) throw new ArgumentException("Rows buffer is too small", nameof(rows));

            for (var i = 0; i < count; i++) rows.Slice(i * sourceStride, rowBytes).CopyTo(frame.GetRowSpan(_row + i));

            _row += count;
        }

        public void CommitFrame()
        {
            if (_current == null) throw new InvalidOperationException("BeginFrame must be called before CommitFrame.");
            if (_row != _current.Height) throw new InvalidOperationException("The current frame does not contain all rows.");

            _frames.Add(_current);
            _delays.Add(_delay);
            _frameOptions.Add(_frameOption);
            _current = null;
            _frameOption = null;
            _row = 0;
        }

        public void Commit()
        {
            if (_committed) return;
            if (_current != null) CommitFrame();
            if (_frames.Count == 0) throw new InvalidOperationException("At least one frame is required.");

            var loopCount = _options is WebpEncodeOptions webp ? webp.LoopCount : 0;
            WebPAnimation.Encode(_codec, _frames, _delays, loopCount, _writer, _frameOptions, ImageEncoder.ApplyPreservePolicy(_options?.Metadata, _options));
            _committed = true;
        }

        public void Dispose()
        {
            _frames.Clear();
            _delays.Clear();
            _frameOptions.Clear();
            _current = null;
            _frameOption = null;
        }
    }
    #endregion
}
