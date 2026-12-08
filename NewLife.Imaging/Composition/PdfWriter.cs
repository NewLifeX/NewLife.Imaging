using System.IO.Compression;
using System.Text;

namespace NewLife.Imaging.Composition;

/// <summary>极简 PDF 写出器，把矢量内容、资源与图片拼成单页 PDF</summary>
/// <remarks>
/// 只做单页、无字体嵌入的最小写出：内容流与资源由 <see cref="VectorScene"/> 生成，
/// 图片以 Flate 压缩的 RGB 像素作为 XObject 嵌入。输出符合 PDF 1.4 结构，可被常见阅读器打开。
/// </remarks>
internal static class PdfWriter
{
    /// <summary>生成单页 PDF</summary>
    /// <param name="width">页面宽度</param>
    /// <param name="height">页面高度</param>
    /// <param name="content">内容流</param>
    /// <param name="resources">图片资源表项，形如 <c>/Im0 6 0 R</c></param>
    /// <param name="images">要嵌入的图片，顺序与资源表项一致</param>
    /// <returns>PDF 字节</returns>
    public static Byte[] Write(Single width, Single height, String content, String resources, IList<ImageFrame> images)
    {
        // 对象编号：1 目录、2 页面树、3 页面、4 内容流、5 字体，其后每张图片一个对象
        var objects = new List<Byte[]>
        {
            Encoding.ASCII.GetBytes("<< /Type /Catalog /Pages 2 0 R >>"),
            Encoding.ASCII.GetBytes("<< /Type /Pages /Kids [3 0 R] /Count 1 >>"),
            Encoding.ASCII.GetBytes($"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 {VectorScene.Format(width)} {VectorScene.Format(height)}] /Resources << /Font << /F1 5 0 R >> /XObject << {resources} >> >> /Contents 4 0 R >>"),
            StreamObject(Encoding.UTF8.GetBytes(content)),
            Encoding.ASCII.GetBytes("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding >>"),
        };

        foreach (var image in images) objects.Add(ImageObject(image));

        var builder = new MemoryStream();
        var offsets = new Int32[objects.Count + 1];
        WriteAscii(builder, "%PDF-1.4\n");
        for (var i = 0; i < objects.Count; i++)
        {
            offsets[i + 1] = (Int32)builder.Position;
            WriteAscii(builder, $"{i + 1} 0 obj\n");
            builder.Write(objects[i], 0, objects[i].Length);
            WriteAscii(builder, "\nendobj\n");
        }

        var xrefOffset = (Int32)builder.Position;
        WriteAscii(builder, $"xref\n0 {objects.Count + 1}\n");
        WriteAscii(builder, "0000000000 65535 f \n");
        for (var i = 1; i <= objects.Count; i++)
            WriteAscii(builder, $"{offsets[i]:D10} 00000 n \n");

        WriteAscii(builder, $"trailer\n<< /Size {objects.Count + 1} /Root 1 0 R >>\nstartxref\n{xrefOffset}\n%%EOF\n");

        return builder.ToArray();
    }

    private static Byte[] StreamObject(Byte[] data)
    {
        var stream = new MemoryStream();
        WriteStream(stream, data, $"/Length {data.Length}");

        return stream.ToArray();
    }

    private static Byte[] ImageObject(ImageFrame image)
    {
        var rgb = new Byte[image.Width * image.Height * 3];
        var pixels = image.GetPixelSpan();
        var bpp = image.Format.GetBytesPerPixel();
        var index = 0;
        for (var y = 0; y < image.Height; y++)
        {
            for (var x = 0; x < image.Width; x++)
            {
                Processing.ImagePixels.Read(pixels, y * image.Stride + x * bpp, image.Format, out var r, out var g, out var b, out _);
                rgb[index++] = r;
                rgb[index++] = g;
                rgb[index++] = b;
            }
        }

        var compressed = Deflate(rgb);
        var dict = $"/Type /XObject /Subtype /Image /Width {image.Width} /Height {image.Height} /ColorSpace /DeviceRGB /BitsPerComponent 8 /Filter /FlateDecode /Length {compressed.Length}";
        var stream = new MemoryStream();
        WriteStream(stream, compressed, dict);

        return stream.ToArray();
    }

    private static Byte[] Deflate(Byte[] data)
    {
        using var output = new MemoryStream();

        // net45/netstandard 没有 ZLibStream，统一写 zlib 头 + Deflate 数据 + Adler-32 校验
        var header = new Byte[] { 0x78, 0x01 };
        output.Write(header, 0, header.Length);
        using (var deflate = new DeflateStream(output, CompressionLevel.Optimal, true)) deflate.Write(data, 0, data.Length);

        UInt32 a = 1, b = 0;
        foreach (var value in data)
        {
            a = (a + value) % 65521;
            b = (b + a) % 65521;
        }
        var checksum = (b << 16) | a;
        output.WriteByte((Byte)(checksum >> 24));
        output.WriteByte((Byte)(checksum >> 16));
        output.WriteByte((Byte)(checksum >> 8));
        output.WriteByte((Byte)checksum);

        return output.ToArray();
    }

    private static void WriteStream(MemoryStream stream, Byte[] data, String dictionary)
    {
        WriteAscii(stream, $"<< {dictionary} >>\nstream\n");
        stream.Write(data, 0, data.Length);
        WriteAscii(stream, "\nendstream");
    }

    private static void WriteAscii(Stream stream, String text)
    {
        var bytes = Encoding.ASCII.GetBytes(text);
        stream.Write(bytes, 0, bytes.Length);
    }
}
