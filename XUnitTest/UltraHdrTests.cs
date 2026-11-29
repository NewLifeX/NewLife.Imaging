using System.Buffers.Binary;
using System.ComponentModel;
using System.Text;
using NewLife.Imaging;
using NewLife.Imaging.Codecs;
using Xunit;

namespace XUnitTest;

/// <summary>Ultra HDR JPEG 测试</summary>
public class UltraHdrTests
{
    [Fact]
    [DisplayName("UltraHDR_读取MPF增益图与XMP参数")]
    public void ReadsGainMapAndParameters()
    {
        var data = BuildUltraHdr();

        Assert.True(new JpegCodec().TryReadMetadata(data, out var metadata));
        Assert.Contains("hdrgm", metadata.XmpText);
        var ok = UltraHdr.TryRead(data, out var gainMap);
        Assert.NotNull(gainMap);
        Assert.Equal("1.0", gainMap.Version);
        Assert.Equal(1.0, gainMap.GainMapMax);
        Assert.NotNull(gainMap.GainMap);
        Assert.True(ok);
        Assert.True(gainMap.GainMap.Length > 2);
        Assert.Equal(0xFF, gainMap.GainMap[0]);
        Assert.Equal(0xD8, gainMap.GainMap[1]);
    }

    [Fact]
    [DisplayName("UltraHDR_按增益图重建浮点HDR帧")]
    public void DecodesHdr()
    {
        var frame = UltraHdr.DecodeHdr(BuildUltraHdr());

        Assert.Equal(2, frame.Width);
        Assert.Equal(2, frame.Height);
        Assert.Equal(PixelFormat.RgbaFloat32, frame.Format);
        var pixels = System.Runtime.InteropServices.MemoryMarshal.Cast<Byte, Single>(frame.GetPixelSpan());
        Assert.InRange(pixels[0], 0.6f, 0.8f);
        Assert.InRange(pixels[1], 0.6f, 0.8f);
        Assert.InRange(pixels[2], 0.6f, 0.8f);
        Assert.Equal(1f, pixels[3]);
    }

    [Fact]
    [DisplayName("UltraHDR_普通JPEG降级为SDR浮点帧")]
    public void PlainJpegFallsBackToSdrFloat()
    {
        var data = new JpegCodec().Encode(CreateGray(64), 90);

        Assert.False(UltraHdr.TryRead(data, out var gainMap));
        Assert.Null(gainMap);

        var frame = UltraHdr.DecodeHdr(data);
        Assert.Equal(PixelFormat.RgbaFloat32, frame.Format);
        Assert.Equal(2, frame.Width);
    }

    [Fact]
    [DisplayName("UltraHDR_编码后可读取增益图并重建HDR")]
    public void EncodesAndDecodes()
    {
        var sdr = ImageFrame.Create(4, 4, PixelFormat.Rgba32);
        var hdr = ImageFrame.Create(4, 4, PixelFormat.RgbaFloat32);
        var sdrPixels = sdr.GetPixelSpan();
        var hdrPixels = System.Runtime.InteropServices.MemoryMarshal.Cast<Byte, Single>(hdr.GetPixelSpan());
        for (var i = 0; i < 16; i++)
        {
            sdrPixels[i * 4] = 128;
            sdrPixels[i * 4 + 1] = 128;
            sdrPixels[i * 4 + 2] = 128;
            sdrPixels[i * 4 + 3] = 255;
            hdrPixels[i * 4] = 1;
            hdrPixels[i * 4 + 1] = 1;
            hdrPixels[i * 4 + 2] = 1;
            hdrPixels[i * 4 + 3] = 1;
        }

        var data = UltraHdr.Encode(sdr, hdr);
        Assert.True(UltraHdr.TryRead(data, out var gainMap));
        Assert.NotNull(gainMap.GainMap);

        var decoded = UltraHdr.DecodeHdr(data);
        Assert.Equal(PixelFormat.RgbaFloat32, decoded.Format);
        var pixels = System.Runtime.InteropServices.MemoryMarshal.Cast<Byte, Single>(decoded.GetPixelSpan());
        Assert.InRange(pixels[0], 0.8f, 1.2f);
    }

    private static Byte[] BuildUltraHdr()
    {
        var jpeg = new JpegCodec();
        var baseImage = CreateGray(128);
        var gainImage = CreateGray(128);
        var baseJpeg = jpeg.Encode(baseImage, 95);
        var gainJpeg = jpeg.Encode(gainImage, 95);

        var xmp = Encoding.UTF8.GetBytes("<x:xmpmeta xmlns:x=\"adobe:ns:meta/\"><rdf:RDF xmlns:rdf=\"http://www.w3.org/1999/02/22-rdf-syntax-ns#\"><rdf:Description xmlns:hdrgm=\"http://ns.adobe.com/hdr-gain-map/1.0/\" hdrgm:Version=\"1.0\" hdrgm:GainMapMin=\"0\" hdrgm:GainMapMax=\"1\" hdrgm:Gamma=\"1\" hdrgm:OffsetSDR=\"0\" hdrgm:OffsetHDR=\"0\" hdrgm:HDRCapacityMin=\"0\" hdrgm:HDRCapacityMax=\"1\"/></rdf:RDF></x:xmpmeta>");
        var xmpSegment = BuildSegment(0xE1, [.. Encoding.ASCII.GetBytes("http://ns.adobe.com/xap/1.0/\0"), .. xmp]);

        var placeholder = new Byte[78];
        var mpfSegment = BuildMpf(placeholder, 0);
        var secondaryAbsolute = 2 + xmpSegment.Length + mpfSegment.Length + (baseJpeg.Length - 2);
        var tiffStart = 2 + xmpSegment.Length + 8;
        var secondaryOffset = secondaryAbsolute - tiffStart;
        mpfSegment = BuildMpf(BuildTiff(baseJpeg.Length, gainJpeg.Length, secondaryOffset), secondaryOffset);
        secondaryAbsolute = 2 + xmpSegment.Length + mpfSegment.Length + (baseJpeg.Length - 2);
        secondaryOffset = secondaryAbsolute - tiffStart;
        mpfSegment = BuildMpf(BuildTiff(baseJpeg.Length, gainJpeg.Length, secondaryOffset), secondaryOffset);

        var data = new List<Byte> { 0xFF, 0xD8 };
        data.AddRange(xmpSegment);
        data.AddRange(mpfSegment);
        data.AddRange(baseJpeg.AsSpan(2).ToArray());
        data.AddRange(gainJpeg);
        return data.ToArray();
    }

    private static ImageFrame CreateGray(Byte value)
    {
        var frame = ImageFrame.Create(2, 2, PixelFormat.Gray8);
        frame.GetPixelSpan().Fill(value);
        return frame;
    }

    private static Byte[] BuildSegment(Byte marker, Byte[] payload)
    {
        var data = new Byte[payload.Length + 4];
        data[0] = 0xFF;
        data[1] = marker;
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(2), (UInt16)(payload.Length + 2));
        payload.CopyTo(data, 4);
        return data;
    }

    private static Byte[] BuildMpf(Byte[] tiff, Int32 secondaryOffset)
    {
        _ = secondaryOffset;
        var payload = new Byte[tiff.Length + 4];
        Encoding.ASCII.GetBytes("MPF\0").CopyTo(payload, 0);
        tiff.CopyTo(payload, 4);
        return BuildSegment(0xE2, payload);
    }

    private static Byte[] BuildTiff(Int32 baseLength, Int32 gainLength, Int32 secondaryOffset)
    {
        var data = new Byte[78];
        data[0] = (Byte)'M';
        data[1] = (Byte)'M';
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(2), 42);
        BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(4), 8);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(8), 2);

        // 0xB001 NumberOfImages
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(10), 0xB001);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(12), 4);
        BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(14), 1);
        BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(18), 2);

        // 0xB002 MPEntry，偏移 38
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(22), 0xB002);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(24), 7);
        BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(26), 32);
        BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(30), 38);
        BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(34), 0);

        BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(38), 0x00030000);
        BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(42), (UInt32)baseLength);
        BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(46), 0);

        BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(54), 0);
        BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(58), (UInt32)gainLength);
        BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(62), (UInt32)secondaryOffset);
        return data;
    }
}
