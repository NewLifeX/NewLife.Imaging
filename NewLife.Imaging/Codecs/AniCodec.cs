using System.Buffers;
using System.Text;

using NewLife.Imaging.Codecs.Ico;

namespace NewLife.Imaging.Codecs;

/// <summary>ANI 动画光标编解码器</summary>
/// <remarks>
/// ANI 是 RIFF/ACON 容器，帧为内嵌 ICO 文件；本实现支持目录、速率与播放序列，
/// 编码写出 RIFF/ACON、anih、rate 与 LIST/fram 结构。
/// </remarks>
public sealed class AniCodec : ImageCodec, IImageFrameDecoder, IImageFrameEncoder
{
    #region 属性
    /// <summary>编解码器名称</summary>
    public override String Name => "ANI";

    /// <summary>支持的扩展名列表</summary>
    public override IReadOnlyList<String> Extensions { get; } = ["ani"];

    /// <summary>能力标志</summary>
    public override ImageCodecCapabilities Capabilities => ImageCodecCapabilities.Decode | ImageCodecCapabilities.Encode | ImageCodecCapabilities.Info | ImageCodecCapabilities.Frames;

    private const Int32 DefaultRate = 100;
    #endregion

    #region 解码
    /// <summary>检查数据是否为 ANI</summary>
    /// <param name="data">待检测数据</param>
    /// <returns>是 RIFF/ACON 时返回 true</returns>
    public Boolean CanDecode(ReadOnlySpan<Byte> data) =>
        data.Length >= 12 &&
        data[0] == (Byte)'R' && data[1] == (Byte)'I' && data[2] == (Byte)'F' && data[3] == (Byte)'F' &&
        data[8] == (Byte)'A' && data[9] == (Byte)'C' && data[10] == (Byte)'O' && data[11] == (Byte)'N';

    /// <summary>识别实际格式</summary>
    /// <param name="data">待检测数据</param>
    /// <param name="format">识别出的格式</param>
    /// <returns>可识别时返回 true</returns>
    public override Boolean TryDetectFormat(ReadOnlySpan<Byte> data, out String format)
    {
        format = null;
        if (!CanDecode(data)) return false;

        format = "ANI";
        return true;
    }

    /// <summary>将 ANI 解码为第一帧</summary>
    /// <param name="data">ANI 数据</param>
    /// <param name="options">解码选项</param>
    /// <returns>第一帧</returns>
    public override ImageFrame Decode(ReadOnlyMemory<Byte> data, ImageDecodeOptions options = null)
    {
        var file = AniDecoder.Decode(data.Span);
        if (file.Frames.Count == 0) throw new InvalidDataException("The ANI file does not contain any frames.");

        return ApplyOptions(file.GetFrame(0), options);
    }

    /// <summary>读取 ANI 文件头信息</summary>
    /// <param name="data">ANI 数据</param>
    /// <param name="info">解析结果</param>
    /// <returns>解析成功时返回 true</returns>
    public override Boolean TryReadInfo(ReadOnlySpan<Byte> data, out ImageFileInfo info) => AniDecoder.TryReadInfo(data, out info);

    /// <summary>读取 ANI 元数据</summary>
    /// <param name="data">ANI 数据</param>
    /// <param name="metadata">元数据</param>
    /// <returns>解析成功时返回 true</returns>
    public override Boolean TryReadMetadata(ReadOnlySpan<Byte> data, out ImageMetadata metadata)
    {
        metadata = null;
        if (!AniDecoder.TryDecode(data, out var file)) return false;

        metadata = new ImageMetadata
        {
            FrameCount = file.Steps,
            FrameDelays = [.. file.GetDelays()],
            LoopCount = 0,
        };
        return true;
    }

    /// <summary>打开 ANI 多帧读取器</summary>
    /// <param name="data">ANI 数据</param>
    /// <param name="options">解码选项</param>
    /// <returns>多帧读取器</returns>
    public IImageFrameReader OpenFrames(ReadOnlyMemory<Byte> data, ImageDecodeOptions options = null) => new AniFrameReader(AniDecoder.Decode(data.Span), options);

    /// <summary>从流打开 ANI 多帧读取器</summary>
    /// <param name="stream">输入流</param>
    /// <param name="options">解码选项</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>多帧读取器</returns>
    public async Task<IImageFrameReader> OpenFramesAsync(Stream stream, ImageDecodeOptions options = null, CancellationToken cancellationToken = default)
    {
        var data = await ImageDecoder.ReadAllAsync(stream, cancellationToken).ConfigureAwait(false);

        return OpenFrames(data, options);
    }
    #endregion

    #region 编码
    /// <summary>将单帧编码为 ANI</summary>
    /// <param name="frame">图像帧</param>
    /// <param name="quality">质量参数，ANI 无损忽略</param>
    /// <returns>ANI 字节数组</returns>
    public Byte[] Encode(ImageFrame frame, Int32 quality = 90)
    {
        if (frame == null) throw new ArgumentNullException(nameof(frame));

        using var writer = new CodecBufferWriter(1024);
        Encode(frame, writer);

        return writer.ToArray();
    }

    /// <summary>将单帧编码为 ANI 并写入目标缓冲</summary>
    /// <param name="frame">图像帧</param>
    /// <param name="writer">目标写入器</param>
    /// <param name="options">编码选项</param>
    public override void Encode(ImageFrame frame, IBufferWriter<Byte> writer, ImageEncodeOptions options = null) =>
        AniEncoder.Encode([frame], writer, options as AniEncodeOptions);

    /// <summary>创建 ANI 多帧写入器</summary>
    /// <param name="writer">目标写入器</param>
    /// <param name="options">编码选项</param>
    /// <returns>多帧写入器</returns>
    public IImageFrameWriter CreateWriter(IBufferWriter<Byte> writer, ImageEncodeOptions options = null) => new AniFrameWriter(writer, options as AniEncodeOptions);

    /// <summary>将多帧异步写入 ANI 流</summary>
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

    #region 多帧读取器
    private sealed class AniFrameReader : IImageFrameReader
    {
        private readonly AniFile _file;
        private readonly ImageDecodeOptions _options;
        private Int32 _row;

        public AniFrameReader(AniFile file, ImageDecodeOptions options)
        {
            _file = file;
            _options = options;
            Info = new ImageFileInfo(file.Width, file.Height, "ANI", file.Steps, 32, 1);
        }

        public ImageFileInfo Info { get; }

        public Int32 FrameCount => _file.Steps;

        public Int32? LoopCount => 0;

        public ImageFrameInfo GetFrameInfo(Int32 index)
        {
            var frame = _file.GetFrame(index);
            return new ImageFrameInfo(frame.Width, frame.Height, frame.Format, TimeSpan.FromMilliseconds(_file.GetDelay(index)));
        }

        public ImageFrame DecodeFrame(Int32 index, ImageDecodeOptions options = null) =>
            AniCodec.ApplyOptions(_file.GetFrame(index), options ?? _options);

        public Int32 ReadRows(Span<Byte> destination, Int32 rowCount)
        {
            var frame = _file.GetFrame(0);
            var rowBytes = frame.Width * frame.Format.GetBytesPerPixel();
            if (rowBytes <= 0) return 0;

            var count = Math.Min(rowCount, frame.Height - _row);
            if (count <= 0) return 0;
            if (destination.Length < count * rowBytes) throw new ArgumentException("Destination buffer is too small.", nameof(destination));

            for (var i = 0; i < count; i++) frame.GetRowSpan(_row + i).CopyTo(destination.Slice(i * rowBytes, rowBytes));
            _row += count;

            return count;
        }

        public void Dispose() { }
    }
    #endregion

    #region 多帧写入器
    private sealed class AniFrameWriter : IImageFrameWriter
    {
        private readonly IBufferWriter<Byte> _writer;
        private readonly AniEncodeOptions _options;
        private readonly List<ImageFrame> _frames = [];
        private ImageFrame _current;
        private Int32 _row;
        private Boolean _committed;

        public AniFrameWriter(IBufferWriter<Byte> writer, AniEncodeOptions options)
        {
            _writer = writer ?? throw new ArgumentNullException(nameof(writer));
            _options = options;
        }

        public Boolean IsStreaming => false;

        public Int32 MaxFrames => 256;

        public void BeginFrame(Int32 width, Int32 height, PixelFormat format, ImageFrameEncodeOptions options = null)
        {
            if (_current != null) throw new InvalidOperationException("The previous frame has not been committed.");
            if (_committed) throw new InvalidOperationException("The writer has already been committed.");
            if (width <= 0 || width > 256 || height <= 0 || height > 256) throw new ArgumentOutOfRangeException(nameof(width), "ANI frames cannot exceed 256x256.");

            _current = new ImageFrame(width, height, format);
            _row = 0;
        }

        public void WriteRows(ReadOnlySpan<Byte> rows, Int32 rowCount, Int32 stride = 0)
        {
            if (_current == null) throw new InvalidOperationException("BeginFrame must be called before WriteRows.");
            if (rowCount < 0) throw new ArgumentOutOfRangeException(nameof(rowCount));

            var rowBytes = _current.Width * _current.Format.GetBytesPerPixel();
            var sourceStride = stride <= 0 ? rowBytes : stride;
            var count = Math.Min(rowCount, _current.Height - _row);
            if (rows.Length < count * sourceStride) throw new ArgumentException("Rows buffer is too small.", nameof(rows));

            for (var i = 0; i < count; i++) rows.Slice(i * sourceStride, rowBytes).CopyTo(_current.GetRowSpan(_row + i));
            _row += count;
        }

        public void CommitFrame()
        {
            if (_current == null) throw new InvalidOperationException("BeginFrame must be called before CommitFrame.");
            if (_row != _current.Height) throw new InvalidOperationException("The current frame does not contain all rows.");
            if (_frames.Count >= MaxFrames) throw new InvalidOperationException($"ANI cannot contain more than {MaxFrames} frames.");

            _frames.Add(_current);
            _current = null;
            _row = 0;
        }

        public void Commit()
        {
            if (_committed) return;
            if (_current != null) CommitFrame();
            if (_frames.Count == 0) throw new InvalidOperationException("At least one frame is required.");

            AniEncoder.Encode(_frames, _writer, _options);
            _committed = true;
        }

        public void Dispose()
        {
            _frames.Clear();
            _current = null;
        }
    }
    #endregion

    #region ANI 内部模型与解析
    private sealed class AniFile
    {
        public List<ImageFrame> Frames { get; } = [];

        public List<Int32> Rates { get; } = [];

        public List<Int32> Sequence { get; } = [];

        public Int32 Width { get; set; }

        public Int32 Height { get; set; }

        public Int32 Steps { get; set; }

        public ImageFrame GetFrame(Int32 index)
        {
            if (index < 0 || index >= Steps) throw new ArgumentOutOfRangeException(nameof(index));
            var frameIndex = index < Sequence.Count ? Sequence[index] : index;
            if (frameIndex < 0 || frameIndex >= Frames.Count) frameIndex = 0;

            return Frames[frameIndex];
        }

        public Int32 GetDelay(Int32 index) => index < Rates.Count ? Rates[index] : DefaultRate;

        public Int32[] GetDelays()
        {
            var delays = new Int32[Steps];
            for (var i = 0; i < delays.Length; i++) delays[i] = GetDelay(i);

            return delays;
        }
    }

    private static class AniDecoder
    {
        public static AniFile Decode(ReadOnlySpan<Byte> data)
        {
            if (!TryDecode(data, out var file)) throw new InvalidDataException("Not an ANI file.");

            return file;
        }

        public static Boolean TryDecode(ReadOnlySpan<Byte> data, out AniFile file)
        {
            file = null;
            if (data.Length < 12 || data[0] != (Byte)'R' || data[1] != (Byte)'I' || data[2] != (Byte)'F' || data[3] != (Byte)'F' ||
                data[8] != (Byte)'A' || data[9] != (Byte)'C' || data[10] != (Byte)'O' || data[11] != (Byte)'N')
                return false;

            var result = new AniFile();
            var end = Math.Min(data.Length, 8 + ReadLE32(data, 4));
            var position = 12;
            while (position + 8 <= end)
            {
                var id = ReadId(data, position);
                var size = ReadLE32(data, position + 4);
                var payload = position + 8;
                if (size < 0 || payload + size > end) break;

                if (id == "anih" && size >= 36)
                {
                    result.Width = ReadLE32(data, payload + 12);
                    result.Height = ReadLE32(data, payload + 16);
                    result.Steps = ReadLE32(data, payload + 8);
                }
                else if (id == "rate")
                {
                    for (var offset = payload; offset + 4 <= payload + size; offset += 4)
                        result.Rates.Add(JiffiesToMilliseconds(ReadLE32(data, offset)));
                }
                else if (id == "seq ")
                {
                    for (var offset = payload; offset + 4 <= payload + size; offset += 4)
                        result.Sequence.Add(ReadLE32(data, offset));
                }
                else if (id == "LIST" && size >= 4 && ReadId(data, payload) == "fram")
                {
                    ReadFrames(data, payload + 4, payload + size, result);
                }

                position = payload + size + (size & 1);
            }

            if (result.Frames.Count == 0) return false;

            if (result.Width <= 0) result.Width = result.Frames[0].Width;
            if (result.Height <= 0) result.Height = result.Frames[0].Height;
            if (result.Steps <= 0) result.Steps = result.Frames.Count;
            while (result.Sequence.Count < result.Steps) result.Sequence.Add(result.Sequence.Count);
            while (result.Rates.Count < result.Steps) result.Rates.Add(DefaultRate);

            file = result;
            return true;
        }

        public static Boolean TryReadInfo(ReadOnlySpan<Byte> data, out ImageFileInfo info)
        {
            info = null;
            if (!TryDecode(data, out var file)) return false;

            info = new ImageFileInfo(file.Width, file.Height, "ANI", file.Steps, 32, 1);
            return true;
        }

        private static void ReadFrames(ReadOnlySpan<Byte> data, Int32 start, Int32 end, AniFile file)
        {
            var position = start;
            while (position + 8 <= end)
            {
                var id = ReadId(data, position);
                var size = ReadLE32(data, position + 4);
                var payload = position + 8;
                if (size < 0 || payload + size > end) break;

                if (id == "icon" && size > 0) file.Frames.Add(IcoDecoder.Decode(data.Slice(payload, size).ToArray()));

                position = payload + size + (size & 1);
            }
        }

        private static Int32 JiffiesToMilliseconds(Int32 jiffies) => Math.Max(1, (Int32)((Int64)jiffies * 1000 / 60));

        private static String ReadId(ReadOnlySpan<Byte> data, Int32 offset) =>
            offset + 4 <= data.Length
                ? Encoding.ASCII.GetString(data.Slice(offset, 4).ToArray())
                : null;

        private static Int32 ReadLE32(ReadOnlySpan<Byte> data, Int32 offset) =>
            data[offset] | data[offset + 1] << 8 | data[offset + 2] << 16 | data[offset + 3] << 24;
    }

    private static class AniEncoder
    {
        public static void Encode(IReadOnlyList<ImageFrame> frames, IBufferWriter<Byte> writer, AniEncodeOptions options)
        {
            if (frames == null) throw new ArgumentNullException(nameof(frames));
            if (writer == null) throw new ArgumentNullException(nameof(writer));
            if (frames.Count == 0) throw new ArgumentException("At least one frame is required.", nameof(frames));
            if (frames.Count > 256) throw new ArgumentOutOfRangeException(nameof(frames), "ANI cannot contain more than 256 frames.");

            var rate = Math.Max(1, options?.RateMilliseconds ?? DefaultRate);
            var jiffies = Math.Max(1, (Int32)Math.Round(rate * 60.0 / 1000.0));

            var icons = new Byte[frames.Count][];
            var width = 0;
            var height = 0;
            for (var i = 0; i < frames.Count; i++)
            {
                var frame = frames[i] ?? throw new ArgumentException("Frames cannot contain null.", nameof(frames));
                if (frame.Width > 256 || frame.Height > 256) throw new ArgumentOutOfRangeException(nameof(frames), "ANI frames cannot exceed 256x256.");

                using var buffer = new CodecBufferWriter(1024);
                IcoEncoder.Encode(frame, buffer);
                icons[i] = buffer.ToArray();
                width = Math.Max(width, frame.Width);
                height = Math.Max(height, frame.Height);
            }

            var framSize = 4;
            foreach (var icon in icons) framSize += 8 + icon.Length + (icon.Length & 1);
            var riffSize = 4 + 8 + 36 + 8 + frames.Count * 4 + 8 + framSize;

            writer.WriteBytes(Encoding.ASCII.GetBytes("RIFF"));
            WriteLE32(writer, riffSize);
            writer.WriteBytes(Encoding.ASCII.GetBytes("ACON"));

            writer.WriteBytes(Encoding.ASCII.GetBytes("anih"));
            WriteLE32(writer, 36);
            var anih = new Byte[36];
            WriteLE32(anih, 0, 36);
            WriteLE32(anih, 4, frames.Count);
            WriteLE32(anih, 8, frames.Count);
            WriteLE32(anih, 12, width);
            WriteLE32(anih, 16, height);
            WriteLE32(anih, 20, 32);
            WriteLE32(anih, 24, 1);
            WriteLE32(anih, 28, jiffies);
            WriteLE32(anih, 32, 1);
            writer.WriteBytes(anih);

            writer.WriteBytes(Encoding.ASCII.GetBytes("rate"));
            WriteLE32(writer, frames.Count * 4);
            for (var i = 0; i < frames.Count; i++) WriteLE32(writer, jiffies);

            writer.WriteBytes(Encoding.ASCII.GetBytes("LIST"));
            WriteLE32(writer, framSize);
            writer.WriteBytes(Encoding.ASCII.GetBytes("fram"));
            foreach (var icon in icons)
            {
                writer.WriteBytes(Encoding.ASCII.GetBytes("icon"));
                WriteLE32(writer, icon.Length);
                writer.WriteBytes(icon);
                if ((icon.Length & 1) != 0) writer.WriteBytes([0]);
            }
        }

        private static void WriteLE32(IBufferWriter<Byte> writer, Int32 value)
        {
            Span<Byte> buffer = stackalloc Byte[4];
            buffer[0] = (Byte)value;
            buffer[1] = (Byte)(value >> 8);
            buffer[2] = (Byte)(value >> 16);
            buffer[3] = (Byte)(value >> 24);
            writer.WriteBytes(buffer);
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
