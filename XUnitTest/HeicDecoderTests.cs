using System.Buffers;
using System.ComponentModel;

using NewLife.Imaging;
using NewLife.Imaging.Codecs;
using NewLife.Imaging.Codecs.Heif;
using NewLife.Imaging.Codecs.Heif.Container;
using NewLife.Imaging.Codecs.Heif.Hevc;
using Xunit;

#if NET10_0_OR_GREATER
using SdcbDecodeOptions = Sdcb.SimdCodecs.Abstractions.DecodeOptions;
using SdcbHeif = Sdcb.SimdCodecs.Heif.HeifImageDecoder;
#endif

namespace XUnitTest;

/// <summary>纯托管 HEIC 解码测试</summary>
/// <remarks>外部样本用 Sdcb.SimdCodecs（仅测试引用）做独立对照；自身编解码往返验证容器、Alpha 与 grid。</remarks>
public class HeicDecoderTests
{
    #region 识别与头信息
    [Fact]
    [DisplayName("HEIC 解码器识别容器并读取头信息")]
    public void DetectAndInfo()
    {
        var data = LoadSample();
        var decoder = new HeicDecoder();

        Assert.True(decoder.TryDetectFormat(data, out var format));
        Assert.Equal("HEIC", format);
        Assert.True(decoder.TryReadInfo(data, out var info));
        Assert.Equal(256, info.Width);
        Assert.Equal(256, info.Height);
        Assert.Equal(8, info.BitDepth);
        Assert.Equal("HEIC", info.Format);

        Assert.False(decoder.TryDetectFormat([1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12], out _));
    }

    [Fact]
    [DisplayName("HEIC 元数据读取 nclx 与 EXIF 项")]
    public void Metadata()
    {
        var data = LoadSample();
        var decoder = new HeicDecoder();

        // 样本经过本库编码器先转一手，保证带有 nclx 色彩属性
        var encoded = Encode(CreateTestImage(64, 48, PixelFormat.Rgba32), new HeicEncodeOptions { Quality = 90 });
        Assert.True(decoder.TryReadMetadata(encoded, out var metadata));
        Assert.NotNull(metadata.Cicp);
        Assert.Equal(4, metadata.Cicp.Length);
        Assert.False(metadata.IsHdr);

        Assert.True(decoder.TryReadMetadata(data, out var sample));
        Assert.NotNull(sample);
    }
    #endregion

    #region 自身往返
    [Fact]
    [DisplayName("自有编码器输出的 HEIC 可被纯托管解码器还原")]
    public void RoundTripRgba()
    {
        var source = CreateTestImage(96, 80, PixelFormat.Rgba32);
        var data = Encode(source, new HeicEncodeOptions { Quality = 95 });

        var decoded = new HeicDecoder().Decode(data);
        Assert.Equal(source.Width, decoded.Width);
        Assert.Equal(source.Height, decoded.Height);
        Assert.Equal(PixelFormat.Rgba32, decoded.Format);

        var expected = TestImages.ToRgba32(source);
        var actual = decoded.GetPixelSpan();
        for (var i = 0; i < expected.Length; i++)
        {
            var diff = Math.Abs(expected[i] - actual[i]);
            Assert.True(diff <= 8, $"像素 {i} 偏差过大：{expected[i]} vs {actual[i]}");
        }
    }

    [Fact]
    [DisplayName("grid 分块 HEIC 可被纯托管解码器拼接还原")]
    public void RoundTripGrid()
    {
        var source = CreateTestImage(96, 80, PixelFormat.Rgb24);
        var data = Encode(source, new HeicEncodeOptions { Quality = 95, TileSize = 32 });

        var decoded = new HeicDecoder().Decode(data, new ImageDecodeOptions { Format = PixelFormat.Rgb24 });
        Assert.Equal(source.Width, decoded.Width);
        Assert.Equal(source.Height, decoded.Height);

        var expected = TestImages.ToRgb24(source);
        var actual = decoded.GetPixelSpan();
        var sum = 0L;
        var max = 0;
        for (var i = 0; i < expected.Length; i++)
        {
            var diff = Math.Abs(expected[i] - actual[i]);
            sum += diff;
            if (diff > max) max = diff;
        }

        Assert.InRange((Double)sum / expected.Length, 0, 6);
        Assert.InRange(max, 0, 32);
    }

    [Fact]
    [DisplayName("Alpha 辅助项随主图一起还原")]
    public void RoundTripAlpha()
    {
        var source = CreateTestImage(64, 64, PixelFormat.Rgba32, alpha: true);
        var data = Encode(source, new HeicEncodeOptions { Quality = 95 });

        var decoded = new HeicDecoder().Decode(data);
        var expected = TestImages.ToRgba32(source);
        var actual = decoded.GetPixelSpan();
        for (var i = 3; i < expected.Length; i += 4)
        {
            var diff = Math.Abs(expected[i] - actual[i]);
            Assert.True(diff <= 2, $"Alpha 像素 {i / 4} 偏差过大：{expected[i]} vs {actual[i]}");
        }
    }
    #endregion

#if NET10_0_OR_GREATER
    #region 外部样本
    [Fact]
    [DisplayName("libheif 样本的亮度与色度平面与对照解码器完全一致")]
    public void SamplePlanesMatchReference()
    {
        var data = LoadSample();
        var picture = DecodePlanes(data);

        var luma = new UInt16[256 * 256];
        var cb = new UInt16[128 * 128];
        var cr = new UInt16[128 * 128];
        Assert.True(SdcbHeif.TryDecodePlanes(data, luma, cb, cr, default));

        for (var y = 0; y < 256; y++)
        {
            for (var x = 0; x < 256; x++)
            {
                var actual = picture.Planes[0][(y * picture.Strides[0]) + x];
                Assert.True(luma[(y * 256) + x] == actual, $"亮度 ({x},{y}) 不一致：{luma[(y * 256) + x]} vs {actual}");
            }
        }

        for (var y = 0; y < 128; y++)
        {
            for (var x = 0; x < 128; x++)
            {
                Assert.Equal(cb[(y * 128) + x], picture.Planes[1][(y * picture.Strides[1]) + x]);
                Assert.Equal(cr[(y * 128) + x], picture.Planes[2][(y * picture.Strides[2]) + x]);
            }
        }
    }

    [Fact]
    [DisplayName("libheif 样本解码出的 RGBA 与对照解码器接近")]
    public void SampleRgbaMatchesReference()
    {
        var data = LoadSample();
        var frame = new HeicDecoder().Decode(data);
        var reference = DecodeWithSdcb(data);

        Assert.Equal(reference.Width, frame.Width);
        Assert.Equal(reference.Height, frame.Height);

        var actual = frame.GetPixelSpan();
        var expected = reference.GetPixelSpan();
        var sum = 0L;
        var max = 0;
        var pixels = frame.Width * frame.Height;
        for (var y = 0; y < frame.Height; y++)
        {
            for (var x = 0; x < frame.Width; x++)
            {
                for (var c = 0; c < 4; c++)
                {
                    var diff = Math.Abs(expected[(y * frame.Width * 4) + (x * 4) + c] - actual[(y * frame.Stride) + (x * 4) + c]);
                    sum += diff;
                    if (diff > max) max = diff;
                }
            }
        }

        // 色度上采样与 RGB 取整方式不同，逐像素允许小偏差
        Assert.InRange((Double)sum / (pixels * 4), 0, 3);
        Assert.InRange(max, 0, 16);
    }
    #endregion

    #region 异常
    [Fact]
    [DisplayName("非法数据解码抛出明确异常")]
    public void InvalidDataThrows()
    {
        var decoder = new HeicDecoder();
        Assert.Throws<InvalidDataException>(() => decoder.Decode(new Byte[] { 0x00, 0x01, 0x02, 0x03 }));
        Assert.False(decoder.TryReadInfo([0x00], out _));
    }

    [Fact]
    [DisplayName("截断的 HEIC 数据不会崩溃")]
    public void TruncatedData()
    {
        var data = Encode(CreateTestImage(48, 48, PixelFormat.Rgb24), new HeicEncodeOptions { Quality = 80 });
        var truncated = data.AsSpan(0, data.Length / 2).ToArray();

        try
        {
            new HeicDecoder().Decode(truncated);
        }
        catch (InvalidDataException)
        {
            // 允许明确失败，但不允许其他异常类型逃出
        }
    }
    #endregion
#endif

    #region 辅助
    private static Byte[] LoadSample() => File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Assets", "libheif-photo.heic"));

    private static Byte[] Encode(ImageFrame frame, HeicEncodeOptions options)
    {
        var buffer = new ArrayBufferWriter<Byte>();
        new HeicEncoder().Encode(frame, buffer, options);

        return buffer.WrittenSpan.ToArray();
    }

    private static HevcPictureBuffer DecodePlanes(Byte[] data)
    {
        Assert.True(HeifContainerReader.TryRead(data, out var document));
        var item = document.Find(document.PrimaryId);
        Assert.NotNull(item);
        var configuration = item.FindProperty(HeifContainerReader.HvcC);
        Assert.NotNull(configuration);

        HevcSps sps = null;
        HevcPps pps = null;
        foreach (var nal in HevcConfiguration.ReadNalUnits(configuration))
        {
            var type = HevcBitReader.GetNalType(nal);
            if (type == HevcNal.Sps) HevcSps.TryParse(HevcBitReader.Unescape(nal), out sps);
            if (type == HevcNal.Pps) HevcPps.TryParse(HevcBitReader.Unescape(nal), out pps);
        }
        Assert.NotNull(sps);
        Assert.NotNull(pps);

        var slices = new List<(Int32 NalType, Byte[] Nal)>();
        foreach (var nal in HevcBitReader.SplitLengthPrefixed(item.Data, HevcConfiguration.GetLengthSize(configuration)))
        {
            var type = HevcBitReader.GetNalType(nal);
            if (type is >= 16 and <= 21) slices.Add((type, nal));
        }

        return new HevcPictureDecoder(sps, pps).Decode(slices);
    }

#if NET10_0_OR_GREATER
    private static ImageFrame DecodeWithSdcb(Byte[] data)
    {
        Assert.True(SdcbHeif.TryDecode(data, out var image, SdcbDecodeOptions.Default, default));
        using (image)
        {
            var frame = new ImageFrame(image.Width, image.Height, PixelFormat.Rgba32);
            image.ToRgba8().AsSpan(0, frame.GetPixelSpan().Length).CopyTo(frame.GetPixelSpan());

            return frame;
        }
    }
#endif

    private static ImageFrame CreateTestImage(Int32 width, Int32 height, PixelFormat format, Boolean alpha = false)
    {
        var frame = TestImages.CreateGradient(width, height, format, 6);
        if (!alpha) return frame;

        var span = frame.GetPixelSpan();
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++) span[(y * frame.Stride) + (x * 4) + 3] = (Byte)(x < width / 2 ? 255 : 32);
        }

        return frame;
    }
    #endregion
}

