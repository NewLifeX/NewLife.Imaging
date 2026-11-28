using System.ComponentModel;
using System.Runtime.InteropServices;
using NewLife.Imaging;
using Xunit;

namespace XUnitTest;

/// <summary>图像帧单元测试</summary>
public class ImageFrameTests
{
    [Fact]
    [DisplayName("创建图像帧时按紧密排列分配缓冲区")]
    public void CreateAllocatesTightlyPackedBuffer()
    {
        var frame = ImageFrame.Create(3, 2, PixelFormat.Rgb24);

        Assert.Equal(3, frame.Width);
        Assert.Equal(2, frame.Height);
        Assert.Equal(PixelFormat.Rgb24, frame.Format);
        Assert.Equal(9, frame.Stride);
        Assert.Equal(18, frame.Data.Length);
        Assert.Equal(18, frame.GetPixelSpan().Length);
    }

    [Fact]
    [DisplayName("自定义行跨度时按行补齐缓冲区")]
    public void CustomStridePadsRows()
    {
        var frame = new ImageFrame(3, 2, PixelFormat.Rgb24, 16);

        Assert.Equal(16, frame.Stride);
        Assert.Equal(32, frame.Data.Length);
        Assert.Equal(9, frame.GetRowSpan(0).Length);
        Assert.Equal(9, frame.GetRowSpan(1).Length);
    }

    [Fact]
    [DisplayName("行跨度小于每行字节数时抛出异常")]
    public void StrideSmallerThanRowThrows() => Assert.Throws<ArgumentOutOfRangeException>(() => new ImageFrame(4, 4, PixelFormat.Rgba32, 15));

    [Fact]
    [DisplayName("非法宽度或高度抛出异常")]
    public void InvalidSizeThrows()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => ImageFrame.Create(0, 1, PixelFormat.Gray8));
        Assert.Throws<ArgumentOutOfRangeException>(() => ImageFrame.Create(-1, 1, PixelFormat.Gray8));
        Assert.Throws<ArgumentOutOfRangeException>(() => ImageFrame.Create(1, 0, PixelFormat.Gray8));
        Assert.Throws<ArgumentOutOfRangeException>(() => ImageFrame.Create(1, -1, PixelFormat.Gray8));
    }

    [Fact]
    [DisplayName("按行访问像素且越界抛出异常")]
    public void GetRowSpanValidatesRange()
    {
        var frame = ImageFrame.Create(2, 2, PixelFormat.Gray8);

        frame.GetRowSpan(1)[0] = 7;
        Assert.Equal(7, frame.Data.Span[2]);

        Assert.Throws<ArgumentOutOfRangeException>(() => frame.GetRowSpan(-1));
        Assert.Throws<ArgumentOutOfRangeException>(() => frame.GetRowSpan(2));
    }

    [Fact]
    [DisplayName("克隆与数组复制均产生独立缓冲区")]
    public void CloneAndToArrayCopyBuffer()
    {
        var frame = ImageFrame.Create(2, 2, PixelFormat.Bgra32);
        frame.Data.Span[0] = 0xAB;

        var clone = frame.Clone();
        Assert.NotSame(frame, clone);
        Assert.Equal(frame.Stride, clone.Stride);
        Assert.Equal(frame.Data.Length, clone.Data.Length);

        frame.Data.Span[0] = 0;
        Assert.Equal(0xAB, clone.Data.Span[0]);

        var copy = frame.ToArray();
        Assert.False(frame.Data.Equals(copy));
        Assert.Equal(frame.Data.Length, copy.Length);
        Assert.Equal(frame.Data.Span[0], copy[0]);
    }

    [Fact]
    [DisplayName("包装外部缓冲区时校验数据长度")]
    public void WrapExternalBufferValidatesLength()
    {
        var buffer = new Byte[8];
        var frame = new ImageFrame(2, 2, PixelFormat.Gray8, 4, buffer);

        Assert.True(MemoryMarshal.TryGetArray<Byte>(frame.Data, out var segment) && ReferenceEquals(segment.Array, buffer));
        Assert.Throws<ArgumentException>(() => new ImageFrame(3, 3, PixelFormat.Gray8, 3, new Byte[8]));
    }
}


