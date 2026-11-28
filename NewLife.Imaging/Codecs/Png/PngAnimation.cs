using System.Buffers;
using System.IO.Compression;
using System.Text;

using NewLife.Imaging.Processing;

namespace NewLife.Imaging.Codecs.Png;

/// <summary>APNG 动画容器</summary>
/// <remarks>解析 acTL/fcTL/fdAT 块，按 APNG 处置与混合规则合成完整画布；帧数据复用普通 PNG 解码器。</remarks>
internal static class PngAnimation
{
    /// <summary>动画帧与播放参数</summary>
    public sealed class AnimationData
    {
        /// <summary>完整画布帧</summary>
        public List<ImageFrame> Frames { get; } = [];

        /// <summary>各帧延时（毫秒）</summary>
        public List<Int32> Delays { get; } = [];

        /// <summary>循环次数，0 表示无限</summary>
        public Int32 LoopCount { get; set; }

        /// <summary>画布宽度</summary>
        public Int32 Width { get; set; }

        /// <summary>画布高度</summary>
        public Int32 Height { get; set; }
    }

    private sealed class Frame
    {
        public Int32 Width;
        public Int32 Height;
        public Int32 X;
        public Int32 Y;
        public Int32 DelayNum;
        public Int32 DelayDen;
        public Byte Dispose;
        public Byte Blend;
        public Boolean IsDefault;
        public Boolean HasData;
        public readonly MemoryStream Data = new();
    }

    /// <summary>检查是否为 APNG</summary>
    /// <param name="data">PNG 数据</param>
    /// <returns>包含 acTL 块时返回 true</returns>
    public static Boolean IsAnimation(ReadOnlySpan<Byte> data) => TryFindChunk(data, "acTL", out _);

    /// <summary>解析 APNG 并合成每一帧</summary>
    /// <param name="data">PNG 数据</param>
    /// <param name="pool">内部暂存缓冲使用的数组池，为空时使用共享池</param>
    /// <returns>动画数据</returns>
    public static AnimationData Decode(ReadOnlyMemory<Byte> data, ArrayPool<Byte> pool = null)
    {
        var result = Parse(data.Span, true, pool);
        if (result.Frames.Count == 0) throw new InvalidDataException("The APNG contains no frames.");

        return result;
    }

    /// <summary>读取 APNG 文件头信息</summary>
    /// <param name="data">PNG 数据</param>
    /// <param name="info">文件头信息</param>
    /// <returns>解析成功时返回 true</returns>
    public static Boolean TryReadInfo(ReadOnlySpan<Byte> data, out ImageFileInfo info)
    {
        info = null;
        try
        {
            var result = Parse(data, false);
            if (result.Width <= 0 || result.Height <= 0 || result.Frames.Count == 0) return false;

            info = new ImageFileInfo(result.Width, result.Height, "PNG", result.Frames.Count);
            return true;
        }
        catch (Exception ex) when (ex is InvalidDataException || ex is ArgumentException || ex is IndexOutOfRangeException || ex is OverflowException)
        {
            return false;
        }
    }

    /// <summary>读取 APNG 动画元数据</summary>
    /// <param name="data">PNG 数据</param>
    /// <param name="metadata">元数据</param>
    /// <returns>解析成功时返回 true</returns>
    public static Boolean TryReadMetadata(ReadOnlySpan<Byte> data, out ImageMetadata metadata)
    {
        metadata = null;
        try
        {
            var result = Parse(data, false);
            if (result.Frames.Count == 0) return false;

            metadata = new ImageMetadata
            {
                FrameCount = result.Frames.Count,
                FrameDelays = [.. result.Delays],
                LoopCount = result.LoopCount,
            };
            return true;
        }
        catch (Exception ex) when (ex is InvalidDataException || ex is ArgumentException || ex is IndexOutOfRangeException || ex is OverflowException)
        {
            return false;
        }
    }

    /// <summary>编码 APNG</summary>
    /// <param name="codec">PNG 编码器</param>
    /// <param name="frames">帧列表</param>
    /// <param name="delays">各帧延时（毫秒）</param>
    /// <param name="loopCount">循环次数，0 表示无限</param>
    /// <param name="writer">目标写入器</param>
    public static void Encode(PngCodec codec, IReadOnlyList<ImageFrame> frames, IReadOnlyList<Int32> delays, Int32 loopCount, IBufferWriter<Byte> writer)
        => Encode(codec, frames, delays, loopCount, writer, null);

    /// <summary>编码 APNG，支持逐帧偏移、混合与处置方式</summary>
    /// <param name="codec">PNG 编码器</param>
    /// <param name="frames">帧列表</param>
    /// <param name="delays">各帧延时（毫秒）</param>
    /// <param name="loopCount">循环次数，0 表示无限</param>
    /// <param name="writer">目标写入器</param>
    /// <param name="frameOptions">逐帧选项，可为空</param>
    /// <param name="compressionLevel">Deflate 压缩级别</param>
    public static void Encode(PngCodec codec, IReadOnlyList<ImageFrame> frames, IReadOnlyList<Int32> delays, Int32 loopCount, IBufferWriter<Byte> writer, IReadOnlyList<ImageFrameEncodeOptions> frameOptions, CompressionLevel compressionLevel = CompressionLevel.Optimal)
    {
        if (frames == null) throw new ArgumentNullException(nameof(frames));
        if (frames.Count == 0) throw new ArgumentException("At least one frame is required.", nameof(frames));

        var width = frames[0].Width;
        var height = frames[0].Height;
        var frameData = new List<Byte[]>(frames.Count);
        Byte[] ihdr = null;
        for (var index = 0; index < frames.Count; index++)
        {
            var frame = frames[index] ?? throw new ArgumentException("The frame list contains a null frame.", nameof(frames));
            var options = frameOptions != null && index < frameOptions.Count ? frameOptions[index] : null;
            var left = options?.X ?? 0;
            var top = options?.Y ?? 0;
            if (left < 0 || top < 0 || (Int64)left + frame.Width > width || (Int64)top + frame.Height > height)
                throw new ArgumentException("The APNG frame exceeds the canvas.", nameof(frames));
            if (index == 0 && (frame.Width != width || frame.Height != height || left != 0 || top != 0))
                throw new ArgumentException("The first APNG frame must cover the canvas.", nameof(frames));

            var png = codec.EncodePng(ImageProcessor.Convert(frame, PixelFormat.Rgba32), compressionLevel);
            if (!PngShared.HasSignature(png)) throw new InvalidDataException("The encoded APNG frame is not a PNG.");
            var offset = 8;
            using var idat = new MemoryStream();
            var hasIdat = false;
            while (PngShared.TryReadChunkSpan(png, ref offset, out var type, out var payload))
            {
                if (type == "IHDR") ihdr ??= payload.ToArray();
                if (type == "IDAT")
                {
                    StreamCompat.Write(idat, payload);
                    hasIdat = true;
                }
            }
            if (!hasIdat) throw new InvalidDataException("The APNG frame has no image data.");
            frameData.Add(idat.ToArray());
        }
        if (ihdr == null || frameData.Count == 0) throw new InvalidDataException("The APNG frame has no image data.");

        using var buffer = new CodecBufferWriter();
        buffer.Write(PngShared.Signature);
        PngShared.WriteChunk(buffer, PngShared.IhdrType, ihdr);

        var actl = new Byte[8];
        WriteBE32(actl, 0, frames.Count);
        WriteBE32(actl, 4, Math.Max(0, loopCount));
        PngShared.WriteChunk(buffer, "acTL"u8, actl);

        var sequence = 0;
        var first = true;
        for (var i = 0; i < frames.Count; i++)
        {
            var delay = i < delays.Count ? delays[i] : 100;
            var options = frameOptions != null && i < frameOptions.Count ? frameOptions[i] : null;
            var left = options?.X ?? 0;
            var top = options?.Y ?? 0;
            var dispose = options?.Disposal switch
            {
                GifDisposalMethod.Background => 1,
                GifDisposalMethod.Previous => 2,
                _ => 0,
            };
            var blend = options?.Blend == false ? 0 : 1;
            var fctl = BuildFctl(sequence++, frames[i].Width, frames[i].Height, left, top, delay, dispose, blend);
            PngShared.WriteChunk(buffer, "fcTL"u8, fctl);

            if (first)
            {
                PngShared.WriteChunk(buffer, PngShared.IdatType, frameData[i]);
                first = false;
            }
            else
            {
                var fdat = new Byte[4 + frameData[i].Length];
                WriteBE32(fdat, 0, sequence++);
                frameData[i].CopyTo(fdat, 4);
                PngShared.WriteChunk(buffer, "fdAT"u8, fdat);
            }
        }

        PngShared.WriteChunk(buffer, PngShared.IendType, []);
        writer.WriteBytes(buffer.WrittenSpan);
    }

    private static AnimationData Parse(ReadOnlySpan<Byte> data, Boolean decodePixels, ArrayPool<Byte> pool = null)
    {
        if (!PngShared.HasSignature(data)) throw new InvalidDataException("The PNG signature is invalid.");

        var result = new AnimationData();
        Byte[] ihdr = null;
        Byte[] plte = null;
        Byte[] trns = null;
        var foundAnimation = false;
        var frames = new List<Frame>();
        Frame current = null;
        var seenIdat = false;

        var offset = 8;
        while (PngShared.TryReadChunkSpan(data, ref offset, out var type, out var payload))
        {
            switch (type)
            {
                case "IHDR":
                    if (payload.Length < 13) throw new InvalidDataException("The PNG IHDR chunk is truncated.");
                    ihdr = payload.ToArray();
                    result.Width = (Int32)PngShared.ReadBE32(payload, 0);
                    result.Height = (Int32)PngShared.ReadBE32(payload, 4);
                    break;

                case "PLTE":
                    plte = payload.ToArray();
                    break;

                case "tRNS":
                    trns = payload.ToArray();
                    break;

                case "acTL":
                    if (payload.Length < 8) throw new InvalidDataException("The APNG acTL chunk is truncated.");
                    foundAnimation = true;
                    result.LoopCount = (Int32)PngShared.ReadBE32(payload, 4);
                    break;

                case "fcTL":
                    if (current != null && current.HasData) frames.Add(current);
                    current = ParseFctl(payload);
                    if (!seenIdat) current.IsDefault = true;
                    break;

                case "IDAT":
                    seenIdat = true;
                    if (current != null && current.IsDefault)
                    {
                        StreamCompat.Write(current.Data, payload);
                        current.HasData = true;
                    }
                    break;

                case "fdAT":
                    if (current == null || payload.Length < 4) throw new InvalidDataException("The APNG fdAT chunk is invalid.");
                    StreamCompat.Write(current.Data, payload.Slice(4));
                    current.HasData = true;
                    break;
            }
        }

        if (current != null && current.HasData) frames.Add(current);
        if (!foundAnimation || frames.Count == 0) throw new InvalidDataException("The APNG animation data is missing.");
        if (result.Width <= 0 || result.Height <= 0) throw new InvalidDataException("The APNG canvas size is missing.");

        var canvas = decodePixels ? new ImageFrame(result.Width, result.Height, PixelFormat.Rgba32) : null;
        foreach (var frame in frames)
        {
            if (frame.X < 0 || frame.Y < 0 || frame.Width <= 0 || frame.Height <= 0 || frame.X + frame.Width > result.Width || frame.Y + frame.Height > result.Height)
                throw new InvalidDataException("The APNG frame exceeds the canvas.");

            result.Delays.Add(GetDelay(frame));
            if (!decodePixels)
            {
                result.Frames.Add(null!);
                continue;
            }

            if (ihdr == null) throw new InvalidDataException("The PNG IHDR chunk is missing.");
            var frameImage = PngDecoder.Decode(BuildFramePng(ihdr, plte, trns, frame), null, null, pool);
            var source = ImageProcessor.Convert(frameImage, PixelFormat.Rgba32);
            var previous = frame.Dispose == 2 ? canvas.Clone() : null;
            Composite(canvas, source, frame.X, frame.Y, frame.Blend == 1);
            result.Frames.Add(canvas.Clone());

            if (frame.Dispose == 1) Clear(canvas, frame.X, frame.Y, frame.Width, frame.Height);
            else if (frame.Dispose == 2) canvas = previous;
        }

        return result;
    }

    private static Frame ParseFctl(ReadOnlySpan<Byte> payload)
    {
        if (payload.Length < 26) throw new InvalidDataException("The APNG fcTL chunk is truncated.");

        return new Frame
        {
            Width = (Int32)PngShared.ReadBE32(payload, 4),
            Height = (Int32)PngShared.ReadBE32(payload, 8),
            X = (Int32)PngShared.ReadBE32(payload, 12),
            Y = (Int32)PngShared.ReadBE32(payload, 16),
            DelayNum = payload[20] << 8 | payload[21],
            DelayDen = payload[22] << 8 | payload[23],
            Dispose = payload[24],
            Blend = payload[25],
        };
    }

    private static Int32 GetDelay(Frame frame)
    {
        var denominator = frame.DelayDen == 0 ? 100 : frame.DelayDen;

        return (Int32)Math.Max(0, Math.Min(Int32.MaxValue, (Int64)frame.DelayNum * 1000 / denominator));
    }

    private static Byte[] BuildFramePng(Byte[] ihdr, Byte[] plte, Byte[] trns, Frame frame)
    {
        var header = (Byte[])ihdr.Clone();
        WriteBE32(header, 0, frame.Width);
        WriteBE32(header, 4, frame.Height);

        using var buffer = new CodecBufferWriter();
        buffer.Write(PngShared.Signature);
        PngShared.WriteChunk(buffer, PngShared.IhdrType, header);
        if (plte != null) PngShared.WriteChunk(buffer, "PLTE"u8, plte);
        if (trns != null) PngShared.WriteChunk(buffer, "tRNS"u8, trns);
        PngShared.WriteChunk(buffer, PngShared.IdatType, frame.Data.ToArray());
        PngShared.WriteChunk(buffer, PngShared.IendType, []);

        return buffer.ToArray();
    }

    private static void Composite(ImageFrame canvas, ImageFrame source, Int32 x, Int32 y, Boolean blend)
    {
        for (var row = 0; row < source.Height; row++)
        {
            var src = source.GetRowSpan(row);
            var dst = canvas.GetRowSpan(y + row);
            for (var col = 0; col < source.Width; col++)
            {
                var s = col * 4;
                var d = (x + col) * 4;
                var alpha = src[s + 3];
                if (!blend || alpha == 255)
                {
                    dst[d] = src[s];
                    dst[d + 1] = src[s + 1];
                    dst[d + 2] = src[s + 2];
                    dst[d + 3] = alpha;
                }
                else if (alpha != 0)
                {
                    var inverse = 255 - alpha;
                    dst[d] = (Byte)((src[s] * alpha + dst[d] * inverse + 127) / 255);
                    dst[d + 1] = (Byte)((src[s + 1] * alpha + dst[d + 1] * inverse + 127) / 255);
                    dst[d + 2] = (Byte)((src[s + 2] * alpha + dst[d + 2] * inverse + 127) / 255);
                    dst[d + 3] = (Byte)Math.Min(255, alpha + dst[d + 3] * inverse / 255);
                }
            }
        }
    }

    private static void Clear(ImageFrame canvas, Int32 x, Int32 y, Int32 width, Int32 height)
    {
        for (var row = 0; row < height; row++)
        {
            var data = canvas.GetRowSpan(y + row);
            for (var col = 0; col < width; col++)
            {
                var offset = (x + col) * 4;
                data[offset] = 0;
                data[offset + 1] = 0;
                data[offset + 2] = 0;
                data[offset + 3] = 0;
            }
        }
    }

    private static Byte[] BuildFctl(Int32 sequence, Int32 width, Int32 height, Int32 left, Int32 top, Int32 delay, Int32 dispose, Int32 blend)
    {
        var data = new Byte[26];
        WriteBE32(data, 0, sequence);
        WriteBE32(data, 4, width);
        WriteBE32(data, 8, height);
        WriteBE32(data, 12, left);
        WriteBE32(data, 16, top);
        var delayNum = Math.Max(0, Math.Min(UInt16.MaxValue, delay));
        data[20] = (Byte)(delayNum >> 8);
        data[21] = (Byte)delayNum;
        data[22] = 0x03;
        data[23] = 0xE8;
        data[24] = (Byte)dispose;
        data[25] = (Byte)blend;
        return data;
    }

    private static Boolean TryFindChunk(ReadOnlySpan<Byte> data, String type, out ReadOnlySpan<Byte> payload)
    {
        payload = default;
        if (!PngShared.HasSignature(data)) return false;

        var offset = 8;
        while (offset + 12 <= data.Length)
        {
            var length = (Int32)PngShared.ReadBE32(data, offset);
            if (length < 0 || offset + 12L + length > data.Length) return false;

            var current = Encoding.ASCII.GetString(data.Slice(offset + 4, 4).ToArray());
            if (current == type)
            {
                payload = data.Slice(offset + 8, length);
                return true;
            }
            offset += 12 + length;
        }

        return false;
    }

    private static void WriteBE32(Byte[] data, Int32 offset, Int32 value)
    {
        data[offset] = (Byte)(value >> 24);
        data[offset + 1] = (Byte)(value >> 16);
        data[offset + 2] = (Byte)(value >> 8);
        data[offset + 3] = (Byte)value;
    }
}
