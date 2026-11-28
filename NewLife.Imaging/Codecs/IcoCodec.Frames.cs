using System.Buffers;

using NewLife.Imaging.Codecs.Ico;
using NewLife.Imaging.Codecs.Png;
using NewLife.Imaging.Processing;

namespace NewLife.Imaging.Codecs;

/// <summary>ICO/CUR 多尺寸条目读写</summary>
public sealed partial class IcoCodec : IImageFrameDecoder, IImageFrameEncoder
{
    #region 多帧解码
    /// <summary>打开内存多条目读取器</summary>
    /// <param name="data">ICO/CUR 数据</param>
    /// <param name="options">解码选项</param>
    /// <returns>多条目读取器</returns>
    public IImageFrameReader OpenFrames(ReadOnlyMemory<Byte> data, ImageDecodeOptions options = null) => new IcoFrameReader(data, options);

    /// <summary>从流异步读取多条目</summary>
    /// <param name="stream">ICO/CUR 流</param>
    /// <param name="options">解码选项</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>多条目读取器</returns>
    public async Task<IImageFrameReader> OpenFramesAsync(Stream stream, ImageDecodeOptions options = null, CancellationToken cancellationToken = default)
    {
        var data = await ImageDecoder.ReadAllAsync(stream, cancellationToken).ConfigureAwait(false);

        return OpenFrames(data, options);
    }
    #endregion

    #region 多帧编码
    /// <summary>创建多条目写入器</summary>
    /// <param name="writer">目标写入器</param>
    /// <param name="options">编码选项</param>
    /// <returns>多条目写入器</returns>
    public IImageFrameWriter CreateWriter(IBufferWriter<Byte> writer, ImageEncodeOptions options = null) => new IcoFrameWriter(this, writer, options);

    /// <summary>将多条目异步写入流</summary>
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
    private sealed class IcoFrameReader : IImageFrameReader
    {
        private readonly List<ImageFrame> _frames;
        private Int32 _row;

        public IcoFrameReader(ReadOnlyMemory<Byte> data, ImageDecodeOptions options)
        {
            _frames = IcoDecoder.DecodeFrames(data);
            if (_frames.Count == 0) throw new InvalidDataException("The ICO contains no entries.");

            var frame = _frames[0];
            Info = IcoDecoder.TryReadInfo(data.Span, out var info)
                ? info
                : new ImageFileInfo(frame.Width, frame.Height, "ICO", _frames.Count);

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
            if (index < 0 || index >= _frames.Count) throw new ArgumentOutOfRangeException(nameof(index), index, "Entry index is out of range");

            return _frames[index];
        }
    }
    #endregion

    #region 写入器
    private sealed class IcoFrameWriter : IImageFrameWriter
    {
        private readonly IBufferWriter<Byte> _writer;
        private readonly List<ImageFrame> _frames = [];
        private ImageFrame _current;
        private Int32 _row;
        private Boolean _committed;

        public IcoFrameWriter(IcoCodec codec, IBufferWriter<Byte> writer, ImageEncodeOptions options)
        {
            _ = codec;
            _ = options;
            _writer = writer ?? throw new ArgumentNullException(nameof(writer));
        }

        public Boolean IsStreaming => false;

        public Int32 MaxFrames => 256;

        public void BeginFrame(Int32 width, Int32 height, PixelFormat format, ImageFrameEncodeOptions options = null)
        {
            if (_current != null) throw new InvalidOperationException("The previous entry has not been committed.");
            if (_committed) throw new InvalidOperationException("The writer has already been committed.");
            if (width <= 0 || width > 256 || height <= 0 || height > 256) throw new ArgumentOutOfRangeException(nameof(width), "ICO entries cannot exceed 256x256");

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
            if (_row != _current.Height) throw new InvalidOperationException("The current entry does not contain all rows.");
            if (_frames.Count >= MaxFrames) throw new InvalidOperationException($"ICO cannot contain more than {MaxFrames} entries.");

            _frames.Add(_current);
            _current = null;
            _row = 0;
        }

        public void Commit()
        {
            if (_committed) return;
            if (_current != null) CommitFrame();
            if (_frames.Count == 0) throw new InvalidOperationException("At least one entry is required.");

            var images = new Byte[_frames.Count][];
            for (var i = 0; i < _frames.Count; i++)
            {
                images[i] = PngEncoder.Encode(_frames[i]);
            }

            var header = new Byte[6 + _frames.Count * 16];
            header[2] = 1;
            WriteLE16(header, 4, _frames.Count);

            var offset = header.Length;
            for (var i = 0; i < _frames.Count; i++)
            {
                var frame = _frames[i];
                var entry = 6 + i * 16;
                header[entry] = (Byte)(frame.Width == 256 ? 0 : frame.Width);
                header[entry + 1] = (Byte)(frame.Height == 256 ? 0 : frame.Height);
                header[entry + 6] = 1;
                header[entry + 8] = (Byte)images[i].Length;
                header[entry + 9] = (Byte)(images[i].Length >> 8);
                header[entry + 10] = (Byte)(images[i].Length >> 16);
                header[entry + 11] = (Byte)(images[i].Length >> 24);
                WriteLE32(header, entry + 12, offset);
                offset += images[i].Length;
            }

            _writer.WriteBytes(header);
            foreach (var image in images) _writer.WriteBytes(image);
            _committed = true;
        }

        public void Dispose()
        {
            _frames.Clear();
            _current = null;
        }

        private static void WriteLE16(Byte[] data, Int32 offset, Int32 value)
        {
            data[offset] = (Byte)value;
            data[offset + 1] = (Byte)(value >> 8);
        }

        private static void WriteLE32(Byte[] data, Int32 offset, Int32 value)
        {
            data[offset] = (Byte)value;
            data[offset + 1] = (Byte)(value >> 8);
            data[offset + 2] = (Byte)(value >> 16);
            data[offset + 3] = (Byte)(value >> 24);
        }
    }
    #endregion
}
