using System.Buffers;

using NewLife.Imaging.Codecs.Tiff;
using NewLife.Imaging.Processing;

namespace NewLife.Imaging.Codecs;

/// <summary>TIFF 多页读写</summary>
public sealed partial class TiffCodec : IImageFrameDecoder, IImageFrameEncoder
{
    #region 多帧解码
    /// <summary>打开内存多页读取器</summary>
    /// <param name="data">TIFF 数据</param>
    /// <param name="options">解码选项</param>
    /// <returns>多页读取器</returns>
    public IImageFrameReader OpenFrames(ReadOnlyMemory<Byte> data, ImageDecodeOptions options = null) => new TiffFrameReader(data, options);

    /// <summary>从流异步读取多页</summary>
    /// <param name="stream">TIFF 流</param>
    /// <param name="options">解码选项</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>多页读取器</returns>
    public async Task<IImageFrameReader> OpenFramesAsync(Stream stream, ImageDecodeOptions options = null, CancellationToken cancellationToken = default)
    {
        var data = await ImageDecoder.ReadAllAsync(stream, cancellationToken).ConfigureAwait(false);

        return OpenFrames(data, options);
    }
    #endregion

    #region 多帧编码
    /// <summary>创建多页写入器</summary>
    /// <param name="writer">目标写入器</param>
    /// <param name="options">编码选项</param>
    /// <returns>多页写入器</returns>
    public IImageFrameWriter CreateWriter(IBufferWriter<Byte> writer, ImageEncodeOptions options = null) => new TiffFrameWriter(writer, options);

    /// <summary>将多页异步写入流</summary>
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
    private sealed class TiffFrameReader : IImageFrameReader
    {
        private readonly List<ImageFrame> _frames;
        private Int32 _row;

        public TiffFrameReader(ReadOnlyMemory<Byte> data, ImageDecodeOptions options)
        {
            _frames = TiffDecoder.DecodeFrames(data);
            if (_frames.Count == 0) throw new InvalidDataException("The TIFF contains no pages.");

            var frame = _frames[0];
            Info = TiffDecoder.TryReadInfo(data.Span, out var info)
                ? info
                : new ImageFileInfo(frame.Width, frame.Height, "TIFF", _frames.Count);

            if (options != null && options.MaxFrames > 0 && _frames.Count > options.MaxFrames) _frames.RemoveRange(options.MaxFrames, _frames.Count - options.MaxFrames);
        }

        public ImageFileInfo Info { get; }

        public Int32 FrameCount => _frames.Count;

        public Int32? LoopCount => null;

        public ImageFrameInfo GetFrameInfo(Int32 index)
        {
            var frame = GetFrame(index);

            return new ImageFrameInfo(frame.Width, frame.Height, frame.Format);
        }

        public ImageFrame DecodeFrame(Int32 index, ImageDecodeOptions options = null)
        {
            var frame = GetFrame(index);
            if (options?.MaxPixels > 0 && (Int64)frame.Width * frame.Height > options.MaxPixels) throw new InvalidDataException($"Image exceeds MaxPixels ({options.MaxPixels}).");
            if (options?.Format != null && options.Format != frame.Format) return ImageProcessor.Convert(frame, options.Format);

            return frame;
        }

        public Int32 ReadRows(Span<Byte> destination, Int32 rowCount)
        {
            if (destination.IsEmpty || rowCount <= 0) return 0;

            var frame = _frames[0];
            if (_row >= frame.Height) return 0;

            var rowBytes = frame.Width * frame.Format.GetBytesPerPixel();
            var count = Math.Min(rowCount, Math.Min(frame.Height - _row, destination.Length / rowBytes));
            if (count <= 0) return 0;

            for (var i = 0; i < count; i++) frame.GetRowSpan(_row + i).CopyTo(destination.Slice(i * rowBytes, rowBytes));

            _row += count;
            return count;
        }

        public void Dispose() => _frames.Clear();

        private ImageFrame GetFrame(Int32 index)
        {
            if (index < 0 || index >= _frames.Count) throw new ArgumentOutOfRangeException(nameof(index), index, "Page index is out of range");

            return _frames[index];
        }
    }
    #endregion

    #region 写入器
    private sealed class TiffFrameWriter : IImageFrameWriter
    {
        private readonly IBufferWriter<Byte> _writer;
        private readonly TiffEncodeOptions _options;
        private readonly List<ImageFrame> _frames = [];
        private ImageFrame _current;
        private Int32 _row;
        private Boolean _committed;

        public TiffFrameWriter(IBufferWriter<Byte> writer, ImageEncodeOptions options)
        {
            // 同单帧编码：通用选项里的元数据/质量也要保留
            _options = options as TiffEncodeOptions;
            if (_options == null && options != null)
            {
                _options = new TiffEncodeOptions
                {
                    Quality = options.Quality,
                    Metadata = options.Metadata,
                    PreserveMetadata = options.PreserveMetadata,
                };
            }
            _writer = writer ?? throw new ArgumentNullException(nameof(writer));
        }

        public Boolean IsStreaming => false;

        public Int32 MaxFrames => Int32.MaxValue;

        public void BeginFrame(Int32 width, Int32 height, PixelFormat format, ImageFrameEncodeOptions options = null)
        {
            if (_current != null) throw new InvalidOperationException("The previous page has not been committed.");
            if (_committed) throw new InvalidOperationException("The writer has already been committed.");

            _current = new ImageFrame(width, height, format);
            _row = 0;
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

            for (var i = 0; i < count; i++) rows.Slice(i * sourceStride, rowBytes).CopyTo(frame.GetRowSpan(_row + i));

            _row += count;
        }

        public void CommitFrame()
        {
            if (_current == null) throw new InvalidOperationException("BeginFrame must be called before CommitFrame.");
            if (_row != _current.Height) throw new InvalidOperationException("The current page does not contain all rows.");

            _frames.Add(_current);
            _current = null;
            _row = 0;
        }

        public void Commit()
        {
            if (_committed) return;
            if (_current != null) CommitFrame();
            if (_frames.Count == 0) throw new InvalidOperationException("At least one page is required.");

            TiffEncoder.Encode(_frames, _writer, _options);
            _committed = true;
        }

        public void Dispose()
        {
            _frames.Clear();
            _current = null;
        }

        private static void WriteTag(Stream stream, Int32 tag, Int32 type, Int32 count, Int32 value)
        {
            WriteUInt16(stream, tag);
            WriteUInt16(stream, type);
            WriteUInt32(stream, count);
            WriteUInt32(stream, value);
        }

        private static void WriteUInt16(Stream stream, Int32 value)
        {
            stream.WriteByte((Byte)value);
            stream.WriteByte((Byte)(value >> 8));
        }

        private static void WriteUInt32(Stream stream, Int32 value)
        {
            stream.WriteByte((Byte)value);
            stream.WriteByte((Byte)(value >> 8));
            stream.WriteByte((Byte)(value >> 16));
            stream.WriteByte((Byte)(value >> 24));
        }
    }
    #endregion
}
