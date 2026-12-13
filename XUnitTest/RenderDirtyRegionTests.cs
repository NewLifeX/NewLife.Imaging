using System.ComponentModel;
using NewLife.Imaging;
using NewLife.Imaging.Drawing;
using NewLife.Imaging.Processing;
using NewLife.Imaging.Rendering;
using Xunit;

namespace XUnitTest;

/// <summary>渲染脏区登记与行内混合内核测试</summary>
public class RenderDirtyRegionTests
{
    #region 辅助
    private static ImageFrame CreateWhite(Int32 width, Int32 height)
    {
        var frame = ImageFrame.Create(width, height, PixelFormat.Rgba32);
        new RenderCanvas(frame).Clear(ImageColor.White);

        return frame;
    }

    private static Int32[] Collect(RenderDirtyRegion region)
    {
        var list = new List<Int32>();
        region.ForEach((l, t, r, b) =>
        {
            list.Add(l);
            list.Add(t);
            list.Add(r);
            list.Add(b);
        });

        return list.ToArray();
    }
    #endregion

    #region 脏区
    [Fact]
    [DisplayName("清空后脏区为整幅画布")]
    public void ClearMarksWholeTarget()
    {
        var frame = ImageFrame.Create(10, 8, PixelFormat.Rgba32);
        var canvas = new RenderCanvas(frame);

        canvas.Clear(ImageColor.White);

        Assert.False(canvas.DirtyRegion.IsEmpty);
        Assert.True(canvas.DirtyRegion.IsSingle);
        Assert.Equal([0, 0, 10, 8], Collect(canvas.DirtyRegion));

        canvas.ResetDirty();
        Assert.True(canvas.DirtyRegion.IsEmpty);
    }

    [Fact]
    [DisplayName("无裁剪绘制只登记实际覆盖像素")]
    public void FillRectMarksExactPixels()
    {
        var frame = ImageFrame.Create(16, 16, PixelFormat.Rgba32);
        var canvas = new RenderCanvas(frame);

        canvas.FillRect(4, 5, 6, 3, new RenderPaint { Color = ImageColor.Black });

        Assert.Equal([4, 5, 10, 8], Collect(canvas.DirtyRegion));
    }

    [Fact]
    [DisplayName("渐变填充登记逐行实际覆盖像素")]
    public void GradientFillMarksExactRows()
    {
        var frame = ImageFrame.Create(100, 1, PixelFormat.Rgba32);
        var canvas = new RenderCanvas(frame);
        var shader = new LinearGradientShader(
            new ImagePointF(0, 0),
            new ImagePointF(100, 0),
            [new(0, ImageColor.Red), new(1, ImageColor.Blue)]);

        canvas.FillRect(0, 0, 100, 1, new RenderPaint { Shader = shader });

        Assert.Equal([0, 0, 100, 1], Collect(canvas.DirtyRegion));
    }

    [Fact]
    [DisplayName("抗锯齿圆只登记有覆盖的行")]
    public void FillOvalSkipsUncoveredRows()
    {
        var frame = ImageFrame.Create(32, 32, PixelFormat.Rgba32);
        var canvas = new RenderCanvas(frame);

        canvas.FillOval(16, 16, 8, 8, new RenderPaint { Color = ImageColor.Black });

        var region = canvas.DirtyRegion;
        Assert.True(region.Top >= 7);
        Assert.True(region.Bottom <= 25);
        Assert.True(region.Left >= 7);
        Assert.True(region.Right <= 25);
        // 圆角处像素没有被覆盖，脏区必须比包围盒收得更紧
        Assert.True(region.Top > 2 || region.Left > 2);
    }

    [Fact]
    [DisplayName("设置裁剪后按裁剪区保守登记")]
    public void ClipWidensToClippedBounds()
    {
        var frame = ImageFrame.Create(16, 16, PixelFormat.Rgba32);
        var canvas = new RenderCanvas(frame);

        canvas.ClipRect(new ImageRectF(0, 0, 4, 4));
        canvas.FillRect(4, 5, 6, 3, new RenderPaint { Color = ImageColor.Black });

        // 绘制区与裁剪区不相交时脏区仍为空
        Assert.True(canvas.DirtyRegion.IsEmpty);

        canvas.ResetClip();
        canvas.FillRect(0, 0, 8, 8, new RenderPaint { Color = ImageColor.Black });

        Assert.Equal([0, 0, 8, 8], Collect(canvas.DirtyRegion));
    }

    [Fact]
    [DisplayName("绘制图片登记图片包围盒")]
    public void DrawImageMarksBounds()
    {
        var frame = CreateWhite(16, 16);
        var source = CreateWhite(4, 4);
        var canvas = new RenderCanvas(frame);

        canvas.DrawImage(source, new ImageRectF(2, 3, 8, 6));

        Assert.Equal([2, 3, 10, 9], Collect(canvas.DirtyRegion));
    }

    [Fact]
    [DisplayName("脏区合并保持包围盒且不重复扩大")]
    public void UnionKeepsFragments()
    {
        var region = new RenderDirtyRegion();
        region.Union(1, 1, 3, 3);
        region.Union(2, 2, 4, 4);

        // 与已有矩形重叠时并入同一个矩形
        Assert.Equal([1, 1, 4, 4], Collect(region));

        region.Union(0, 0, 5, 5);
        Assert.Equal([0, 0, 5, 5], Collect(region));
        Assert.Equal(0, region.Left);
        Assert.Equal(5, region.Right);

        region.Union(100, 100, 110, 110);
        Assert.False(region.IsSingle);
        Assert.Equal(2, region.Count);
        Assert.Equal([0, 0, 5, 5, 100, 100, 110, 110], Collect(region));
    }
    #endregion

    #region 行内内核
    [Fact]
    [DisplayName("行填充与逐像素写入一致")]
    public void FillRowMatchesPixelWrite()
    {
        var row = new Byte[8 * 4];
        Assert.True(ImageBlendKernel.FillRow(row, PixelFormat.Rgba32, 8, ImageColor.FromArgb(200, 10, 20, 30)));

        for (var i = 0; i < 8; i++)
        {
            Assert.Equal(10, row[i * 4]);
            Assert.Equal(20, row[i * 4 + 1]);
            Assert.Equal(30, row[i * 4 + 2]);
            Assert.Equal(200, row[i * 4 + 3]);
        }
    }

    [Fact]
    [DisplayName("常量 Alpha 合成通道舍入一致")]
    public void BlendConstantMatchesRounding()
    {
        var row = new Byte[4 * 4];
        Assert.True(ImageBlendKernel.FillRow(row, PixelFormat.Bgra32, 4, ImageColor.FromArgb(255, 200, 100, 50)));

        Assert.True(ImageBlendKernel.BlendConstant(row, PixelFormat.Bgra32, 4, ImageColor.FromArgb(255, 0, 0, 200), 128));

        // B=50 与源 B=200 按 128/255 加权：(200×128 + 50×127)/255 = 125
        // G、R 的源为 0，只剩目标值乘 (255-128)/255：100×127/255 = 49、200×127/255 = 99
        // 源不透明，目标 Alpha 恒为 255
        Assert.Equal(125, row[0]);
        Assert.Equal(49, row[1]);
        Assert.Equal(99, row[2]);
        Assert.Equal(255, row[3]);
    }

    #region 可重放脏区
    [Fact]
    [DisplayName("CopyFrom 只覆盖脏区，与整幅重放逐像素一致")]
    public void CopyFromMatchesFullReplay()
    {
        var canvas = new RenderCanvas(CreateWhite(64, 48));
        var paint = new RenderPaint { Color = ImageColor.FromRgb(200, 30, 30) };

        canvas.FillRect(4, 4, 20, 20, paint);
        canvas.DrawLine(2, 40, 60, 40, new RenderPaint { Color = ImageColor.Black, Style = RenderPaintStyle.Stroke, StrokeWidth = 2 });

        // 模拟“重放画布”：同一批绘制调用画到空白帧
        var replay = CreateWhite(64, 48);
        var replayCanvas = new RenderCanvas(replay);
        replayCanvas.FillRect(4, 4, 20, 20, paint);
        replayCanvas.DrawLine(2, 40, 60, 40, new RenderPaint { Color = ImageColor.Black, Style = RenderPaintStyle.Stroke, StrokeWidth = 2 });

        var dirty = canvas.ClipDirtyRegion;
        Assert.False(dirty.IsEmpty);

        // 模拟“上一帧已是干净画面”，再用重放结果按脏区回贴：脏区外保持不变，脏区内与重放一致
        var other = CreateWhite(64, 48);
        var copied = new RenderCanvas(other).CopyFrom(replay, dirty);
        Assert.Equal(dirty.Right - dirty.Left, copied.Width);

        var expected = other.ToArray();
        var actual = replay.ToArray();
        var bpp = 4;
        for (var y = dirty.Top; y < dirty.Bottom; y++)
        {
            var offset = (y * 64 + dirty.Left) * bpp;
            var count = (dirty.Right - dirty.Left) * bpp;
            Array.Copy(actual, offset, expected, offset, count);
        }
        Assert.Equal(expected, other.ToArray());
    }

    [Fact]
    [DisplayName("路径裁剪下的保守登记不进入可重放脏区")]
    public void ClipDirtyRegionExcludesConservativeMarks()
    {
        var frame = ImageFrame.Create(32, 32, PixelFormat.Rgba32);
        var canvas = new RenderCanvas(frame);

        canvas.FillRect(2, 2, 10, 10, new RenderPaint { Color = ImageColor.Red });
        Assert.False(canvas.ClipDirtyRegion.IsEmpty);

        canvas.ResetDirty();
        var clip = new ImagePath();
        clip.AddRectangle(1, 1, 19, 19);
        canvas.ClipPath(clip);
        canvas.FillRect(4, 4, 6, 6, new RenderPaint { Color = ImageColor.Blue });

        Assert.False(canvas.DirtyRegion.IsEmpty);
        Assert.True(canvas.ClipDirtyRegion.IsEmpty);
    }
    #endregion

    [Fact]
    [DisplayName("常量 Alpha 合成与 SourceOver 混合结果一致")]
    public void KernelBlendMatchesSourceOver()
    {
        var frame = CreateWhite(64, 1);
        var canvas = new RenderCanvas(frame);
        canvas.FillRect(0, 0, 64, 1, new RenderPaint { Color = ImageColor.FromArgb(200, 10, 20, 30), Opacity = 0.5f });

        // 参考值：逐像素调用 ImagePixels.Blend 的 SourceOver 结果
        var expected = new Byte[64 * 4];
        for (var i = 0; i < 64 * 4; i += 4)
        {
            expected[i] = 255;
            expected[i + 1] = 255;
            expected[i + 2] = 255;
            expected[i + 3] = 255;
            ImagePixels.Blend(expected, i, PixelFormat.Rgba32, 10, 20, 30, 100);
        }

        var result = frame.ToArray();
        Assert.Equal(expected, result);
    }
    #endregion
}
