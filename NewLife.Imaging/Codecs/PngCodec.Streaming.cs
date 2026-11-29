using System.Buffers;
using System.IO;
using System.IO.Compression;

using NewLife.Imaging.Codecs.Png;

namespace NewLife.Imaging.Codecs;

/// <summary>PNG 逐行流式编码</summary>
public sealed partial class PngCodec : IImageStreamingEncoder
{
    #region 流式编码
    /// <summary>创建 PNG 逐行流式写入器</summary>
    /// <param name="writer">目标写入器</param>
    /// <param name="options">编码选项</param>
    /// <returns>逐行流式写入器</returns>
    /// <remarks>
    /// 与 <see cref="CreateWriter"/> 的 APNG 缓冲写入器不同，本方法在 <see cref="IImageFrameWriter.WriteRows"/> 返回前
    /// 就把压缩后的 IDAT 块写入目标缓冲，内存只保留一个 Deflate 缓冲与一行像素；只支持单帧、无隔行的 8/16 位基础格式。
    /// </remarks>
    public IImageFrameWriter CreateStreamingWriter(IBufferWriter<Byte> writer, ImageEncodeOptions options = null)
        => new PngStreamWriter(writer, options as PngEncodeOptions);
    #endregion

    #region 写入器
    private sealed class PngStreamWriter : IImageFrameWriter
    {
        private readonly IBufferWriter<Byte> _writer;
        private readonly PngEncodeOptions _options;
        private IdatChunkWriter _idat;
        private DeflateStream _deflate;
        private Int32 _width;
        private Int32 _height;
        private Int32 _row;
        private Int32 _bitDepth;
        private Int32 _colorType;
        private PixelFormat _format;
        private Byte[] _rowBuffer;
        private UInt32 _adler = 1;
        private Boolean _started;
        private Boolean _committed;

        public PngStreamWriter(IBufferWriter<Byte> writer, PngEncodeOptions options)
        {
            _writer = writer ?? throw new ArgumentNullException(nameof(writer));
            _options = options ?? new PngEncodeOptions();
        }

        public Boolean IsStreaming => true;

        public Int32 MaxFrames => 1;

        public void BeginFrame(Int32 width, Int32 height, PixelFormat format, ImageFrameEncodeOptions options = null)
        {
            if (_started) throw new InvalidOperationException("The streaming PNG writer supports a single frame.");
            if (width <= 0) throw new ArgumentOutOfRangeException(nameof(width), width, "Width must be positive");
            if (height <= 0) throw new ArgumentOutOfRangeException(nameof(height), height, "Height must be positive");

            (_bitDepth, _colorType) = GetColorType(format);
            _width = width;
            _height = height;
            _format = format;
            _row = 0;
            _adler = 1;
            _started = true;

            var signature = PngShared.Signature;
            var header = _writer.GetSpan(signature.Length);
            signature.CopyTo(header);
            _writer.Advance(signature.Length);

            var ihdr = new Byte[13];
            WriteBE32(ihdr, 0, (UInt32)width);
            WriteBE32(ihdr, 4, (UInt32)height);
            ihdr[8] = (Byte)_bitDepth;
            ihdr[9] = (Byte)_colorType;
            ihdr[10] = 0;
            ihdr[11] = 0;
            ihdr[12] = 0;
            PngShared.WriteChunk(_writer, PngShared.IhdrType, ihdr);

            _idat = new IdatChunkWriter(_writer);
            _idat.WriteByte(0x78);
            _idat.WriteByte(0x9C);
            _deflate = new DeflateStream(_idat, GetCompressionLevel(_options.CompressionLevel), leaveOpen: true);
            _rowBuffer = new Byte[width * format.GetBytesPerPixel()];
        }

        public void WriteRows(ReadOnlySpan<Byte> rows, Int32 rowCount, Int32 stride = 0)
        {
            if (!_started || _committed) throw new InvalidOperationException("BeginFrame must be called before WriteRows.");
            if (_deflate == null) throw new InvalidOperationException("The current frame has already been committed.");

            var rowBytes = _width * _format.GetBytesPerPixel();
            var sourceStride = stride <= 0 ? rowBytes : stride;
            var count = Math.Min(rowCount, _height - _row);
            if (count < 0) count = 0;
            if (rows.Length < count * sourceStride) throw new ArgumentException("Rows buffer is too small", nameof(rows));

            for (var i = 0; i < count; i++)
            {
                var source = rows.Slice(i * sourceStride, rowBytes);
                UpdateAdlerByte(0);
                _deflate.WriteByte(0);
                if (_bitDepth == 16)
                    Swap16(source, _rowBuffer);
                else if (_format is PixelFormat.Bgra32 or PixelFormat.Bgr24)
                    SwapChannels(source, _rowBuffer, _format);
                else
                    source.CopyTo(_rowBuffer);

                UpdateAdler(_rowBuffer);
                _deflate.Write(_rowBuffer, 0, _rowBuffer.Length);
            }

            _row += count;
            _deflate.Flush();
            _idat.Flush();
        }

        public void CommitFrame()
        {
            if (!_started) throw new InvalidOperationException("BeginFrame must be called before CommitFrame.");
            if (_committed) return;
            if (_row != _height) throw new InvalidOperationException("The current frame does not contain all rows.");

            _deflate.Dispose();
            _deflate = null;

            var adler = new Byte[4];
            WriteBE32(adler, 0, _adler);
            _idat.Write(adler, 0, adler.Length);
            _idat.Flush();
            _idat.Dispose();
            _idat = null;

            PngShared.WriteChunk(_writer, PngShared.IendType, []);
            _committed = true;
        }

        public void Commit()
        {
            if (_committed) return;

            CommitFrame();
        }

        public void Dispose()
        {
            _deflate?.Dispose();
            _deflate = null;
            _idat?.Dispose();
            _idat = null;
            _rowBuffer = null;
        }

        private static (Int32 BitDepth, Int32 ColorType) GetColorType(PixelFormat format) => format switch
        {
            PixelFormat.Gray8 => (8, 0),
            PixelFormat.Gray16 => (16, 0),
            PixelFormat.Rgb24 or PixelFormat.Bgr24 => (8, 2),
            PixelFormat.Rgb48 => (16, 2),
            PixelFormat.Rgba32 or PixelFormat.Bgra32 => (8, 6),
            PixelFormat.Rgba64 => (16, 6),
            _ => throw new NotSupportedException($"Streaming PNG encoding does not support {format}."),
        };

        private static CompressionLevel GetCompressionLevel(Int32 level) => level switch
        {
            <= 0 => CompressionLevel.NoCompression,
            <= 3 => CompressionLevel.Fastest,
            _ => CompressionLevel.Optimal,
        };

        private static void Swap16(ReadOnlySpan<Byte> source, Span<Byte> destination)
        {
            for (var i = 0; i < destination.Length; i += 2)
            {
                destination[i] = source[i + 1];
                destination[i + 1] = source[i];
            }
        }

        private static void SwapChannels(ReadOnlySpan<Byte> source, Span<Byte> destination, PixelFormat format)
        {
            var channels = format == PixelFormat.Bgra32 ? 4 : 3;
            for (var i = 0; i < destination.Length; i += channels)
            {
                destination[i] = source[i + 2];
                destination[i + 1] = source[i + 1];
                destination[i + 2] = source[i];
                if (channels == 4) destination[i + 3] = source[i + 3];
            }
        }

        private void UpdateAdler(ReadOnlySpan<Byte> data)
        {
            var s1 = (UInt32)(_adler & 0xFFFF);
            var s2 = _adler >> 16;
            foreach (var item in data)
            {
                s1 += item;
                if (s1 >= 65521) s1 -= 65521;
                s2 += s1;
                if (s2 >= 65521) s2 %= 65521;
            }

            _adler = s2 << 16 | s1;
        }

        private void UpdateAdlerByte(Byte value)
        {
            var s1 = (UInt32)(_adler & 0xFFFF) + value;
            if (s1 >= 65521) s1 -= 65521;
            var s2 = (_adler >> 16) + s1;
            if (s2 >= 65521) s2 %= 65521;
            _adler = s2 << 16 | s1;
        }

        private static void WriteBE32(Span<Byte> destination, Int32 offset, UInt32 value)
        {
            destination[offset] = (Byte)(value >> 24);
            destination[offset + 1] = (Byte)(value >> 16);
            destination[offset + 2] = (Byte)(value >> 8);
            destination[offset + 3] = (Byte)value;
        }
    }

    private sealed class IdatChunkWriter : Stream
    {
        private readonly IBufferWriter<Byte> _writer;
        private readonly Byte[] _buffer = new Byte[64 * 1024];
        private Int32 _length;

        public IdatChunkWriter(IBufferWriter<Byte> writer) => _writer = writer;

        public override Boolean CanRead => false;

        public override Boolean CanSeek => false;

        public override Boolean CanWrite => true;

        public override Int64 Length => throw new NotSupportedException();

        public override Int64 Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override void Flush() => FlushChunk();

        public override Int32 Read(Byte[] buffer, Int32 offset, Int32 count) => throw new NotSupportedException();

        public override Int64 Seek(Int64 offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(Int64 value) => throw new NotSupportedException();

        public override void Write(Byte[] buffer, Int32 offset, Int32 count)
        {
            while (count > 0)
            {
                var length = Math.Min(count, _buffer.Length - _length);
                Array.Copy(buffer, offset, _buffer, _length, length);
                _length += length;
                offset += length;
                count -= length;
                if (_length == _buffer.Length) FlushChunk();
            }
        }

#if NETSTANDARD2_1_OR_GREATER || NETCOREAPP
        public override void Write(ReadOnlySpan<Byte> buffer)
        {
            while (buffer.Length > 0)
            {
                var count = Math.Min(buffer.Length, _buffer.Length - _length);
                buffer[..count].CopyTo(_buffer.AsSpan(_length));
                _length += count;
                buffer = buffer[count..];
                if (_length == _buffer.Length) FlushChunk();
            }
        }
#endif

        public override void WriteByte(Byte value)
        {
            _buffer[_length++] = value;
            if (_length == _buffer.Length) FlushChunk();
        }

        protected override void Dispose(Boolean disposing)
        {
            if (disposing) FlushChunk();
            base.Dispose(disposing);
        }

        private void FlushChunk()
        {
            if (_length == 0) return;

            PngShared.WriteChunk(_writer, PngShared.IdatType, _buffer.AsSpan(0, _length));
            _length = 0;
        }
    }
    #endregion
}
