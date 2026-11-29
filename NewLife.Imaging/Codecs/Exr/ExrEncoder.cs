using System.Buffers;
using System.Runtime.InteropServices;
using System.Text;

using NewLife.Imaging.Codecs.Png;
using NewLife.Imaging.Processing;

namespace NewLife.Imaging.Codecs.Exr;

/// <summary>OpenEXR 扫描线编码器</summary>
/// <remarks>
/// 写出单部件扫描线 EXR，支持 NONE/RLE/ZIPS/ZIP 压缩与 HALF/FLOAT32 通道。
/// 通道固定为 R/G/B/A，输出 RGBA 浮点数据。
/// </remarks>
internal static class ExrEncoder
{
    private static readonly Byte[] _magic = [0x76, 0x2F, 0x31, 0x01];
    private static readonly String[] _channelNames = ["R", "G", "B", "A"];

    /// <summary>编码图像帧为 EXR</summary>
    /// <param name="frame">图像帧</param>
    /// <param name="writer">目标写入器</param>
    /// <param name="options">编码选项</param>
    public static void Encode(ImageFrame frame, IBufferWriter<Byte> writer, ExrEncodeOptions options = null)
    {
        if (frame == null) throw new ArgumentNullException(nameof(frame));
        if (writer == null) throw new ArgumentNullException(nameof(writer));
        if (frame.Width <= 0 || frame.Height <= 0) throw new ArgumentOutOfRangeException(nameof(frame));

        var compression = options?.Compression ?? ExrCompression.Zip;
        var float32 = options?.Float32 == true;
        var image = frame.Format == PixelFormat.RgbaFloat32 ? frame : ImageProcessor.Convert(frame, PixelFormat.RgbaFloat32);
        var width = image.Width;
        var height = image.Height;
        var bytesPerSample = float32 ? 4 : 2;
        var linesPerBlock = compression == ExrCompression.Zip ? 16 : 1;
        var blockCount = (height + linesPerBlock - 1) / linesPerBlock;

        var header = BuildHeader(width, height, compression, float32);
        var chunks = new List<Byte[]>(blockCount);
        for (var block = 0; block < blockCount; block++)
        {
            var y = block * linesPerBlock;
            var lines = Math.Min(linesPerBlock, height - y);
            chunks.Add(BuildChunk(image, y, lines, width, bytesPerSample, float32, compression));
        }

        writer.WriteBytes(header);

        var offset = header.Length + blockCount * 8L;
        foreach (var chunk in chunks)
        {
            WriteLE64(writer, offset);
            offset += chunk.Length;
        }

        foreach (var chunk in chunks) writer.WriteBytes(chunk);
    }

    private static Byte[] BuildHeader(Int32 width, Int32 height, ExrCompression compression, Boolean float32)
    {
        using var header = new CodecBufferWriter(512);
        header.WriteBytes(_magic);

        Span<Byte> version = stackalloc Byte[4];
        WriteLE32(version, 0, 2);
        header.WriteBytes(version);

        WriteAttribute(header, "channels", "chlist", BuildChannels(float32));
        WriteAttribute(header, "compression", "compression", [(Byte)compression]);
        WriteAttribute(header, "dataWindow", "box2i", BuildBox(width, height));
        WriteAttribute(header, "displayWindow", "box2i", BuildBox(width, height));
        WriteAttribute(header, "lineOrder", "lineOrder", [0]);
        WriteAttribute(header, "pixelAspectRatio", "float", BuildFloat(1f));
        WriteAttribute(header, "screenWindowCenter", "v2f", BuildFloatPair(0f, 0f));
        WriteAttribute(header, "screenWindowWidth", "float", BuildFloat(1f));
        header.WriteBytes([0]);

        return header.ToArray();
    }

    private static Byte[] BuildChannels(Boolean float32)
    {
        using var buffer = new CodecBufferWriter(128);
        foreach (var name in _channelNames)
        {
            buffer.WriteBytes(Encoding.ASCII.GetBytes(name));
            buffer.WriteBytes([0]);

            Span<Byte> channel = stackalloc Byte[16];
            channel.Clear();
            WriteLE32(channel, 0, float32 ? 2 : 1);
            WriteLE32(channel, 8, 1);
            WriteLE32(channel, 12, 1);
            buffer.WriteBytes(channel);
        }
        buffer.WriteBytes([0]);

        return buffer.ToArray();
    }

    private static Byte[] BuildBox(Int32 width, Int32 height)
    {
        var box = new Byte[16];
        WriteLE32(box, 0, 0);
        WriteLE32(box, 4, 0);
        WriteLE32(box, 8, width - 1);
        WriteLE32(box, 12, height - 1);

        return box;
    }

    private static Byte[] BuildFloat(Single value)
    {
        var data = new Byte[4];
        MemoryMarshal.Write(data, ref value);

        return data;
    }

    private static Byte[] BuildFloatPair(Single x, Single y)
    {
        var data = new Byte[8];
        MemoryMarshal.Write(data.AsSpan(0, 4), ref x);
        MemoryMarshal.Write(data.AsSpan(4, 4), ref y);

        return data;
    }

    private static void WriteAttribute(IBufferWriter<Byte> writer, String name, String type, ReadOnlySpan<Byte> value)
    {
        writer.WriteBytes(Encoding.ASCII.GetBytes(name));
        writer.WriteBytes([0]);
        writer.WriteBytes(Encoding.ASCII.GetBytes(type));
        writer.WriteBytes([0]);
        WriteLE32(writer, value.Length);
        writer.WriteBytes(value);
    }

    private static Byte[] BuildChunk(ImageFrame image, Int32 y, Int32 lines, Int32 width, Int32 bytesPerSample, Boolean float32, ExrCompression compression)
    {
        var raw = new Byte[lines * width * _channelNames.Length * bytesPerSample];
        var pixels = image.GetPixelSpan();
        var index = 0;
        for (var channel = 0; channel < _channelNames.Length; channel++)
        {
            for (var line = 0; line < lines; line++)
            {
                var sourceRow = pixels.Slice((y + line) * image.Stride, width * 16);
                for (var x = 0; x < width; x++)
                {
                    var value = MemoryMarshal.Read<Single>(sourceRow.Slice(x * 16 + channel * 4, 4));
                    if (float32)
                    {
                        MemoryMarshal.Write(raw.AsSpan(index, 4), ref value);
                        index += 4;
                    }
                    else
                    {
                        var half = ToHalf(value);
                        raw[index++] = (Byte)half;
                        raw[index++] = (Byte)(half >> 8);
                    }
                }
            }
        }

        var payload = compression switch
        {
            ExrCompression.None => raw,
            ExrCompression.Rle => EncodeRle(Predict(raw)),
            _ => PngShared.CompressZlib(Predict(raw)),
        };

        var chunk = new Byte[8 + payload.Length];
        WriteLE32(chunk, 0, y);
        WriteLE32(chunk, 4, payload.Length);
        payload.CopyTo(chunk, 8);

        return chunk;
    }

    /// <summary>还原 EXR 的预测差分与奇偶交织（解码的逆过程）</summary>
    private static Byte[] Predict(Byte[] data)
    {
        var result = new Byte[data.Length];
        var half = (data.Length + 1) / 2;
        for (var i = 0; i < data.Length; i++)
        {
            if ((i & 1) == 0)
                result[i / 2] = data[i];
            else
                result[half + i / 2] = data[i];
        }

        for (var i = result.Length - 1; i > 0; i--) result[i] = (Byte)(result[i] - result[i - 1] + 128);

        return result;
    }

    private static Byte[] EncodeRle(ReadOnlySpan<Byte> data)
    {
        using var output = new CodecBufferWriter(data.Length + 16);
        var position = 0;
        while (position < data.Length)
        {
            var run = 1;
            while (position + run < data.Length && run < 128 && data[position + run] == data[position]) run++;
            if (run >= 2)
            {
                output.WriteBytes([(Byte)(run - 1), data[position]]);
                position += run;
                continue;
            }

            var start = position;
            var count = 1;
            position++;
            while (position < data.Length && count < 127)
            {
                if (position + 1 < data.Length && data[position] == data[position + 1]) break;
                position++;
                count++;
            }

            output.WriteBytes([(Byte)(-count)]);
            output.WriteBytes(data.Slice(start, count));
        }

        return output.ToArray();
    }

    private static UInt16 ToHalf(Single value)
    {
        var bits = BitConverter.ToInt32(BitConverter.GetBytes(value), 0);
        var sign = (bits >> 16) & 0x8000;
        var exponent = (bits >> 23) & 0xFF;
        var mantissa = bits & 0x7FFFFF;

        if (exponent == 0xFF) return (UInt16)(sign | 0x7C00 | (mantissa != 0 ? 0x200 : 0));

        var halfExponent = exponent - 127 + 15;
        if (halfExponent >= 0x1F) return (UInt16)(sign | 0x7C00);
        if (halfExponent <= 0)
        {
            if (halfExponent < -10) return (UInt16)sign;
            mantissa |= 0x800000;
            var shift = 14 - halfExponent;
            return (UInt16)(sign | (mantissa >> shift));
        }

        return (UInt16)(sign | (halfExponent << 10) | (mantissa >> 13));
    }

    private static void WriteLE32(IBufferWriter<Byte> writer, Int32 value)
    {
        Span<Byte> buffer = stackalloc Byte[4];
        WriteLE32(buffer, 0, value);
        writer.WriteBytes(buffer);
    }

    private static void WriteLE64(IBufferWriter<Byte> writer, Int64 value)
    {
        Span<Byte> buffer = stackalloc Byte[8];
        for (var i = 0; i < 8; i++) buffer[i] = (Byte)(value >> (i * 8));
        writer.WriteBytes(buffer);
    }

    private static void WriteLE32(Span<Byte> data, Int32 offset, Int32 value)
    {
        data[offset] = (Byte)value;
        data[offset + 1] = (Byte)(value >> 8);
        data[offset + 2] = (Byte)(value >> 16);
        data[offset + 3] = (Byte)(value >> 24);
    }

    private static void WriteLE32(Byte[] data, Int32 offset, Int32 value) => WriteLE32(data.AsSpan(), offset, value);
}
