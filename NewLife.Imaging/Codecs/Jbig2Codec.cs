using NewLife.Imaging.Codecs.Jbig2;
using NewLife.Imaging.Processing;

namespace NewLife.Imaging.Codecs;

/// <summary>JBIG2 解码器</summary>
/// <remarks>
/// JBIG2（ITU-T T.88）用于扫描文档与 PDF 的 <c>/JBIG2Decode</c> 流。
/// 解码引擎已并入主包，纯托管实现，不依赖任何第三方编解码包或原生库；输出 8 位灰度。
/// </remarks>
public sealed class Jbig2Codec : ImageDecoder, IImageFrameDecoder
{
    /// <summary>显示名称</summary>
    public override String Name => "JBIG2";

    /// <summary>支持的扩展名</summary>
    public override IReadOnlyList<String> Extensions { get; } = [".jb2", ".jbig2"];

    /// <summary>能力标志</summary>
    public override ImageCodecCapabilities Capabilities => ImageCodecCapabilities.Decode | ImageCodecCapabilities.Info | ImageCodecCapabilities.Frames;

    /// <summary>识别 JBIG2 文件签名</summary>
    /// <param name="data">待检测的图像数据</param>
    /// <param name="format">识别出的实际格式</param>
    /// <returns>可识别时返回 true</returns>
    public override Boolean TryDetectFormat(ReadOnlySpan<Byte> data, out String format)
    {
        format = null;
        if (!data.StartsWith(Jbig2Decoder.Signature)) return false;

        format = "JBIG2";
        return true;
    }

    /// <summary>解码为图像帧</summary>
    /// <param name="data">图像数据</param>
    /// <param name="options">解码选项</param>
    /// <returns>图像帧</returns>
    public override ImageFrame Decode(ReadOnlyMemory<Byte> data, ImageDecodeOptions options = null)
    {
        if (data.IsEmpty) throw new ArgumentException("Image data is empty", nameof(data));

        var image = Jbig2Decoder.DecodeFile(data.Span);
        return ApplyOptions(ToFrame(image), options);
    }

    /// <summary>读取文件头信息</summary>
    /// <param name="data">图像数据</param>
    /// <param name="info">解析得到的文件头信息</param>
    /// <returns>解析成功时返回 true</returns>
    public override Boolean TryReadInfo(ReadOnlySpan<Byte> data, out ImageFileInfo info)
    {
        info = null;
        if (!Jbig2Decoder.TryReadFileInfo(data, out var width, out var height, out var frameCount)) return false;
        if (width <= 0 || height <= 0) return false;

        info = new ImageFileInfo(width, height, "JBIG2", frameCount, 1);
        return true;
    }

    /// <summary>打开 JBIG2 多页读取器</summary>
    /// <param name="data">JBIG2 数据</param>
    /// <param name="options">解码选项</param>
    /// <returns>多页读取器</returns>
    public IImageFrameReader OpenFrames(ReadOnlyMemory<Byte> data, ImageDecodeOptions options = null)
    {
        if (data.IsEmpty) throw new ArgumentException("Image data is empty", nameof(data));
        if (!Jbig2Decoder.TryReadFileInfo(data.Span, out var width, out var height, out var frameCount))
            throw new InvalidDataException("The JBIG2 file header is invalid.");

        var frames = new List<ImageFrame>(Math.Max(1, frameCount));
        for (var i = 0; i < frameCount; i++)
        {
            var image = Jbig2Decoder.DecodeFile(data.Span, i + 1, default);
            frames.Add(ToFrame(image));
        }
        if (frames.Count == 0) frames.Add(ToFrame(Jbig2Decoder.DecodeFile(data.Span)));

        if (options?.MaxFrames > 0 && frames.Count > options.MaxFrames) frames.RemoveRange(options.MaxFrames, frames.Count - options.MaxFrames);

        return new Jbig2FrameReader(frames, width, height);
    }

    /// <summary>从流异步读取多页</summary>
    /// <param name="stream">JBIG2 流</param>
    /// <param name="options">解码选项</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>多页读取器</returns>
    public async Task<IImageFrameReader> OpenFramesAsync(Stream stream, ImageDecodeOptions options = null, CancellationToken cancellationToken = default)
    {
        if (stream == null) throw new ArgumentNullException(nameof(stream));

        using var buffer = new MemoryStream();
        await stream.CopyToAsync(buffer, 81920, cancellationToken).ConfigureAwait(false);

        return OpenFrames(buffer.ToArray(), options);
    }

    /// <summary>注册到默认编解码器表</summary>
    /// <param name="priority">优先级</param>
    /// <returns>注册后的解码器</returns>
    public static Jbig2Codec Register(Int32 priority = 0)
    {
        var codec = new Jbig2Codec();
        ImageCodecs.Default.RegisterDecoder(codec, priority, true);
        return codec;
    }

    private static ImageFrame ToFrame(Jbig2BitMap image)
    {
        var frame = new ImageFrame(image.Width, image.Height, PixelFormat.Gray8);
        image.ExpandGray8(frame.GetPixelSpan());

        return frame;
    }

    private sealed class Jbig2FrameReader : IImageFrameReader
    {
        private readonly List<ImageFrame> _frames;
        private Int32 _row;

        public Jbig2FrameReader(List<ImageFrame> frames, Int32 width, Int32 height)
        {
            _frames = frames;
            Info = new ImageFileInfo(width, height, "JBIG2", frames.Count, 1);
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
            if (options?.Format != null && options.Format != frame.Format) return ImageProcessor.Convert(frame, options.Format);

            return frame;
        }

        public Int32 ReadRows(Span<Byte> destination, Int32 rowCount)
        {
            if (destination.IsEmpty || rowCount <= 0) return 0;

            var frame = _frames[0];
            if (_row >= frame.Height) return 0;

            var rows = Math.Min(rowCount, frame.Height - _row);
            var rowBytes = frame.Width;
            if (destination.Length < (Int64)rows * rowBytes) rows = destination.Length / rowBytes;
            if (rows <= 0) return 0;

            for (var i = 0; i < rows; i++) frame.GetRowSpan(_row + i).CopyTo(destination.Slice(i * rowBytes, rowBytes));
            _row += rows;

            return rows;
        }

        public void Dispose() { }

        private ImageFrame GetFrame(Int32 index)
        {
            if (index < 0 || index >= _frames.Count) throw new ArgumentOutOfRangeException(nameof(index));
            return _frames[index];
        }
    }
}
