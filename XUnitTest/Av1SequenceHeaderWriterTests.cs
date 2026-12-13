using System.ComponentModel;
using NewLife.Imaging.Codecs.Avif;
using Xunit;

namespace XUnitTest;

/// <summary>AV1 序列头与 OBU 写出器的往返测试</summary>
/// <remarks>
/// 写出的序列头必须能被 <see cref="Av1FrameParser.ParseSequence"/> 原样读回，
/// 这是 AVIF 纯托管编码链路（CODEC-45a）的第一段可验证闭环。
/// </remarks>
public class Av1SequenceHeaderWriterTests
{
    private static Byte[] WriteObu(Av1SequenceInfo sequence) => Av1ObuWriter.WriteSequenceHeader(sequence);

    private static Av1SequenceInfo ReadBack(Byte[] obu)
    {
        var obus = AvifReader.EnumerateObus(obu, 0, obu.Length);
        Assert.Single(obus);
        Assert.Equal(Av1ObuType.SequenceHeader, obus[0].Type);

        return Av1FrameParser.ParseSequence(obu, obus[0]);
    }

    [Theory]
    [DisplayName("序列头的尺寸与位深可原样读回")]
    [InlineData(64, 48, 8, 0, 1, 1)]
    [InlineData(1, 1, 8, 0, 1, 1)]
    [InlineData(1920, 1080, 8, 0, 1, 1)]
    [InlineData(320, 240, 8, 1, 0, 0)]
    public void WritesSizeAndBitDepth(Int32 width, Int32 height, Int32 bitDepth, Int32 profile, Int32 subX, Int32 subY)
    {
        var sequence = new Av1SequenceInfo
        {
            SeqProfile = profile,
            BitDepth = bitDepth,
            Monochrome = false,
            MaxFrameWidth = width,
            MaxFrameHeight = height,
            SubsamplingX = subX,
            SubsamplingY = subY,
        };

        var actual = ReadBack(WriteObu(sequence));

        Assert.Equal(width, actual.MaxFrameWidth);
        Assert.Equal(height, actual.MaxFrameHeight);
        Assert.Equal(bitDepth, actual.BitDepth);
        // 未描述色彩时子采样由档次决定：profile 0 -> 4:2:0，profile 1 -> 4:4:4
        Assert.Equal(subX, actual.SubsamplingX);
        Assert.Equal(subY, actual.SubsamplingY);
    }

    [Fact]
    [DisplayName("单色序列头可原样读回")]
    public void WritesMonochrome()
    {
        var sequence = new Av1SequenceInfo
        {
            SeqProfile = 0,
            BitDepth = 8,
            Monochrome = true,
            MaxFrameWidth = 32,
            MaxFrameHeight = 32,
        };

        var actual = ReadBack(WriteObu(sequence));

        Assert.True(actual.Monochrome);
        Assert.Equal(1, actual.SubsamplingX);
        Assert.Equal(1, actual.SubsamplingY);
    }

    [Fact]
    [DisplayName("写出的序列头是 reduced still picture 形式")]
    public void WritesReducedStillPictureForm()
    {
        var sequence = new Av1SequenceInfo { SeqProfile = 0, BitDepth = 8, MaxFrameWidth = 16, MaxFrameHeight = 16 };

        var actual = ReadBack(WriteObu(sequence));

        Assert.True(actual.StillPicture);
        Assert.True(actual.ReducedStillPictureHeader);
        Assert.False(actual.EnableSuperRes);
        Assert.False(actual.EnableCdef);
        Assert.False(actual.EnableRestoration);
        Assert.False(actual.FilmGrainParamsPresent);
    }

    [Fact]
    [DisplayName("OBU 头与长度字段被正确解析")]
    public void WritesObuHeader()
    {
        var sequence = new Av1SequenceInfo { SeqProfile = 0, BitDepth = 8, MaxFrameWidth = 8, MaxFrameHeight = 8 };
        var obu = WriteObu(sequence);

        // obu_header: forbidden=0 type=1(SequenceHeader) ext=0 has_size=1 reserved=0 => 0b0000_1010
        Assert.Equal(0x0A, obu[0]);
        Assert.True(obu.Length > 2);
    }

    [Fact]
    [DisplayName("超长负载使用多字节 leb128 长度")]
    public void WritesMultiByteLeb128ForLargePayload()
    {
        var payload = new Byte[300];
        for (var i = 0; i < payload.Length; i++) payload[i] = (Byte)i;

        var obu = Av1ObuWriter.Write(Av1ObuType.Frame, payload);

        var obus = AvifReader.EnumerateObus(obu, 0, obu.Length);
        Assert.Single(obus);
        Assert.Equal(Av1ObuType.Frame, obus[0].Type);
        Assert.Equal(payload.Length, obus[0].Length);
    }

    [Fact]
    [DisplayName("空负载 OBU 可被解析")]
    public void WritesEmptyPayload()
    {
        var obu = Av1ObuWriter.Write(Av1ObuType.TileGroup, []);

        var obus = AvifReader.EnumerateObus(obu, 0, obu.Length);
        Assert.Single(obus);
        Assert.Equal(0, obus[0].Length);
    }

    [Fact]
    [DisplayName("空序列参数被拒绝")]
    public void RejectsNullSequence()
    {
        Assert.Throws<ArgumentNullException>(() => Av1SequenceHeaderWriter.Write(null));
        Assert.Throws<ArgumentNullException>(() => Av1ObuWriter.WriteSequenceHeader(null));
    }
}

