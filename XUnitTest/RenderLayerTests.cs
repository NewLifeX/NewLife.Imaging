using System.ComponentModel;
using NewLife.Imaging;
using NewLife.Imaging.Codecs;
using NewLife.Imaging.Drawing;
using NewLife.Imaging.Rendering;
using Xunit;

namespace XUnitTest;

/// <summary>离屏图层按脏区合成回父画布的测试（REND-18）</summary>
public class RenderLayerTests
{
    #region 辅助
    private static ImageFrame CreateWhite(Int32 width, Int32 height, RenderCanvas[] holder = null)
    {
        var frame = ImageFrame.Create(width, height, PixelFormat.Rgba32);
        var canvas = new RenderCanvas(frame);
        canvas.Clear(ImageColor.White);
        if (holder != null) holder[0] = canvas;

        return frame;
    }

    private static ImageColor Pixel(ImageFrame frame, Int32 x, Int32 y) => new ImageCanvas(frame).GetPixel(x, y);
    #endregion

    [Fact]
    [DisplayName("图层只把脏区覆盖回父画布，脏区外像素保持原样")]
    public void CompositeOnlyOverwritesDirtyRegion()
    {
        var parentFrames = new RenderCanvas[1];
        var parent = CreateWhite(64, 48, parentFrames);
        var parentCanvas = parentFrames[0];

        // 先在父画布上放一块背景，确保脏区外内容不被图层覆盖
        parentCanvas.FillRect(0, 0, 64, 48, new RenderPaint { Color = ImageColor.FromRgb(20, 30, 40) });

        var layer = new RenderLayer(parentCanvas, 32, 20, 10, 8);
        layer.Canvas.Clear(ImageColor.Green);
        layer.Canvas.ResetDirty();
        layer.Canvas.FillRect(4, 4, 6, 6, new RenderPaint { Color = ImageColor.Red });

        var covered = layer.Composite(parentCanvas);

        // 合成区域应等于脏区映射到父画布后的矩形
        Assert.Equal(14, covered.X);
        Assert.Equal(12, covered.Y);
        Assert.Equal(6, covered.Width);
        Assert.Equal(6, covered.Height);

        // 脏区内为图层内容
        Assert.Equal(ImageColor.Red, Pixel(parent, 14, 12));
        Assert.Equal(ImageColor.Red, Pixel(parent, 19, 17));

        // 脏区外仍是父画布原背景
        Assert.Equal(ImageColor.FromRgb(20, 30, 40), Pixel(parent, 13, 12));
        Assert.Equal(ImageColor.FromRgb(20, 30, 40), Pixel(parent, 0, 0));
        Assert.Equal(ImageColor.FromRgb(20, 30, 40), Pixel(parent, 63, 47));
    }

    [Fact]
    [DisplayName("传入显式脏区时只合成该区域")]
    public void CompositeRespectsExplicitDirtyRegion()
    {
        var parentFrames = new RenderCanvas[1];
        var parent = CreateWhite(40, 40, parentFrames);

        var layer = new RenderLayer(parentFrames[0], 20, 20, 0, 0);
        layer.Canvas.Clear(ImageColor.Blue);

        var dirty = new RenderDirtyRegion();
        dirty.Union(5, 5, 10, 10);
        var covered = layer.Composite(parentFrames[0], dirty);

        Assert.Equal(new ImageRect(5, 5, 5, 5), covered);
        Assert.Equal(ImageColor.Blue, Pixel(parent, 5, 5));
        Assert.Equal(ImageColor.White, Pixel(parent, 4, 4));
        Assert.Equal(ImageColor.White, Pixel(parent, 10, 10));
    }

    [Fact]
    [DisplayName("图层超出父画布边界时按交集裁剪")]
    public void CompositeClipsLayerToTargetBounds()
    {
        var parentFrames = new RenderCanvas[1];
        var parent = CreateWhite(32, 32, parentFrames);

        // 图层右下角越过父画布，合成区域需裁剪
        var layer = new RenderLayer(parentFrames[0], 16, 16, 24, 24);
        layer.Canvas.Clear(ImageColor.Red);

        var covered = layer.Composite(parentFrames[0]);

        Assert.Equal(new ImageRect(24, 24, 8, 8), covered);
        Assert.Equal(ImageColor.Red, Pixel(parent, 31, 31));
        Assert.Equal(ImageColor.White, Pixel(parent, 23, 23));
    }

    [Fact]
    [DisplayName("空脏区不合成任何像素")]
    public void CompositeWithoutDirtyDoesNothing()
    {
        var parentFrames = new RenderCanvas[1];
        var parent = CreateWhite(16, 16, parentFrames);

        var layer = new RenderLayer(parentFrames[0], 8, 8, 0, 0);
        layer.Canvas.ResetDirty();
        var covered = layer.Composite(parentFrames[0]);

        Assert.Equal(0, covered.Width);
        Assert.Equal(ImageColor.White, Pixel(parent, 0, 0));
    }

    [Fact]
    [DisplayName("图层与父画布像素格式不一致时拒绝合成")]
    public void CompositeRejectsFormatMismatch()
    {
        var parent = new RenderCanvas(ImageFrame.Create(16, 16, PixelFormat.Bgra32));
        var layer = new RenderLayer(8, 8, PixelFormat.Rgba32, 0, 0);
        layer.Canvas.Clear(ImageColor.Red);

        Assert.Throws<ArgumentException>(() => layer.Composite(parent));
    }

    [Fact]
    [DisplayName("合成结果与直接在父画布绘制一致")]
    public void CompositeMatchesDirectDraw()
    {
        var parentFrames = new RenderCanvas[1];
        var direct = CreateWhite(48, 48, parentFrames);
        var directCanvas = parentFrames[0];

        var layerParentFrames = new RenderCanvas[1];
        var layered = CreateWhite(48, 48, layerParentFrames);
        var layeredCanvas = layerParentFrames[0];

        var paint = new RenderPaint { Color = ImageColor.FromRgb(200, 30, 30) };
        var stroke = new RenderPaint { Color = ImageColor.Black, Style = RenderPaintStyle.Stroke, StrokeWidth = 2 };

        // 直接画在父画布
        directCanvas.FillRect(6, 6, 20, 14, paint);
        directCanvas.DrawLine(2, 30, 40, 30, stroke);

        // 画在图层后合成
        var layer = new RenderLayer(layeredCanvas, 48, 48, 0, 0);
        layer.Canvas.Clear(ImageColor.White);
        layer.Canvas.FillRect(6, 6, 20, 14, paint);
        layer.Canvas.DrawLine(2, 30, 40, 30, stroke);
        layer.Composite(layeredCanvas);

        Assert.Equal(direct.ToArray(), layered.ToArray());
    }

    [Fact]
    [DisplayName("重置脏区后再次合成为空")]
    public void ResetDirtyAfterComposite()
    {
        var parentFrames = new RenderCanvas[1];
        var parent = CreateWhite(24, 24, parentFrames);

        var layer = new RenderLayer(parentFrames[0], 12, 12, 0, 0);
        layer.Canvas.FillRect(0, 0, 4, 4, new RenderPaint { Color = ImageColor.Red });
        layer.Composite(parentFrames[0]);
        layer.ResetDirty();

        Assert.True(layer.DirtyRegion.IsEmpty);
        Assert.Equal(0, layer.Composite(parentFrames[0]).Width);
    }
}
