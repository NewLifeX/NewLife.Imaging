using System.ComponentModel;
using NewLife.Imaging.Codecs.Avif;
using Xunit;

namespace XUnitTest;

/// <summary>AV1 帧头写出器的往返测试</summary>
/// <remarks>
/// 写出的帧头必须能被 <see cref="Av1FrameParser.ParseFrame"/> 正确还原尺寸、量化索引、tile 布局与无损标志。
/// 这是 AVIF 纯托管编码链路（CODEC-45a）中序列头之后的可验证闭环。
/// </remarks>
public class Av1FrameHeaderWriterTests
{
    private static Av1SequenceInfo CreateSequence(Int32 width, Int32 height, Boolean monochrome = false)
    {
        var sequence = new Av1SequenceInfo
        {
            SeqProfile = 0,
            BitDepth = 8,
            MaxFrameWidth = width,
            MaxFrameHeight = height,
            Monochrome = monochrome,
            SubsamplingX = 1,
            SubsamplingY = 1,
            SeqForceScreenContentTools = 0,
        };

        // 帧头解析要求 reduced still picture 形式，这里先经序列头往返拿到解析后的标志
        var obu = Av1ObuWriter.WriteSequenceHeader(sequence);
        var obus = AvifReader.EnumerateObus(obu, 0, obu.Length);

        return Av1FrameParser.ParseSequence(obu, obus[0]);
    }

    private static Av1FrameInfo Parse(Byte[] header, Av1SequenceInfo sequence)
    {
        var obu = new Av1Obu { Type = Av1ObuType.Frame, Offset = 0, Length = header.Length };

        return Av1FrameParser.ParseFrame(header, sequence, obu);
    }

    [Theory]
    [DisplayName("帧头尺寸与量化索引可原样读回")]
    [InlineData(16, 16)]
    [InlineData(64, 48)]
    [InlineData(320, 240)]
    public void WritesSizeAndQuantizer(Int32 width, Int32 height)
    {
        var sequence = CreateSequence(width, height);

        var frame = Parse(Av1FrameHeaderWriter.Write(sequence, 0), sequence);

        Assert.Equal(width, frame.FrameWidth);
        Assert.Equal(height, frame.FrameHeight);
        Assert.Equal(0, frame.BaseQIndex);
        Assert.True(frame.CodedLossless);
    }

    [Fact]
    [DisplayName("单 tile 帧头产生一个 tile")]
    public void WritesSingleTile()
    {
        var sequence = CreateSequence(64, 64);

        var frame = Parse(Av1FrameHeaderWriter.Write(sequence, 0), sequence);

        Assert.Single(frame.Tiles);
        Assert.Equal(1, frame.TileCols);
    }

    [Fact]
    [DisplayName("非零量化索引关闭无损标志")]
    public void NonZeroQuantizerIsNotLossless()
    {
        var sequence = CreateSequence(32, 32);

        var frame = Parse(Av1FrameHeaderWriter.Write(sequence, 100), sequence);

        Assert.Equal(100, frame.BaseQIndex);
        Assert.False(frame.CodedLossless);
    }

    [Fact]
    [DisplayName("单色序列头写出的帧头可解析")]
    public void WritesMonochromeFrame()
    {
        var sequence = CreateSequence(32, 32, true);
        var frame = Parse(Av1FrameHeaderWriter.Write(sequence, 0), sequence);

        Assert.Equal(32, frame.FrameWidth);
        Assert.True(frame.CodedLossless);
    }

    [Fact]
    [DisplayName("禁用 CDF 自适应时帧头标志被还原")]
    public void WritesDisableCdfUpdate()
    {
        var sequence = CreateSequence(16, 16);

        var frame = Parse(Av1FrameHeaderWriter.Write(sequence, 0, true), sequence);

        Assert.True(frame.DisableCdfUpdate);
    }

    [Fact]
    [DisplayName("序列头与帧头串联后仍可解析")]
    public void WritesAfterSequenceHeader()
    {
        var sequence = CreateSequence(48, 32);
        var frame = Parse(Av1FrameHeaderWriter.Write(sequence, 0), sequence);

        Assert.Equal(48, frame.FrameWidth);
        Assert.Equal(32, frame.FrameHeight);
    }

    [Fact]
    [DisplayName("越界量化索引被拒绝")]
    public void RejectsOutOfRangeQuantizer()
    {
        var sequence = CreateSequence(16, 16);

        Assert.Throws<ArgumentOutOfRangeException>(() => Av1FrameHeaderWriter.Write(sequence, -1));
        Assert.Throws<ArgumentOutOfRangeException>(() => Av1FrameHeaderWriter.Write(sequence, 256));
        Assert.Throws<ArgumentNullException>(() => Av1FrameHeaderWriter.Write(null, 0));
    }
}
