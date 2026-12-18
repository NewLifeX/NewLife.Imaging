using System.Buffers;

namespace NewLife.Imaging.Codecs;

/// <summary>编解码器能力标志</summary>
/// <remarks>解码器与编码器共用；按角色解释相关标志。</remarks>
[Flags]
public enum ImageCodecCapabilities
{
    /// <summary>无能力</summary>
    None = 0,

    /// <summary>支持内存解码</summary>
    Decode = 1,

    /// <summary>支持内存编码</summary>
    Encode = 2,

    /// <summary>支持多帧</summary>
    Frames = 4,

    /// <summary>支持只读头信息</summary>
    Info = 8,

    /// <summary>支持元数据读取/写入</summary>
    Metadata = 16,

    /// <summary>支持解码到调用方缓冲</summary>
    DecodeToBuffer = 32,

    /// <summary>支持原生流式解码</summary>
    StreamDecode = 64,

    /// <summary>支持原生流式编码</summary>
    StreamEncode = 128,

    /// <summary>支持原生逐行读写</summary>
    RowStreaming = 256,
}

/// <summary>编解码器公共信息</summary>
public interface IImageCodecInfo
{
    /// <summary>显示名称，例如 PNG</summary>
    String Name { get; }

    /// <summary>支持的扩展名，不含前导点，例如 png</summary>
    IReadOnlyList<String> Extensions { get; }

    /// <summary>该编解码器主要对应的规范 MIME；未声明时为 null，不按扩展名填充或猜测</summary>
#if NETCOREAPP3_0_OR_GREATER
    String MediaType => null;
#else
    String MediaType { get; }
#endif

    /// <summary>能力标志</summary>
    ImageCodecCapabilities Capabilities { get; }
}

/// <summary>图像解码器契约</summary>
/// <remarks>只读角色；只实现解码、信息与元数据读取。</remarks>
public interface IImageDecoder : IImageCodecInfo
{
    /// <summary>识别实际格式，例如 PNG、JPEG、ICO、CUR、PBM</summary>
    /// <param name="data">待检测的图像数据</param>
    /// <param name="format">识别出的实际格式</param>
    /// <returns>可识别时返回 true</returns>
    Boolean TryDetectFormat(ReadOnlySpan<Byte> data, out String format);

    /// <summary>将图像数据解码为图像帧</summary>
    /// <param name="data">图像数据</param>
    /// <param name="options">解码选项</param>
    /// <returns>解码得到的图像帧</returns>
    ImageFrame Decode(ReadOnlyMemory<Byte> data, ImageDecodeOptions options = null);

    /// <summary>从流异步解码图像帧</summary>
    /// <param name="stream">图像流</param>
    /// <param name="options">解码选项</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>解码得到的图像帧</returns>
    Task<ImageFrame> DecodeAsync(Stream stream, ImageDecodeOptions options = null, CancellationToken cancellationToken = default);

    /// <summary>解码到调用方缓冲</summary>
    /// <param name="data">图像数据</param>
    /// <param name="destination">目标缓冲</param>
    /// <param name="stride">目标行跨度</param>
    /// <param name="format">目标像素格式</param>
    /// <param name="options">解码选项</param>
    /// <returns>目标缓冲足够且解码成功时返回 true</returns>
    Boolean TryDecodeInto(ReadOnlyMemory<Byte> data, Span<Byte> destination, Int32 stride, PixelFormat format, ImageDecodeOptions options = null);

    /// <summary>读取图像文件头信息，不解码像素</summary>
    /// <param name="data">图像数据</param>
    /// <param name="info">解析得到的文件头信息</param>
    /// <returns>解析成功时返回 true</returns>
    Boolean TryReadInfo(ReadOnlySpan<Byte> data, out ImageFileInfo info);

    /// <summary>从流异步读取图像文件头信息</summary>
    /// <param name="stream">图像流</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>文件头信息；无法识别时返回空</returns>
    Task<ImageFileInfo> ReadInfoAsync(Stream stream, CancellationToken cancellationToken = default);

    /// <summary>读取图像元数据，不解码像素</summary>
    /// <param name="data">图像数据</param>
    /// <param name="metadata">解析得到的元数据</param>
    /// <returns>解析成功时返回 true</returns>
    Boolean TryReadMetadata(ReadOnlySpan<Byte> data, out ImageMetadata metadata);

    /// <summary>从流异步读取图像元数据</summary>
    /// <param name="stream">图像流</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>元数据；没有或无法识别时返回空</returns>
    Task<ImageMetadata> ReadMetadataAsync(Stream stream, CancellationToken cancellationToken = default);
}

/// <summary>图像编码器契约</summary>
/// <remarks>只写角色；只实现编码。</remarks>
public interface IImageEncoder : IImageCodecInfo
{
    /// <summary>将图像帧编码写入目标缓冲</summary>
    /// <param name="frame">图像帧</param>
    /// <param name="writer">目标写入器</param>
    /// <param name="options">编码选项</param>
    void Encode(ImageFrame frame, IBufferWriter<Byte> writer, ImageEncodeOptions options = null);

    /// <summary>将图像帧编码写入流</summary>
    /// <param name="frame">图像帧</param>
    /// <param name="stream">目标流</param>
    /// <param name="options">编码选项</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>异步任务</returns>
    Task EncodeAsync(ImageFrame frame, Stream stream, ImageEncodeOptions options = null, CancellationToken cancellationToken = default);
}

/// <summary>多帧解码器契约</summary>
/// <remarks>只有 GIF、ICO、多页 TIFF 等多帧格式实现。</remarks>
public interface IImageFrameDecoder : IImageDecoder
{
    /// <summary>打开内存多帧读取器</summary>
    /// <param name="data">图像数据</param>
    /// <param name="options">解码选项</param>
    /// <returns>多帧读取器</returns>
    IImageFrameReader OpenFrames(ReadOnlyMemory<Byte> data, ImageDecodeOptions options = null);

    /// <summary>从流异步读取多帧并返回内存读取器</summary>
    /// <param name="stream">图像流</param>
    /// <param name="options">解码选项</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>多帧读取器</returns>
    Task<IImageFrameReader> OpenFramesAsync(Stream stream, ImageDecodeOptions options = null, CancellationToken cancellationToken = default);
}

/// <summary>多帧编码器契约</summary>
/// <remarks>只有 GIF、多页 TIFF 等多帧格式实现。</remarks>
public interface IImageFrameEncoder : IImageEncoder
{
    /// <summary>创建内存多帧写入器</summary>
    /// <param name="writer">目标写入器</param>
    /// <param name="options">编码选项</param>
    /// <returns>多帧写入器</returns>
    IImageFrameWriter CreateWriter(IBufferWriter<Byte> writer, ImageEncodeOptions options = null);

    /// <summary>将多帧异步写入流</summary>
    /// <param name="frames">帧列表</param>
    /// <param name="stream">目标流</param>
    /// <param name="options">编码选项</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>异步任务</returns>
    Task EncodeFramesAsync(IReadOnlyList<ImageFrame> frames, Stream stream, ImageEncodeOptions options = null, CancellationToken cancellationToken = default);
}

/// <summary>支持真正边写边输出的流式编码器</summary>
/// <remarks>与 <see cref="IImageFrameEncoder"/> 的缓冲写入器区分：<see cref="IImageFrameWriter.IsStreaming"/> 必须为 true。</remarks>
public interface IImageStreamingEncoder : IImageFrameEncoder
{
    /// <summary>创建逐行流式写入器，写入的行会立即压缩并输出到目标缓冲</summary>
    /// <param name="writer">目标写入器</param>
    /// <param name="options">编码选项</param>
    /// <returns>流式写入器</returns>
    IImageFrameWriter CreateStreamingWriter(IBufferWriter<Byte> writer, ImageEncodeOptions options = null);
}

/// <summary>多帧读取器</summary>
/// <remarks>只操作内存帧；流式读取由 <see cref="IImageFrameDecoder.OpenFramesAsync"/> 负责。</remarks>
public interface IImageFrameReader : IDisposable
{
    /// <summary>文件级信息</summary>
    ImageFileInfo Info { get; }

    /// <summary>帧数</summary>
    Int32 FrameCount { get; }

    /// <summary>循环次数；0 表示无限，空表示非动画</summary>
    Int32? LoopCount { get; }

    /// <summary>读取指定帧的尺寸/格式/延时/处置方式</summary>
    /// <param name="index">帧索引</param>
    /// <returns>帧信息</returns>
    ImageFrameInfo GetFrameInfo(Int32 index);

    /// <summary>解码指定帧</summary>
    /// <param name="index">帧索引</param>
    /// <param name="options">解码选项</param>
    /// <returns>图像帧</returns>
    ImageFrame DecodeFrame(Int32 index, ImageDecodeOptions options = null);

    /// <summary>读取主帧的连续行</summary>
    /// <param name="destination">目标缓冲</param>
    /// <param name="rowCount">最多读取行数</param>
    /// <returns>实际读取行数，0 表示结束</returns>
    Int32 ReadRows(Span<Byte> destination, Int32 rowCount);
}

/// <summary>多帧写入器</summary>
/// <remarks>只操作内存缓冲；流式写入由 <see cref="IImageFrameEncoder.EncodeFramesAsync"/> 负责。</remarks>
public interface IImageFrameWriter : IDisposable
{
    /// <summary>是否真正边写边输出；false 表示内部缓冲</summary>
    Boolean IsStreaming { get; }

    /// <summary>最多帧数；1 表示只支持单帧</summary>
    Int32 MaxFrames { get; }

    /// <summary>开始一帧</summary>
    /// <param name="width">宽度</param>
    /// <param name="height">高度</param>
    /// <param name="format">像素格式</param>
    /// <param name="options">帧编码选项</param>
    void BeginFrame(Int32 width, Int32 height, PixelFormat format, ImageFrameEncodeOptions options = null);

    /// <summary>写入连续行</summary>
    /// <param name="rows">行数据</param>
    /// <param name="rowCount">行数</param>
    /// <param name="stride">行跨度，0 表示紧密排列</param>
    void WriteRows(ReadOnlySpan<Byte> rows, Int32 rowCount, Int32 stride = 0);

    /// <summary>提交当前帧</summary>
    void CommitFrame();

    /// <summary>提交整个文件</summary>
    void Commit();
}

