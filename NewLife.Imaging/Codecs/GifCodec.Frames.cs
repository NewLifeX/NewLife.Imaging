using System.Buffers;

using NewLife.Imaging.Codecs.Gif;
using NewLife.Imaging.Processing;

namespace NewLife.Imaging.Codecs;

/// <summary>GIF 多帧读写</summary>
public sealed partial class GifCodec : IImageFrameDecoder, IImageFrameEncoder
{
    #region 多帧解码
    /// <summary>打开内存多帧读取器</summary>
    /// <param name="data">GIF 数据</param>
    /// <param name="options">解码选项</param>
    /// <returns>多帧读取器</returns>
    public IImageFrameReader OpenFrames(ReadOnlyMemory<Byte> data, ImageDecodeOptions options = null) => new GifFrameReader(data, options);

    /// <summary>从流异步读取多帧并返回内存读取器</summary>
    /// <param name="stream">GIF 流</param>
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
    /// <summary>创建内存多帧写入器</summary>
    /// <param name="writer">目标写入器</param>
    /// <param name="options">编码选项</param>
    /// <returns>多帧写入器</returns>
    public IImageFrameWriter CreateWriter(IBufferWriter<Byte> writer, ImageEncodeOptions options = null) => new GifFrameWriter(this, writer, options);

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
            foreach (var frame in frames) writer.WriteFrame(frame);
            writer.Commit();
        }

        var data = buffer.ToArray();
        await stream.WriteAsync(data, 0, data.Length, cancellationToken).ConfigureAwait(false);
        await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
    }
    #endregion

    #region 读取器
    private sealed class GifFrameReader : IImageFrameReader
    {
        private readonly List<ImageFrame> _frames;
        private readonly Int32[] _delays;
        private Int32 _row;

        public GifFrameReader(ReadOnlyMemory<Byte> data, ImageDecodeOptions options)
        {
            _frames = GifDecoder.DecodeFrames(data);
            if (_frames.Count == 0) throw new InvalidDataException("The GIF contains no frames.");

            if (GifDecoder.TryReadMetadata(data.Span, out var metadata))
            {
                _delays = metadata.FrameDelays;
                LoopCount = metadata.LoopCount;
            }
            else
            {
                _delays = [];
            }

            var frame = _frames[0];
            Info = GifDecoder.TryReadInfo(data.Span, out var fileInfo)
                ? fileInfo
                : new ImageFileInfo(frame.Width, frame.Height, "GIF", _frames.Count);

            if (options != null && options.MaxFrames > 0 && _frames.Count > options.MaxFrames) _frames.RemoveRange(options.MaxFrames, _frames.Count - options.MaxFrames);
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
            var canCopy = Math.Min(count, destination.Length / rowBytes);
            if (canCopy <= 0) return 0;

            for (var i = 0; i < canCopy; i++)
            {
                frame.GetRowSpan(_row + i).CopyTo(destination.Slice(i * rowBytes, rowBytes));
            }

            _row += canCopy;

            return canCopy;
        }

        public void Dispose() => _frames.Clear();

        private ImageFrame GetFrame(Int32 index)
        {
            if (index < 0 || index >= _frames.Count) throw new ArgumentOutOfRangeException(nameof(index), index, "Frame index is out of range");

            return _frames[index];
        }
    }
    #endregion

    #region 写入器
    private sealed class GifFrameWriter : IImageFrameWriter
    {
        private readonly GifCodec _codec;
        private readonly IBufferWriter<Byte> _writer;
        private readonly ImageEncodeOptions _options;
        private readonly List<ImageFrame> _frames = [];
        private readonly List<Int32> _delays = [];
        private readonly List<GifDisposalMethod> _disposals = [];
        private readonly List<(Int32 X, Int32 Y)> _offsets = [];
        private ImageFrame _current;
        private Int32 _row;
        private Int32 _delay;
        private Int32 _x;
        private Int32 _y;
        private GifDisposalMethod _disposal;
        private Boolean _committed;

        public GifFrameWriter(GifCodec codec, IBufferWriter<Byte> writer, ImageEncodeOptions options)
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
            _delay = options?.Duration is { } duration ? (Int32)Math.Max(0, duration.TotalMilliseconds) : 100;
            _disposal = options?.Disposal ?? GifDisposalMethod.Keep;
            _x = options?.X ?? 0;
            _y = options?.Y ?? 0;
        }

        public void WriteRows(ReadOnlySpan<Byte> rows, Int32 rowCount, Int32 stride = 0)
        {
            if (_current == null) throw new InvalidOperationException("BeginFrame must be called before WriteRows.");
            if (rowCount < 0) throw new ArgumentOutOfRangeException(nameof(rowCount), rowCount, "Row count must not be negative");

            var frame = _current;
            var rowBytes = frame.Width * frame.Format.GetBytesPerPixel();
            var sourceStride = stride <= 0 ? rowBytes : stride;
            var count = Math.Min(rowCount, frame.Height - _row);
            if (rows.Length < count * sourceStride) throw new ArgumentException("Rows buffer is too small", nameof(rows));

            for (var i = 0; i < count; i++)
            {
                rows.Slice(i * sourceStride, rowBytes).CopyTo(frame.GetRowSpan(_row + i));
            }

            _row += count;
        }

        public void CommitFrame()
        {
            if (_current == null) throw new InvalidOperationException("BeginFrame must be called before CommitFrame.");
            if (_row != _current.Height) throw new InvalidOperationException("The current frame does not contain all rows.");

            _frames.Add(_current);
            _delays.Add(_delay);
            _disposals.Add(_disposal);
            _offsets.Add((_x, _y));
            _current = null;
            _row = 0;
            _x = 0;
            _y = 0;
        }

        public void Commit()
        {
            if (_committed) return;
            if (_current != null) CommitFrame();
            if (_frames.Count == 0) throw new InvalidOperationException("At least one frame is required.");

            var loopCount = _options is GifEncodeOptions gif ? gif.LoopCount : 0;
            var maxColors = GetMaxColors(_options);
            GifEncoder.EncodeAnimation(_frames, _delays, loopCount, _writer, _options is GifEncodeOptions animated && animated.Interlaced, maxColors, _options is GifEncodeOptions { Dither: true }, _disposals, _offsets, _options is not GifEncodeOptions gifOptions || gifOptions.Transparent);
            _committed = true;
        }

        public void Dispose()
        {
            _frames.Clear();
            _delays.Clear();
            _disposals.Clear();
            _offsets.Clear();
            _current = null;
        }
    }
    #endregion
}
