using System.Buffers;

namespace NewLife.Imaging.Codecs.WebP;

/// <summary>WebP 动画容器</summary>
/// <remarks>解析 VP8X/ANIM/ANMF 容器，按帧合成完整画布；支持 VP8L 无损帧与 VP8 有损帧。</remarks>
internal static class WebPAnimation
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

    private sealed class FrameHeader
    {
        public Int32 X;
        public Int32 Y;
        public Int32 Width;
        public Int32 Height;
        public Int32 Duration;
        public Boolean Dispose;
        public Boolean Blend;
    }

    /// <summary>解析动画并合成每一帧</summary>
    /// <param name="data">WebP 数据</param>
    /// <returns>动画数据</returns>
    public static AnimationData Decode(ReadOnlyMemory<Byte> data)
    {
        var result = Parse(data.Span, true);
        if (result.Frames.Count == 0) throw new InvalidDataException("The animated WebP contains no frames.");

        return result;
    }

    /// <summary>只读取动画画布与帧数，不解码像素</summary>
    /// <param name="data">WebP 数据</param>
    /// <param name="info">文件头信息</param>
    /// <returns>解析成功时返回 true</returns>
    public static Boolean TryReadInfo(ReadOnlySpan<Byte> data, out ImageFileInfo info)
    {
        info = null;
        try
        {
            var result = Parse(data, false);
            if (result.Width <= 0 || result.Height <= 0) return false;

            info = new ImageFileInfo(result.Width, result.Height, "WEBP", result.Frames.Count);
            return true;
        }
        catch (Exception ex) when (ex is InvalidDataException || ex is ArgumentException || ex is IndexOutOfRangeException || ex is OverflowException)
        {
            return false;
        }
    }

    /// <summary>读取动画帧延时、循环次数与帧数</summary>
    /// <param name="data">WebP 数据</param>
    /// <param name="metadata">解析得到的元数据</param>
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

    /// <summary>编码动画</summary>
    /// <param name="codec">WebP 编码器</param>
    /// <param name="frames">帧列表</param>
    /// <param name="delays">各帧延时（毫秒）</param>
    /// <param name="loopCount">循环次数，0 表示无限</param>
    /// <param name="writer">目标写入器</param>
    /// <param name="metadata">元数据，可为空</param>
    public static void Encode(WebPCodec codec, IReadOnlyList<ImageFrame> frames, IReadOnlyList<Int32> delays, Int32 loopCount, IBufferWriter<Byte> writer, ImageMetadata metadata = null)
        => Encode(codec, frames, delays, loopCount, writer, null, metadata);

    /// <summary>编码动画，支持逐帧偏移、混合与处置方式</summary>
    /// <param name="codec">WebP 编码器</param>
    /// <param name="frames">帧列表</param>
    /// <param name="delays">各帧延时（毫秒）</param>
    /// <param name="loopCount">循环次数，0 表示无限</param>
    /// <param name="writer">目标写入器</param>
    /// <param name="frameOptions">逐帧选项，可为空</param>
    /// <param name="metadata">元数据，可为空</param>
    public static void Encode(WebPCodec codec, IReadOnlyList<ImageFrame> frames, IReadOnlyList<Int32> delays, Int32 loopCount, IBufferWriter<Byte> writer, IReadOnlyList<ImageFrameEncodeOptions> frameOptions, ImageMetadata metadata = null)
        => Encode(codec, frames, delays, loopCount, writer, frameOptions, null, metadata);

    /// <summary>编码动画，支持逐帧偏移、混合、处置方式与有损/无损选择</summary>
    /// <param name="codec">WebP 编码器</param>
    /// <param name="frames">帧列表</param>
    /// <param name="delays">各帧延时（毫秒）</param>
    /// <param name="loopCount">循环次数，0 表示无限</param>
    /// <param name="writer">目标写入器</param>
    /// <param name="frameOptions">逐帧选项，可为空</param>
    /// <param name="encodeOptions">编码选项，可为空（默认无损）</param>
    /// <param name="metadata">元数据，可为空</param>
    public static void Encode(WebPCodec codec, IReadOnlyList<ImageFrame> frames, IReadOnlyList<Int32> delays, Int32 loopCount, IBufferWriter<Byte> writer, IReadOnlyList<ImageFrameEncodeOptions> frameOptions, WebpEncodeOptions encodeOptions, ImageMetadata metadata = null)
    {
        if (frames == null) throw new ArgumentNullException(nameof(frames));
        if (frames.Count == 0) throw new ArgumentException("At least one frame is required.", nameof(frames));

        var width = frames[0].Width;
        var height = frames[0].Height;
        if (width > 16_777_216 || height > 16_777_216) throw new ArgumentOutOfRangeException(nameof(frames), "The WebP canvas is too large.");

        using var extra = WebPEncoder.BuildMetadataChunks(metadata);
        using var body = new CodecBufferWriter(width * height);
        WriteChunkHeader(body, "VP8X", 10);
        var flags = 0x12; // animation + alpha
        if (metadata?.IccProfile is { Length: > 0 }) flags |= 0x20;
        if (metadata?.Exif is { Length: > 0 }) flags |= 0x08;
        if (metadata?.Xmp is { Length: > 0 }) flags |= 0x04;
        body.WriteByte((Byte)flags);
        body.WriteByte(0);
        body.WriteByte(0);
        body.WriteByte(0);
        WriteU24(body, width - 1);
        WriteU24(body, height - 1);

        WriteChunkHeader(body, "ANIM", 6);
        body.WriteByte(0);
        body.WriteByte(0);
        body.WriteByte(0);
        body.WriteByte(0);
        var loops = Math.Max(0, Math.Min(UInt16.MaxValue, loopCount));
        body.WriteByte((Byte)loops);
        body.WriteByte((Byte)(loops >> 8));

        for (var i = 0; i < frames.Count; i++)
        {
            var frame = frames[i] ?? throw new ArgumentException("The frame list contains a null frame.", nameof(frames));
            var options = frameOptions != null && i < frameOptions.Count ? frameOptions[i] : null;
            var left = options?.X ?? 0;
            var top = options?.Y ?? 0;
            if (left < 0 || top < 0 || (Int64)left + frame.Width > width || (Int64)top + frame.Height > height)
                throw new ArgumentException("The WebP frame exceeds the canvas.", nameof(frames));
            if ((left & 1) != 0 || (top & 1) != 0)
                throw new ArgumentException("WebP frame offsets must be even.", nameof(frames));
            if (i == 0 && (frame.Width != width || frame.Height != height || left != 0 || top != 0))
                throw new ArgumentException("The first WebP frame must cover the canvas.", nameof(frames));

            var duration = i < delays.Count ? delays[i] : 100;
            duration = Math.Max(0, Math.Min(0xFFFFFF, duration));
            var lossless = encodeOptions?.Lossless ?? true;
            var frameData = lossless ? codec.Encode(frame, 90).AsSpan(12) : codec.EncodeLossyChunks(frame, encodeOptions?.Quality ?? 90).AsSpan();
            if (frameData.Length < 8) throw new InvalidDataException("The encoded WebP frame is truncated.");

            var dispose = options?.Disposal switch
            {
                GifDisposalMethod.Background => 1,
                GifDisposalMethod.Previous => throw new NotSupportedException("WebP animation does not support restoring the previous frame."),
                _ => 0,
            };
            var blend = options?.Blend == false ? 1 : 0;

            var chunk = frameData;
            WriteChunkHeader(body, "ANMF", 16 + chunk.Length);
            WriteU24(body, left / 2);
            WriteU24(body, top / 2);
            WriteU24(body, frame.Width - 1);
            WriteU24(body, frame.Height - 1);
            WriteU24(body, duration);
            body.WriteByte((Byte)(dispose | blend << 1));
            body.Write(chunk);
        }

        if (extra != null) body.Write(extra.WrittenSpan);

        var header = writer.GetSpan(12);
        header[0] = (Byte)'R';
        header[1] = (Byte)'I';
        header[2] = (Byte)'F';
        header[3] = (Byte)'F';
        WriteLE32(header, 4, 4 + body.Length);
        header[8] = (Byte)'W';
        header[9] = (Byte)'E';
        header[10] = (Byte)'B';
        header[11] = (Byte)'P';
        writer.Advance(12);
        writer.WriteBytes(body.WrittenSpan);
    }

    private static AnimationData Parse(ReadOnlySpan<Byte> data, Boolean decodePixels)
    {
        if (data.Length < 20) throw new InvalidDataException("The WebP header is truncated.");
        if (data[0] != 'R' || data[1] != 'I' || data[2] != 'F' || data[3] != 'F') throw new InvalidDataException("The WebP RIFF signature is invalid.");
        if (data[8] != 'W' || data[9] != 'E' || data[10] != 'B' || data[11] != 'P') throw new InvalidDataException("The WebP signature is invalid.");

        var riffSize = ReadLE32(data, 4);
        if (riffSize < 4 || 8L + riffSize > data.Length) throw new InvalidDataException("The WebP RIFF size is invalid.");
        var end = 8 + riffSize;
        var result = new AnimationData();
        var position = 12;
        var foundAnimation = false;
        var background = new Byte[4];
        var canvas = (ImageFrame)null;

        while (position + 8 <= end)
        {
            var id = GetFourCc(data, position);
            var length = ReadLE32(data, position + 4);
            if (length < 0 || position + 8L + length > end) throw new InvalidDataException($"The WebP chunk {id} is truncated.");

            var payload = data.Slice(position + 8, length);
            switch (id)
            {
                case "VP8X":
                    if (payload.Length < 10) throw new InvalidDataException("The WebP VP8X chunk is truncated.");
                    result.Width = ReadU24(payload, 4) + 1;
                    result.Height = ReadU24(payload, 7) + 1;
                    break;

                case "ANIM":
                    if (payload.Length < 6) throw new InvalidDataException("The WebP ANIM chunk is truncated.");
                    background[0] = payload[2];
                    background[1] = payload[1];
                    background[2] = payload[0];
                    background[3] = payload[3];
                    result.LoopCount = payload[4] | payload[5] << 8;
                    foundAnimation = true;
                    break;

                case "ANMF":
                    if (!foundAnimation) throw new InvalidDataException("The WebP ANMF chunk appears before ANIM.");
                    if (payload.Length < 16) throw new InvalidDataException("The WebP ANMF chunk is truncated.");

                    var frame = ReadFrameHeader(payload);
                    if (result.Width <= 0 || result.Height <= 0) throw new InvalidDataException("The WebP canvas size is missing.");
                    if (frame.X < 0 || frame.Y < 0 || frame.Width <= 0 || frame.Height <= 0 || frame.X + frame.Width > result.Width || frame.Y + frame.Height > result.Height)
                        throw new InvalidDataException("The WebP animation frame exceeds the canvas.");

                    result.Delays.Add(frame.Duration);
                    if (!decodePixels)
                    {
                        result.Frames.Add(null);
                        break;
                    }

                    canvas ??= CreateCanvas(result.Width, result.Height, background);
                    var source = DecodeFrameChunk(payload.Slice(16));
                    if (source.Width != frame.Width || source.Height != frame.Height)
                        throw new InvalidDataException("The WebP animation frame size does not match its header.");

                    Composite(canvas, source, frame.X, frame.Y, frame.Blend);
                    result.Frames.Add(canvas.Clone());

                    if (frame.Dispose) Clear(canvas, frame.X, frame.Y, frame.Width, frame.Height, background);
                    break;
            }

            position += 8 + length + (length & 1);
        }

        if (decodePixels && foundAnimation && canvas == null) throw new InvalidDataException("The animated WebP contains no frames.");
        if (decodePixels && !foundAnimation)
        {
            // 静态 VP8L 也走统一帧读取器
            var still = WebPDecoder.Decode(data.ToArray());
            result.Width = still.Width;
            result.Height = still.Height;
            result.Frames.Add(still);
            result.Delays.Add(0);
        }

        return result;
    }

    private static FrameHeader ReadFrameHeader(ReadOnlySpan<Byte> payload) => new()
    {
        X = ReadU24(payload, 0) * 2,
        Y = ReadU24(payload, 3) * 2,
        Width = ReadU24(payload, 6) + 1,
        Height = ReadU24(payload, 9) + 1,
        Duration = ReadU24(payload, 12),
        Dispose = (payload[15] & 1) != 0,
        Blend = (payload[15] & 2) == 0,
    };

    private static ImageFrame DecodeFrameChunk(ReadOnlySpan<Byte> data)
    {
        ImageFrame frame = null;
        var hasAlpha = false;
        ReadOnlySpan<Byte> alpha = default;
        var position = 0;
        while (position + 8 <= data.Length)
        {
            var id = GetFourCc(data, position);
            var length = ReadLE32(data, position + 4);
            if (length < 0 || position + 8L + length > data.Length) throw new InvalidDataException("The WebP animation frame chunk is truncated.");
            if (id == "VP8L")
            {
                frame = WebPDecoder.DecodeChunk(data.Slice(position, 8 + length + (length & 1)));
            }
            else if (id == "VP8 ")
            {
                frame = Vp8Decoder.Decode(data.Slice(position + 8, length));
            }
            else if (id == "ALPH")
            {
                hasAlpha = true;
                alpha = data.Slice(position + 8, length);
            }

            position += 8 + length + (length & 1);
        }

        if (frame == null) throw new NotSupportedException("Only VP8 and VP8L frames are supported in animated WebP.");
        if (hasAlpha) WebPDecoder.ApplyAlpha(frame, alpha);

        return frame;
    }

    private static ImageFrame CreateCanvas(Int32 width, Int32 height, Byte[] background)
    {
        var canvas = new ImageFrame(width, height, PixelFormat.Rgba32);
        Clear(canvas, 0, 0, width, height, background);

        return canvas;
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

    private static void Clear(ImageFrame canvas, Int32 x, Int32 y, Int32 width, Int32 height, Byte[] background)
    {
        for (var row = 0; row < height; row++)
        {
            var data = canvas.GetRowSpan(y + row);
            for (var col = 0; col < width; col++)
            {
                var offset = (x + col) * 4;
                data[offset] = background[0];
                data[offset + 1] = background[1];
                data[offset + 2] = background[2];
                data[offset + 3] = background[3];
            }
        }
    }

    private static void WriteChunkHeader(CodecBufferWriter writer, String id, Int32 length)
    {
        writer.WriteByte((Byte)id[0]);
        writer.WriteByte((Byte)id[1]);
        writer.WriteByte((Byte)id[2]);
        writer.WriteByte((Byte)id[3]);
        WriteLE32(writer.GetSpan(4), 0, length);
        writer.Advance(4);
    }

    private static void WriteU24(CodecBufferWriter writer, Int32 value)
    {
        writer.WriteByte((Byte)value);
        writer.WriteByte((Byte)(value >> 8));
        writer.WriteByte((Byte)(value >> 16));
    }

    private static void WriteLE32(Span<Byte> buffer, Int32 offset, Int32 value)
    {
        buffer[offset] = (Byte)value;
        buffer[offset + 1] = (Byte)(value >> 8);
        buffer[offset + 2] = (Byte)(value >> 16);
        buffer[offset + 3] = (Byte)(value >> 24);
    }

    private static String GetFourCc(ReadOnlySpan<Byte> data, Int32 offset) => new([(Char)data[offset], (Char)data[offset + 1], (Char)data[offset + 2], (Char)data[offset + 3]]);

    private static Int32 ReadU24(ReadOnlySpan<Byte> data, Int32 offset)
    {
        if (offset + 3 > data.Length) throw new InvalidDataException("The WebP data is truncated.");
        return data[offset] | data[offset + 1] << 8 | data[offset + 2] << 16;
    }

    private static Int32 ReadLE32(ReadOnlySpan<Byte> data, Int32 offset)
    {
        if (offset + 4 > data.Length) throw new InvalidDataException("The WebP data is truncated.");
        return data[offset] | data[offset + 1] << 8 | data[offset + 2] << 16 | data[offset + 3] << 24;
    }
}
