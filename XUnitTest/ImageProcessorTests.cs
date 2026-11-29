using System.ComponentModel;
using NewLife.Imaging;
using NewLife.Imaging.Drawing;
using NewLife.Imaging.Processing;
using Xunit;

namespace XUnitTest;

/// <summary>图像处理器单元测试</summary>
public class ImageProcessorTests
{
    #region 格式转换
    [Fact]
    [DisplayName("灰度转 RGBA 时补齐不透明 Alpha")]
    public void ConvertGray8ToRgba32FillsAlpha()
    {
        var frame = ImageFrame.Create(2, 1, PixelFormat.Gray8);
        frame.Data.Span[0] = 0;
        frame.Data.Span[1] = 128;

        var result = ImageProcessor.Convert(frame, PixelFormat.Rgba32);

        Assert.Equal(PixelFormat.Rgba32, result.Format);
        Assert.Equal(8, result.Stride);
        Assert.Equal(new Byte[] { 0, 0, 0, 255, 128, 128, 128, 255 }, result.Data.ToArray());
    }

    [Fact]
    [DisplayName("RGBA 转 RGB 时丢弃 Alpha 并跳过行尾填充")]
    public void ConvertRgba32ToRgb24DropsAlpha()
    {
        var frame = new ImageFrame(2, 2, PixelFormat.Rgba32, 12);
        frame.Data.Span[0] = 10; frame.Data.Span[1] = 20; frame.Data.Span[2] = 30; frame.Data.Span[3] = 40;
        frame.Data.Span[4] = 50; frame.Data.Span[5] = 60; frame.Data.Span[6] = 70; frame.Data.Span[7] = 80;
        frame.Data.Span[12] = 90; frame.Data.Span[13] = 100; frame.Data.Span[14] = 110; frame.Data.Span[15] = 120;
        frame.Data.Span[16] = 130; frame.Data.Span[17] = 140; frame.Data.Span[18] = 150; frame.Data.Span[19] = 160;

        var result = ImageProcessor.Convert(frame, PixelFormat.Rgb24);

        Assert.Equal(PixelFormat.Rgb24, result.Format);
        Assert.Equal(6, result.Stride);
        Assert.Equal(new Byte[] { 10, 20, 30, 50, 60, 70, 90, 100, 110, 130, 140, 150 }, result.Data.ToArray());
    }

    [Fact]
    [DisplayName("BGR 转 RGBA 时交换红蓝通道")]
    public void ConvertBgr24ToRgba32()
    {
        var frame = ImageFrame.Create(1, 1, PixelFormat.Bgr24);
        frame.Data.Span[0] = 1;
        frame.Data.Span[1] = 2;
        frame.Data.Span[2] = 3;

        var result = ImageProcessor.Convert(frame, PixelFormat.Rgba32);

        Assert.Equal(new Byte[] { 3, 2, 1, 255 }, result.Data.ToArray());
    }

    [Fact]
    [DisplayName("同格式转换返回独立缓冲区且行紧密排列")]
    public void ConvertSameFormatCopiesTightly()
    {
        var frame = new ImageFrame(2, 1, PixelFormat.Rgb24, 8);
        for (var i = 0; i < 6; i++) frame.Data.Span[i] = (Byte)(i + 1);
        frame.Data.Span[6] = 0xEE;
        frame.Data.Span[7] = 0xEE;

        var result = ImageProcessor.Convert(frame, PixelFormat.Rgb24);

        Assert.False(frame.Data.Equals(result.Data));
        Assert.Equal(6, result.Stride);
        Assert.Equal(new Byte[] { 1, 2, 3, 4, 5, 6 }, result.Data.ToArray());
    }

    [Fact]
    [DisplayName("任意像素格式互转后颜色语义保持一致")]
    public void ConvertAllFormatPairs()
    {
        PixelFormat[] formats = [PixelFormat.Gray8, PixelFormat.Rgb24, PixelFormat.Bgr24, PixelFormat.Rgba32, PixelFormat.Bgra32];

        foreach (var srcFormat in formats)
        {
            foreach (var dstFormat in formats)
            {
                var source = CreateSolid(srcFormat, 200, 100, 50);
                var result = ImageProcessor.Convert(source, dstFormat);
                var pixel = ReadRgba(result);

                Assert.Equal(dstFormat, result.Format);
                Assert.Equal(dstFormat.GetBytesPerPixel(), result.Stride);
                Assert.Equal((Byte)255, pixel.A);

                if (srcFormat == PixelFormat.Gray8)
                {
                    Assert.Equal(source.Data.Span[0], pixel.R);
                    Assert.Equal(source.Data.Span[0], pixel.G);
                    Assert.Equal(source.Data.Span[0], pixel.B);
                }
                else if (dstFormat == PixelFormat.Gray8)
                {
                    Assert.InRange(pixel.R, 123, 125);
                }
                else
                {
                    Assert.Equal((Byte)200, pixel.R);
                    Assert.Equal((Byte)100, pixel.G);
                    Assert.Equal((Byte)50, pixel.B);
                }
            }
        }
    }

    [Fact]
    [DisplayName("空源帧或非法目标格式抛出异常")]
    public void ConvertRejectsInvalidArguments()
    {
        Assert.Throws<ArgumentNullException>(() => ImageProcessor.Convert(null, PixelFormat.Rgb24));
        Assert.Throws<ArgumentOutOfRangeException>(() => ImageProcessor.Convert(ImageFrame.Create(1, 1, PixelFormat.Rgb24), (PixelFormat)0));
    }
    #endregion

    #region 几何变换
    [Fact]
    [DisplayName("最近邻缩放保持源像素角点与整数倍放大")]
    public void ResizeNearestKeepsCorners()
    {
        var frame = CreateQuadrants();

        var result = ImageProcessor.Resize(frame, 4, 4, ImageResizeMode.NearestNeighbor);

        Assert.Equal(PixelFormat.Rgb24, result.Format);
        Assert.Equal(4, result.Width);
        Assert.Equal(4, result.Height);
        Assert.Equal(12, result.Stride);
        Assert.Equal((Byte)255, ReadPixel(result, 0, 0).R);
        Assert.Equal((Byte)255, ReadPixel(result, 3, 0).G);
        Assert.Equal((Byte)255, ReadPixel(result, 0, 3).B);
        Assert.Equal((Byte)255, ReadPixel(result, 3, 3).G);
        // 1*0.5=0.5 取整为 0，2*0.5=1 取到第二列
        Assert.Equal((Byte)255, ReadPixel(result, 1, 0).R);
        Assert.Equal((Byte)255, ReadPixel(result, 2, 0).G);
    }

    [Fact]
    [DisplayName("双线性缩放角点对齐源像素且中间值平滑")]
    public void ResizeBilinearInterpolates()
    {
        var frame = CreateQuadrants();

        var result = ImageProcessor.Resize(frame, 4, 4);

        var corner = ReadPixel(result, 0, 0);
        Assert.Equal((Byte)255, corner.R);
        Assert.Equal((Byte)0, corner.G);
        Assert.Equal((Byte)255, ReadPixel(result, 3, 3).G);
        Assert.Equal((Byte)255, ReadPixel(result, 3, 0).G);

        var middle = ReadPixel(result, 1, 1);
        Assert.InRange(middle.R, 158, 160);
        Assert.InRange(middle.G, 63, 65);
        Assert.InRange(middle.B, 63, 65);
    }

    [Fact]
    [DisplayName("缩放非法参数抛出异常")]
    public void ResizeRejectsInvalidArguments()
    {
        var frame = ImageFrame.Create(2, 2, PixelFormat.Gray8);

        Assert.Throws<ArgumentNullException>(() => ImageProcessor.Resize(null, 1, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => ImageProcessor.Resize(frame, 0, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => ImageProcessor.Resize(frame, 1, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => ImageProcessor.Resize(frame, 2, 2, (ImageResizeMode)9));
    }

    [Fact]
    [DisplayName("裁剪返回指定矩形并跳过行尾填充")]
    public void CropReturnsRegion()
    {
        var frame = new ImageFrame(4, 3, PixelFormat.Gray8, 6);
        for (var y = 0; y < 3; y++)
        {
            var row = y * 6;
            for (var x = 0; x < 4; x++) frame.Data.Span[row + x] = (Byte)(y * 4 + x);
            frame.Data.Span[row + 4] = 0xEE;
            frame.Data.Span[row + 5] = 0xEE;
        }

        var result = ImageProcessor.Crop(frame, 1, 1, 2, 2);

        Assert.Equal(2, result.Width);
        Assert.Equal(2, result.Height);
        Assert.Equal(2, result.Stride);
        Assert.Equal(new Byte[] { 5, 6, 9, 10 }, result.Data.ToArray());
    }

    [Fact]
    [DisplayName("裁剪越界或非法尺寸抛出异常")]
    public void CropRejectsOutOfRange()
    {
        var frame = ImageFrame.Create(4, 4, PixelFormat.Gray8);

        Assert.Throws<ArgumentNullException>(() => ImageProcessor.Crop(null, 0, 0, 1, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => ImageProcessor.Crop(frame, -1, 0, 1, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => ImageProcessor.Crop(frame, 0, -1, 1, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => ImageProcessor.Crop(frame, 0, 0, 0, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => ImageProcessor.Crop(frame, 0, 0, 1, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => ImageProcessor.Crop(frame, 0, 0, 5, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => ImageProcessor.Crop(frame, 0, 0, 1, 5));
    }

    [Fact]
    [DisplayName("顺时针旋转 90/180/270 度尺寸与像素位置正确")]
    public void RotateRightAngles()
    {
        var frame = ImageFrame.Create(3, 2, PixelFormat.Gray8);
        // 1 2 3
        // 4 5 6
        for (var i = 0; i < 6; i++) frame.Data.Span[i] = (Byte)(i + 1);

        var r90 = ImageProcessor.Rotate(frame, 90);
        Assert.Equal(2, r90.Width);
        Assert.Equal(3, r90.Height);
        Assert.Equal(new Byte[] { 4, 1, 5, 2, 6, 3 }, r90.Data.ToArray());

        var r180 = ImageProcessor.Rotate(frame, 180);
        Assert.Equal(3, r180.Width);
        Assert.Equal(2, r180.Height);
        Assert.Equal(new Byte[] { 6, 5, 4, 3, 2, 1 }, r180.Data.ToArray());

        var r270 = ImageProcessor.Rotate(frame, 270);
        Assert.Equal(2, r270.Width);
        Assert.Equal(3, r270.Height);
        Assert.Equal(new Byte[] { 3, 6, 2, 5, 1, 4 }, r270.Data.ToArray());
    }

    [Fact]
    [DisplayName("旋转非直角角度抛出异常")]
    public void RotateRejectsOtherAngles()
    {
        var frame = ImageFrame.Create(2, 2, PixelFormat.Gray8);

        Assert.Throws<ArgumentNullException>(() => ImageProcessor.Rotate(null, 90));
        Assert.Throws<ArgumentOutOfRangeException>(() => ImageProcessor.Rotate(frame, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => ImageProcessor.Rotate(frame, 45));
        Assert.Throws<ArgumentOutOfRangeException>(() => ImageProcessor.Rotate(frame, -90));
    }

    [Fact]
    [DisplayName("水平与垂直翻转正确镜像像素")]
    public void FlipMirrors()
    {
        var frame = ImageFrame.Create(3, 2, PixelFormat.Gray8);
        for (var i = 0; i < 6; i++) frame.Data.Span[i] = (Byte)(i + 1);

        Assert.Equal(new Byte[] { 3, 2, 1, 6, 5, 4 }, ImageProcessor.Flip(frame, true, false).Data.ToArray());
        Assert.Equal(new Byte[] { 4, 5, 6, 1, 2, 3 }, ImageProcessor.Flip(frame, false, true).Data.ToArray());
        Assert.Equal(new Byte[] { 6, 5, 4, 3, 2, 1 }, ImageProcessor.Flip(frame, true, true).Data.ToArray());

        var copy = ImageProcessor.Flip(frame, false, false);
        Assert.False(frame.Data.Equals(copy.Data));
        Assert.Equal(frame.Data.ToArray(), copy.Data.ToArray());
    }
    #endregion

    #region 色彩运算
    [Fact]
    [DisplayName("灰度化按 BT.601 系数计算亮度")]
    public void ToGrayscaleUsesBt601()
    {
        var frame = ImageFrame.Create(5, 1, PixelFormat.Rgb24);
        // 黑 白 红 绿 蓝
        frame.Data.Span[0] = 0; frame.Data.Span[1] = 0; frame.Data.Span[2] = 0;
        frame.Data.Span[3] = 255; frame.Data.Span[4] = 255; frame.Data.Span[5] = 255;
        frame.Data.Span[6] = 255; frame.Data.Span[7] = 0; frame.Data.Span[8] = 0;
        frame.Data.Span[9] = 0; frame.Data.Span[10] = 255; frame.Data.Span[11] = 0;
        frame.Data.Span[12] = 0; frame.Data.Span[13] = 0; frame.Data.Span[14] = 255;

        var gray = ImageProcessor.ToGrayscale(frame);

        Assert.Equal(PixelFormat.Gray8, gray.Format);
        Assert.Equal(5, gray.Stride);
        Assert.Equal(new Byte[] { 0, 255, 76, 150, 29 }, gray.Data.ToArray());
    }

    [Fact]
    [DisplayName("Otsu 计算自动阈值并用于二值化")]
    public void OtsuAndBinarize()
    {
        var frame = ImageFrame.Create(4, 1, PixelFormat.Gray8);
        frame.Data.Span[0] = 10;
        frame.Data.Span[1] = 200;
        frame.Data.Span[2] = 60;
        frame.Data.Span[3] = 240;

        Assert.Equal((Byte)60, ImageProcessor.OtsuThreshold(frame));

        var binary = ImageProcessor.Binarize(frame, 60);
        Assert.Equal(PixelFormat.Gray8, binary.Format);
        Assert.Equal(new Byte[] { 0, 255, 255, 255 }, binary.Data.ToArray());
    }

    [Fact]
    [DisplayName("彩色图二值化先按亮度转灰度")]
    public void BinarizeColorFrame()
    {
        var frame = ImageFrame.Create(2, 1, PixelFormat.Rgb24);
        frame.Data.Span[0] = 255; frame.Data.Span[1] = 255; frame.Data.Span[2] = 255;
        frame.Data.Span[3] = 0; frame.Data.Span[4] = 0; frame.Data.Span[5] = 0;

        var binary = ImageProcessor.Binarize(frame, 128);

        Assert.Equal(PixelFormat.Gray8, binary.Format);
        Assert.Equal(new Byte[] { 255, 0 }, binary.Data.ToArray());
    }

    [Fact]
    [DisplayName("亮度与对比度按公式调整并钳位到 0-255")]
    public void AdjustBrightnessAndContrast()
    {
        var frame = ImageFrame.Create(3, 1, PixelFormat.Gray8);
        frame.Data.Span[0] = 0;
        frame.Data.Span[1] = 128;
        frame.Data.Span[2] = 255;

        Assert.Equal(new Byte[] { 50, 178, 255 }, ImageProcessor.Adjust(frame, 50, 1).Data.ToArray());

        var contrast = ImageFrame.Create(2, 1, PixelFormat.Gray8);
        contrast.Data.Span[0] = 64;
        contrast.Data.Span[1] = 192;

        Assert.Equal(new Byte[] { 0, 255 }, ImageProcessor.Adjust(contrast, 0, 2).Data.ToArray());
    }

    [Fact]
    [DisplayName("色彩调整保留 Alpha 通道")]
    public void AdjustKeepsAlpha()
    {
        var frame = ImageFrame.Create(1, 1, PixelFormat.Rgba32);
        frame.Data.Span[0] = 10;
        frame.Data.Span[1] = 20;
        frame.Data.Span[2] = 30;
        frame.Data.Span[3] = 77;

        var result = ImageProcessor.Adjust(frame, 10, 1);

        Assert.Equal((Byte)20, result.Data.Span[0]);
        Assert.Equal((Byte)30, result.Data.Span[1]);
        Assert.Equal((Byte)40, result.Data.Span[2]);
        Assert.Equal((Byte)77, result.Data.Span[3]);
    }

    [Fact]
    [DisplayName("色彩调整非法参数抛出异常")]
    public void AdjustRejectsInvalidArguments()
    {
        var frame = ImageFrame.Create(1, 1, PixelFormat.Gray8);

        Assert.Throws<ArgumentNullException>(() => ImageProcessor.Adjust(null, 0, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => ImageProcessor.Adjust(frame, 256, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => ImageProcessor.Adjust(frame, -256, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => ImageProcessor.Adjust(frame, 0, -0.5));
        Assert.Throws<ArgumentOutOfRangeException>(() => ImageProcessor.Adjust(frame, 0, 11));
        Assert.Throws<ArgumentOutOfRangeException>(() => ImageProcessor.Adjust(frame, Double.NaN, 1));
    }
    #endregion

    #region 边界
    [Fact]
    [DisplayName("所有处理方法都不修改源帧")]
    public void ProcessingDoesNotModifySource()
    {
        var frame = CreateSolid(PixelFormat.Rgba32, 120, 80, 40);
        var before = frame.ToArray();

        ImageProcessor.Convert(frame, PixelFormat.Bgr24);
        ImageProcessor.Resize(frame, 4, 4);
        ImageProcessor.Resize(frame, 4, 4, ImageResizeMode.NearestNeighbor);
        ImageProcessor.Crop(frame, 0, 0, 1, 1);
        ImageProcessor.Rotate(frame, 90);
        ImageProcessor.Flip(frame, true, true);
        ImageProcessor.ToGrayscale(frame);
        ImageProcessor.Binarize(frame, 100);
        ImageProcessor.OtsuThreshold(frame);
        ImageProcessor.Adjust(frame, 20, 1.5);

        Assert.Equal(before, frame.Data.ToArray());
    }

    [Fact]
    [DisplayName("1x1 图像帧的缩放裁剪旋转均可用")]
    public void SinglePixelFrameWorks()
    {
        var frame = CreateSolid(PixelFormat.Rgb24, 11, 22, 33);

        var resized = ImageProcessor.Resize(frame, 2, 2);
        Assert.Equal((Byte)11, ReadPixel(resized, 1, 1).R);

        var cropped = ImageProcessor.Crop(frame, 0, 0, 1, 1);
        Assert.Equal(frame.Data.ToArray(), cropped.Data.ToArray());

        var rotated = ImageProcessor.Rotate(frame, 90);
        Assert.Equal(1, rotated.Width);
        Assert.Equal(frame.Data.ToArray(), rotated.Data.ToArray());
    }
    #endregion

    #region 缩略图与背景铺平
    [Fact]
    [DisplayName("缩略图按最大宽高等比缩放")]
    public void ThumbnailKeepsAspectRatio()
    {
        var frame = ImageFrame.Create(100, 50, PixelFormat.Rgb24);

        var thumb = ImageProcessor.CreateThumbnail(frame, 40, 40);

        Assert.Equal(40, thumb.Width);
        Assert.Equal(20, thumb.Height);
    }

    [Fact]
    [DisplayName("缩略图不放大源图")]
    public void ThumbnailDoesNotUpscale()
    {
        var frame = ImageFrame.Create(10, 10, PixelFormat.Rgb24);

        var thumb = ImageProcessor.CreateThumbnail(frame, 40, 40);

        Assert.Equal(10, thumb.Width);
        Assert.Equal(10, thumb.Height);
    }

    [Fact]
    [DisplayName("缩略图可居中填充到底色画布")]
    public void ThumbnailPadsWithBackground()
    {
        var frame = CreateFilled(100, 50, PixelFormat.Rgb24, 200, 100, 50);

        var thumb = ImageProcessor.CreateThumbnail(frame, 40, 40, ImageResizeMode.Area, background: ImageColor.White);

        Assert.Equal(40, thumb.Width);
        Assert.Equal(40, thumb.Height);
        Assert.Equal(PixelFormat.Rgba32, thumb.Format);
        Assert.Equal(((Byte)255, (Byte)255, (Byte)255), ReadPixel(thumb, 0, 0));
        Assert.Equal(((Byte)200, (Byte)100, (Byte)50), ReadPixel(thumb, 20, 20));
    }

    [Fact]
    [DisplayName("缩略图按覆盖缩放并居中裁剪")]
    public void ThumbnailCoversAndCrops()
    {
        var frame = CreateFilled(100, 50, PixelFormat.Rgb24, 10, 200, 30);

        var thumb = ImageProcessor.CreateThumbnail(frame, 40, 40, ImageResizeMode.Area, fill: true);

        Assert.Equal(40, thumb.Width);
        Assert.Equal(40, thumb.Height);
        Assert.Equal(((Byte)10, (Byte)200, (Byte)30), ReadPixel(thumb, 0, 0));
        Assert.Equal(((Byte)10, (Byte)200, (Byte)30), ReadPixel(thumb, 39, 39));
    }

    [Fact]
    [DisplayName("缩略图覆盖模式保持比例并居中裁剪")]
    public void ThumbnailCoverKeepsAspectRatio()
    {
        // 100×50 蓝底，在源图 (40,20) 放 8×8 红块；覆盖到 40×40 后红块应落在 (12,16) 附近
        var frame = CreateFilled(100, 50, PixelFormat.Rgb24, 0, 0, 255);
        var pixels = frame.GetPixelSpan();
        for (var y = 20; y < 28; y++)
        {
            for (var x = 40; x < 48; x++)
            {
                var i = y * frame.Stride + x * 3;
                pixels[i] = 255;
                pixels[i + 1] = 0;
                pixels[i + 2] = 0;
            }
        }

        var thumb = ImageProcessor.CreateThumbnail(frame, 40, 40, ImageResizeMode.NearestNeighbor, fill: true);

        Assert.Equal(40, thumb.Width);
        Assert.Equal(40, thumb.Height);
        Assert.Equal(((Byte)255, (Byte)0, (Byte)0), ReadPixel(thumb, 12, 16));
        Assert.Equal(((Byte)0, (Byte)0, (Byte)255), ReadPixel(thumb, 39, 0));
    }

    [Fact]
    [DisplayName("缩略图拒绝非法尺寸")]
    public void ThumbnailRejectsInvalidArguments()
    {
        var frame = ImageFrame.Create(4, 4, PixelFormat.Rgb24);

        Assert.Throws<ArgumentNullException>(() => ImageProcessor.CreateThumbnail(null, 4, 4));
        Assert.Throws<ArgumentOutOfRangeException>(() => ImageProcessor.CreateThumbnail(frame, 0, 4));
        Assert.Throws<ArgumentOutOfRangeException>(() => ImageProcessor.CreateThumbnail(frame, 4, -1));
    }

    [Fact]
    [DisplayName("背景铺平按 Source Over 合成半透明像素")]
    public void FlattenBlendsSemiTransparentPixel()
    {
        var frame = ImageFrame.Create(1, 1, PixelFormat.Rgba32);
        frame.Data.Span[0] = 255;
        frame.Data.Span[1] = 0;
        frame.Data.Span[2] = 0;
        frame.Data.Span[3] = 128;

        var flat = ImageProcessor.Flatten(frame);

        Assert.Equal(PixelFormat.Rgba32, flat.Format);
        Assert.Equal(new Byte[] { 255, 127, 127, 255 }, flat.Data.ToArray());
    }

    [Fact]
    [DisplayName("背景铺平保留不透明像素并拒绝空帧")]
    public void FlattenKeepsOpaqueAndRejectsNull()
    {
        var frame = CreateFilled(2, 1, PixelFormat.Rgba32, 12, 34, 56);

        var flat = ImageProcessor.Flatten(frame, ImageColor.Black);

        Assert.Equal(new Byte[] { 12, 34, 56, 255, 12, 34, 56, 255 }, flat.Data.ToArray());
        Assert.Throws<ArgumentNullException>(() => ImageProcessor.Flatten(null));
    }
    #endregion

    #region 辅助
    private static ImageFrame CreateFilled(Int32 width, Int32 height, PixelFormat format, Byte r, Byte g, Byte b)
    {
        var frame = ImageFrame.Create(width, height, format);
        var pixels = frame.GetPixelSpan();
        var bytes = format.GetBytesPerPixel();
        for (var i = 0; i < pixels.Length; i += bytes)
        {
            pixels[i] = r;
            if (bytes > 1) pixels[i + 1] = g;
            if (bytes > 2) pixels[i + 2] = b;
            if (bytes > 3) pixels[i + 3] = 255;
        }

        return frame;
    }

    private static ImageFrame CreateQuadrants()
    {
        var frame = ImageFrame.Create(2, 2, PixelFormat.Rgb24);
        // (0,0) 红
        frame.Data.Span[0] = 255; frame.Data.Span[1] = 0; frame.Data.Span[2] = 0;
        // (1,0) 绿
        frame.Data.Span[3] = 0; frame.Data.Span[4] = 255; frame.Data.Span[5] = 0;
        // (0,1) 蓝
        frame.Data.Span[6] = 0; frame.Data.Span[7] = 0; frame.Data.Span[8] = 255;
        // (1,1) 白
        frame.Data.Span[9] = 255; frame.Data.Span[10] = 255; frame.Data.Span[11] = 255;

        return frame;
    }

    private static ImageFrame CreateSolid(PixelFormat format, Byte r, Byte g, Byte b)
    {
        var frame = ImageFrame.Create(1, 1, format);
        var data = frame.Data.Span;
        switch (format)
        {
            case PixelFormat.Gray8:
                data[0] = (Byte)(0.299 * r + 0.587 * g + 0.114 * b + 0.5);
                break;

            case PixelFormat.Rgb24:
                data[0] = r;
                data[1] = g;
                data[2] = b;
                break;

            case PixelFormat.Bgr24:
                data[0] = b;
                data[1] = g;
                data[2] = r;
                break;

            case PixelFormat.Rgba32:
                data[0] = r;
                data[1] = g;
                data[2] = b;
                data[3] = 255;
                break;

            default:
                data[0] = b;
                data[1] = g;
                data[2] = r;
                data[3] = 255;
                break;
        }

        return frame;
    }

    private static (Byte R, Byte G, Byte B, Byte A) ReadRgba(ImageFrame frame)
    {
        var data = frame.Data.Span;
        switch (frame.Format)
        {
            case PixelFormat.Gray8:
                return (data[0], data[0], data[0], 255);

            case PixelFormat.Rgb24:
                return (data[0], data[1], data[2], 255);

            case PixelFormat.Bgr24:
                return (data[2], data[1], data[0], 255);

            case PixelFormat.Rgba32:
                return (data[0], data[1], data[2], data[3]);

            default:
                return (data[2], data[1], data[0], data[3]);
        }
    }

    private static (Byte R, Byte G, Byte B) ReadPixel(ImageFrame frame, Int32 x, Int32 y)
    {
        var offset = y * frame.Stride + x * 3;

        return (frame.Data.Span[offset], frame.Data.Span[offset + 1], frame.Data.Span[offset + 2]);
    }
    #endregion
}

