using System.Buffers;

namespace NewLife.Imaging.Codecs;

/// <summary>编解码进度</summary>
public readonly struct ImageProgress
{
    /// <summary>已处理数量</summary>
    public Int32 Processed { get; }

    /// <summary>总数量；0 表示未知</summary>
    public Int32 Total { get; }

    /// <summary>阶段名称，例如 read/decode/encode</summary>
    public String Stage { get; }

    /// <summary>实例化进度</summary>
    /// <param name="processed">已处理数量</param>
    /// <param name="total">总数量</param>
    /// <param name="stage">阶段名称</param>
    public ImageProgress(Int32 processed, Int32 total, String stage)
    {
        Processed = processed;
        Total = total;
        Stage = stage;
    }

    /// <summary>完成百分比，总数量未知时返回 0</summary>
    public Double Percentage => Total > 0 ? (Double)Processed / Total : 0;

    /// <summary>已格式化进度</summary>
    /// <returns>阶段与百分比</returns>
    public override String ToString() => $"{Stage} {Percentage:P0}";
}

/// <summary>矩形区域</summary>
public readonly struct ImageRect
{
    /// <summary>左上角 X 坐标</summary>
    public Int32 X { get; }

    /// <summary>左上角 Y 坐标</summary>
    public Int32 Y { get; }

    /// <summary>宽度</summary>
    public Int32 Width { get; }

    /// <summary>高度</summary>
    public Int32 Height { get; }

    /// <summary>实例化矩形</summary>
    /// <param name="x">左上角 X 坐标</param>
    /// <param name="y">左上角 Y 坐标</param>
    /// <param name="width">宽度</param>
    /// <param name="height">高度</param>
    public ImageRect(Int32 x, Int32 y, Int32 width, Int32 height)
    {
        X = x;
        Y = y;
        Width = width;
        Height = height;
    }
}

/// <summary>帧信息</summary>
public readonly struct ImageFrameInfo
{
    /// <summary>宽度</summary>
    public Int32 Width { get; }

    /// <summary>高度</summary>
    public Int32 Height { get; }

    /// <summary>像素格式</summary>
    public PixelFormat Format { get; }

    /// <summary>动画帧延时；静态图为空</summary>
    public TimeSpan? Duration { get; }

    /// <summary>GIF 处置方式；其他格式为空</summary>
    public GifDisposalMethod? Disposal { get; }

    /// <summary>实例化帧信息</summary>
    /// <param name="width">宽度</param>
    /// <param name="height">高度</param>
    /// <param name="format">像素格式</param>
    /// <param name="duration">帧延时</param>
    /// <param name="disposal">GIF 处置方式</param>
    public ImageFrameInfo(Int32 width, Int32 height, PixelFormat format, TimeSpan? duration = null, GifDisposalMethod? disposal = null)
    {
        Width = width;
        Height = height;
        Format = format;
        Duration = duration;
        Disposal = disposal;
    }
}

/// <summary>GIF 帧处置方式</summary>
public enum GifDisposalMethod
{
    /// <summary>未指定</summary>
    Unspecified = 0,

    /// <summary>保留当前帧</summary>
    Keep = 1,

    /// <summary>恢复背景色</summary>
    Background = 2,

    /// <summary>恢复上一帧</summary>
    Previous = 3,
}

/// <summary>JPEG 色度子采样</summary>
public enum JpegSubsampling
{
    /// <summary>4:4:4</summary>
    Yuv444 = 0,

    /// <summary>4:2:2</summary>
    Yuv422 = 1,

    /// <summary>4:2:0</summary>
    Yuv420 = 2,
}

/// <summary>解码选项</summary>
public sealed class ImageDecodeOptions
{
    /// <summary>目标像素格式</summary>
    public PixelFormat Format { get; init; } = PixelFormat.Rgba32;

    /// <summary>最大像素数；0 表示不限制</summary>
    public Int64 MaxPixels { get; init; }

    /// <summary>最大帧数；0 表示不限制</summary>
    public Int32 MaxFrames { get; init; }

    /// <summary>是否按 EXIF 方向自动旋正；由 <see cref="ImageCodecs.Decode(ReadOnlyMemory{Byte}, ImageDecodeOptions)"/> 统一入口应用</summary>
    public Boolean ApplyOrientation { get; init; }

    /// <summary>目标区域；为空表示整幅。先裁剪后缩放</summary>
    public ImageRect? Region { get; init; }

    /// <summary>缩放分母；1 表示原始尺寸，输出尺寸为源尺寸除以该值</summary>
    public Int32 ScaleDenominator { get; init; } = 1;

    /// <summary>解码内部暂存缓冲使用的数组池；为空时使用 <see cref="ArrayPool{T}.Shared"/></summary>
    /// <remarks>
    /// 只作用于解码过程中的临时缓冲（当前由 PNG 解压与滤波动用的行缓冲使用），
    /// 不影响输出 <see cref="ImageFrame"/> 的像素缓冲——输出帧始终由库分配托管数组，调用方无需归还。
    /// 需要自行控制帧缓冲生命周期时使用 <see cref="ImageMemory.RentFrame"/> 与 <see cref="ImageFrameLease"/>。
    /// </remarks>
    public ArrayPool<Byte> Pool { get; init; }

    /// <summary>输出帧缓冲；长度足够时解码器直接写入该缓冲，避免新建整幅数组</summary>
    /// <remarks>
    /// 由调用方负责生命周期：可从数组池、<see cref="ImageMemory.RentFrame"/> 或内存映射取得，
    /// 在返回的 <see cref="ImageFrame"/> 用完之前不得归还或复用。
    /// 长度不足时解码器自动回退到新分配，调用方无需预先知道精确尺寸，只需覆盖常见图像大小。
    /// </remarks>
    public Memory<Byte> OutputBuffer { get; init; }

    /// <summary>进度回调</summary>
    public IProgress<ImageProgress> Progress { get; init; }

    /// <summary>是否允许使用 NVIDIA nvJPEG 的 GPU 解码；需要 CUDA 12.x 运行时，缺失或失败时自动回退托管解码</summary>
    /// <remarks>nvJPEG 与托管解码的像素可能有 ±1~2 的平均差异，需要逐像素确定性的场景请保持 false。</remarks>
    public Boolean UseGpu { get; init; }
}

/// <summary>编码选项</summary>
public class ImageEncodeOptions
{
    /// <summary>编码质量，取值 0 到 100</summary>
    public Int32 Quality { get; init; } = 90;

    /// <summary>是否保留 EXIF/XMP/IPTC/ICC 原始块；为 false 时只写方向、DPI、注释与文本块等结构化字段</summary>
    /// <remarks>
    /// 原始块是解码时按字节透传的第三方数据，体积大且可能含隐私信息（相机型号、GPS、编辑历史）。
    /// 发布到公网前可置为 false 剥离这些块；<see cref="Metadata"/> 中的结构化字段仍然写入。
    /// </remarks>
    public Boolean PreserveMetadata { get; init; } = true;

    /// <summary>元数据</summary>
    public ImageMetadata Metadata { get; init; }

    /// <summary>进度回调</summary>
    public IProgress<ImageProgress> Progress { get; init; }
}

/// <summary>PNG 编码选项</summary>
public sealed class PngEncodeOptions : ImageEncodeOptions
{
    /// <summary>压缩级别，0 到 9</summary>
    public Int32 CompressionLevel { get; init; } = 6;

    /// <summary>APNG 循环次数，0 表示无限循环</summary>
    public Int32 LoopCount { get; init; }

    /// <summary>是否输出 Adam7 隔行 PNG</summary>
    public Boolean Interlaced { get; init; }

    /// <summary>是否输出索引调色板 PNG（颜色类型 3），默认 false</summary>
    /// <remarks>编码前自动生成不超过 <see cref="Colors"/> 色的调色板，按颜色数选择 1/2/4/8 位；半透明像素按二值透明处理。</remarks>
    public Boolean Indexed { get; init; }

    /// <summary>索引调色板最多颜色数，默认 256</summary>
    public Int32 Colors { get; init; } = 256;

    /// <summary>索引调色板是否启用 Floyd–Steinberg 误差扩散抖动，默认 false</summary>
    public Boolean Dither { get; init; }
}

/// <summary>TGA 编码选项</summary>
public sealed class TgaEncodeOptions : ImageEncodeOptions
{
    /// <summary>是否使用 RLE 压缩，默认 true</summary>
    public Boolean Rle { get; init; } = true;

    /// <summary>是否使用左上原点，默认 true；false 时输出左下原点</summary>
    public Boolean TopOrigin { get; init; } = true;

    /// <summary>输出位深；0 表示自动（灰度 8、无 Alpha 24、有 Alpha 32）。可选 8/16/24/32</summary>
    /// <remarks>16 位输出 A1R5G5B5 真彩色，Alpha 只保留 1 位。</remarks>
    public Int32 BitsPerPixel { get; init; }
}

/// <summary>Netpbm 输出格式</summary>
public enum PnmFormat
{
    /// <summary>自动选择：浮点帧输出 PFM，其余按位深输出 P5/P6，<see cref="PnmEncodeOptions.Ascii"/> 为 true 时输出 P2/P3</summary>
    Auto,

    /// <summary>黑白位图 PBM</summary>
    Pbm,

    /// <summary>灰度图 PGM</summary>
    Pgm,

    /// <summary>真彩色图 PPM</summary>
    Ppm,

    /// <summary>任意通道 PAM</summary>
    Pam,

    /// <summary>浮点图 PFM</summary>
    Pfm,
}

/// <summary>Netpbm 编码选项</summary>
public sealed class PnmEncodeOptions : ImageEncodeOptions
{
    /// <summary>输出格式，默认自动选择</summary>
    public PnmFormat Format { get; init; } = PnmFormat.Auto;

    /// <summary>是否使用 ASCII 编码，适用于 PBM/PGM/PPM；PAM 与 PFM 始终为二进制</summary>
    public Boolean Ascii { get; init; }

    /// <summary>采样最大值；0 表示按帧格式自动选择 255 或 65535。仅 PGM/PPM/PAM 使用，取值 1 到 65535</summary>
    public Int32 MaxValue { get; init; }
}

/// <summary>ICO/CUR 编码选项</summary>
public sealed class IcoEncodeOptions : ImageEncodeOptions
{
    /// <summary>是否输出 CUR 光标文件；默认 false 输出 ICO 图标</summary>
    public Boolean Cursor { get; init; }

    /// <summary>光标热点 X 坐标，仅 CUR 使用</summary>
    public Int32 HotspotX { get; init; }

    /// <summary>光标热点 Y 坐标，仅 CUR 使用</summary>
    public Int32 HotspotY { get; init; }
}

/// <summary>BMP 压缩方式</summary>
public enum BmpCompression
{
    /// <summary>未压缩 BI_RGB</summary>
    Rgb = 0,

    /// <summary>8 位 RLE</summary>
    Rle8 = 1,

    /// <summary>4 位 RLE</summary>
    Rle4 = 2,

    /// <summary>16 位 BI_BITFIELDS（5-6-5）</summary>
    Bitfields = 3,
}

/// <summary>BMP 编码选项</summary>
public sealed class BmpEncodeOptions : ImageEncodeOptions
{
    /// <summary>输出位深；0 表示自动（无 Alpha 24、有 Alpha 32）。可选 1/2/4/8/16/24/32</summary>
    public Int32 BitsPerPixel { get; init; }

    /// <summary>压缩方式，默认未压缩</summary>
    public BmpCompression Compression { get; init; } = BmpCompression.Rgb;

    /// <summary>是否使用 12 字节 OS/2 BITMAPCOREHEADER</summary>
    public Boolean Os2Header { get; init; }

    /// <summary>是否在 BMP 中嵌入 PNG（BI_PNG），仅支持 32 位头</summary>
    public Boolean EmbeddedPng { get; init; }
}

/// <summary>EXR 扫描线压缩方式</summary>
public enum ExrCompression
{
    /// <summary>不压缩</summary>
    None = 0,

    /// <summary>RLE 压缩，每块 1 行</summary>
    Rle = 1,

    /// <summary>ZIPS 压缩，每块 1 行</summary>
    Zips = 2,

    /// <summary>ZIP 压缩，每块 16 行</summary>
    Zip = 3,
}

/// <summary>EXR 编码选项</summary>
public sealed class ExrEncodeOptions : ImageEncodeOptions
{
    /// <summary>压缩方式，默认 ZIP</summary>
    public ExrCompression Compression { get; init; } = ExrCompression.Zip;

    /// <summary>是否写 FLOAT32 通道；默认 false 写 HALF 通道</summary>
    public Boolean Float32 { get; init; }
}

/// <summary>ANI 动画光标编码选项</summary>
public sealed class AniEncodeOptions : ImageEncodeOptions
{
    /// <summary>每帧停留毫秒数，默认 100ms；会换算为 ANI 的 1/60 秒单位</summary>
    public Int32 RateMilliseconds { get; init; } = 100;
}

/// <summary>Radiance HDR 编码选项</summary>
public sealed class HdrEncodeOptions : ImageEncodeOptions
{
    /// <summary>是否使用新式逐通道 RLE，默认 true；宽度不在 8~32767 时自动平坦写入</summary>
    public Boolean Rle { get; init; } = true;
}

/// <summary>HEIC 色度格式</summary>
public enum HeicChromaFormat
{
    /// <summary>4:2:0</summary>
    Yuv420 = 0,

    /// <summary>4:4:4（当前纯托管 HEIC 编码器不支持，传入会抛 <see cref="NotSupportedException"/>）</summary>
    Yuv444 = 1,

    /// <summary>单色</summary>
    Monochrome = 2,
}

/// <summary>HEIC 增益图</summary>
/// <remarks>按 ISO 21496-1 写入 tmap 项；增益值以 log2 表示，0 表示不放大。</remarks>
public sealed class HeicGainMap
{
    /// <summary>增益图帧，灰度或 RGBA/RGB 源</summary>
    public ImageFrame Frame { get; init; }

    /// <summary>最小增益 log2</summary>
    public Single MinLog2 { get; init; }

    /// <summary>最大增益 log2，必须大于等于 <see cref="MinLog2"/></summary>
    public Single MaxLog2 { get; init; } = 1;

    /// <summary>增益图 gamma，必须大于 0</summary>
    public Single Gamma { get; init; } = 1;

    /// <summary>SDR 基色偏移，必须大于等于 0</summary>
    public Single OffsetSdr { get; init; }

    /// <summary>HDR 基色偏移，必须大于等于 0</summary>
    public Single OffsetHdr { get; init; }
}

/// <summary>HEIC 编码选项</summary>
public sealed class HeicEncodeOptions : ImageEncodeOptions
{
    /// <summary>输出位深：0 自动（8/16 位源分别写 Main/Main 10），8 或 10</summary>
    public Int32 BitDepth { get; init; }

    /// <summary>Alpha 平面质量 0 到 100，默认跟随 <see cref="ImageEncodeOptions.Quality"/></summary>
    public Int32? AlphaQuality { get; init; }

    /// <summary>色度格式，默认 4:2:0</summary>
    public HeicChromaFormat ChromaFormat { get; init; } = HeicChromaFormat.Yuv420;

    /// <summary>grid 分块尺寸；0 表示不分块，大于 0 时按该尺寸切 tile，须为 8 的倍数且不小于 16</summary>
    public Int32 TileSize { get; init; }

    /// <summary>缩略图最大边长；0 表示不写缩略图</summary>
    public Int32 ThumbnailMaxDimension { get; init; }

    /// <summary>增益图；为空表示不写</summary>
    public HeicGainMap GainMap { get; init; }

    /// <summary>增益图编码质量 0 到 100</summary>
    public Int32 GainMapQuality { get; init; } = 90;
}

/// <summary>JPEG 2000 编码选项</summary>
public sealed class Jpeg2000EncodeOptions : ImageEncodeOptions
{
    /// <summary>是否无损编码；true 使用 5/3 可逆小波，false 使用 9/7 不可逆小波</summary>
    public Boolean Lossless { get; init; } = true;

    /// <summary>有损压缩比，仅在 <see cref="Lossless"/> 为 false 时生效；数值越大体积越小</summary>
    public Single CompressionRatio { get; init; } = 10;

    /// <summary>小波分解层数，默认 6</summary>
    public Int32 NumResolution { get; init; } = 6;

    /// <summary>是否写入 JP2 容器；false 输出裸 J2K 码流</summary>
    public Boolean UseContainer { get; init; } = true;
}

/// <summary>JPEG XL 编码选项</summary>
public sealed class JxlEncodeOptions : ImageEncodeOptions
{
    /// <summary>是否无损编码；为 true 时忽略 <see cref="Distance"/></summary>
    public Boolean Lossless { get; init; }

    /// <summary>VarDCT 距离，越小质量越高；为空时按 <see cref="ImageEncodeOptions.Quality"/> 推算</summary>
    public Single? Distance { get; init; }

    /// <summary>编码努力程度，0 到 9，默认 7</summary>
    public Int32 Effort { get; init; } = 7;
}

/// <summary>JPEG 编码选项</summary>
public sealed class JpegEncodeOptions : ImageEncodeOptions
{
    /// <summary>是否输出渐进式 JPEG</summary>
    public Boolean Progressive { get; init; }

    /// <summary>色度子采样</summary>
    public JpegSubsampling Subsampling { get; init; } = JpegSubsampling.Yuv420;
}

/// <summary>TIFF 条带压缩方式</summary>
public enum TiffCompression
{
    /// <summary>不压缩</summary>
    None = 1,

    /// <summary>LZW 压缩</summary>
    Lzw = 5,

    /// <summary>Deflate/zlib 压缩</summary>
    Deflate = 8,

    /// <summary>PackBits 游程压缩</summary>
    PackBits = 32773,
}

/// <summary>TIFF 编码选项</summary>
public sealed class TiffEncodeOptions : ImageEncodeOptions
{
    /// <summary>条带压缩方式</summary>
    public TiffCompression Compression { get; init; } = TiffCompression.None;

    /// <summary>是否输出 BigTIFF（64 位偏移）</summary>
    public Boolean BigTiff { get; init; }

    /// <summary>是否输出瓦片 TIFF</summary>
    public Boolean Tiled { get; init; }

    /// <summary>瓦片宽度，默认 256</summary>
    public Int32 TileWidth { get; init; } = 256;

    /// <summary>瓦片高度，默认 256</summary>
    public Int32 TileHeight { get; init; } = 256;
}

/// <summary>GIF 编码选项</summary>
public sealed class GifEncodeOptions : ImageEncodeOptions
{
    /// <summary>调色板颜色数</summary>
    public Int32 Colors { get; init; } = 256;

    /// <summary>是否使用抖动</summary>
    public Boolean Dither { get; init; }

    /// <summary>循环次数，0 表示无限循环</summary>
    public Int32 LoopCount { get; init; }

    /// <summary>是否输出隔行 GIF</summary>
    public Boolean Interlaced { get; init; }

    /// <summary>是否把 Alpha 小于 128 的像素写为透明色，默认 true</summary>
    public Boolean Transparent { get; init; } = true;
}

/// <summary>WebP 编码选项</summary>
public sealed class WebpEncodeOptions : ImageEncodeOptions
{
    /// <summary>是否使用无损编码，默认 true；置 false 时走 VP8 有损编码</summary>
    /// <remarks>有损模式按质量参数做 16×16 DC 预测 + 4:2:0 编码，不写 Alpha，也不支持动画。</remarks>
    public Boolean Lossless { get; init; } = true;

    /// <summary>压缩投入程度（0~9）</summary>
    /// <remarks>影响 LZ77 哈希链探测次数与预测模式候选数：0 只试 1/2/12 三个最便宜的预测模式，越大压缩率越高但编码越慢。取值不保证体积单调下降。</remarks>
    public Single Effort { get; init; } = 4;

    /// <summary>动画循环次数，0 表示无限循环</summary>
    public Int32 LoopCount { get; init; }
}

/// <summary>帧编码选项</summary>
public class ImageFrameEncodeOptions
{
    /// <summary>动画帧延时</summary>
    public TimeSpan? Duration { get; init; }

    /// <summary>GIF/APNG/WebP 处置方式</summary>
    public GifDisposalMethod? Disposal { get; init; }

    /// <summary>帧左上角 X 偏移（像素）</summary>
    public Int32 X { get; init; }

    /// <summary>帧左上角 Y 偏移（像素）</summary>
    public Int32 Y { get; init; }

    /// <summary>是否与画布混合；false 表示直接替换目标区域</summary>
    public Boolean Blend { get; init; } = true;

    /// <summary>帧元数据</summary>
    public ImageMetadata Metadata { get; init; }
}
