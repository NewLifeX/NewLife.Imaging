using System;
using System.ComponentModel;
using System.Linq;
using NewLife.Imaging;
using NewLife.Imaging.Codecs;
using NewLife.Imaging.Drawing;
using Xunit;

namespace XUnitTest;

/// <summary>抗锯齿绘制与 GIF 编码质量参数测试</summary>
public class AntiAliasAndQualityTests
{
    #region 抗锯齿
    [Fact]
    [DisplayName("DrawLineAntiAliased_斜线_出现中间灰度")]
    public void DrawLineAntiAliased_SlopedLine_HasIntermediateValues()
    {
        var canvas = new ImageCanvas(TestImages.CreateSolid(16, 16, PixelFormat.Gray8, 0, 0, 0));

        canvas.DrawLineAntiAliased(0, 0, 15, 7, ImageColor.White);

        var data = canvas.Frame.ToArray();
        var intermediate = data.Count(v => v > 0 && v < 255);
        Assert.True(intermediate > 0, "斜线应产生中间灰度像素");
    }

    [Fact]
    [DisplayName("DrawLine_硬边线_只有黑白两值")]
    public void DrawLine_HardEdged_OnlyTwoValues()
    {
        var canvas = new ImageCanvas(TestImages.CreateSolid(16, 16, PixelFormat.Gray8, 0, 0, 0));

        canvas.DrawLine(0, 0, 15, 7, ImageColor.White);

        var data = canvas.Frame.ToArray();
        Assert.DoesNotContain(data, v => v > 0 && v < 255);
    }

    [Fact]
    [DisplayName("DrawLineAntiAliased_垂直与水平线_端点被绘制")]
    public void DrawLineAntiAliased_AxisAligned_DrawsEndpoints()
    {
        var canvas = new ImageCanvas(TestImages.CreateSolid(16, 16, PixelFormat.Gray8, 0, 0, 0));

        canvas.DrawLineAntiAliased(2, 4, 12, 4, ImageColor.White);
        canvas.DrawLineAntiAliased(6, 2, 6, 12, ImageColor.White);

        Assert.True(canvas.GetPixel(2, 4).R > 200);
        Assert.True(canvas.GetPixel(12, 4).R > 200);
        Assert.True(canvas.GetPixel(6, 2).R > 200);
        Assert.True(canvas.GetPixel(6, 12).R > 200);
    }

    [Fact]
    [DisplayName("DrawCircleAntiAliased_边缘有过渡_中心为空")]
    public void DrawCircleAntiAliased_SmoothEdge()
    {
        var canvas = new ImageCanvas(TestImages.CreateSolid(32, 32, PixelFormat.Gray8, 0, 0, 0));

        canvas.DrawCircleAntiAliased(16, 16, 10, ImageColor.White);

        Assert.Equal(0, canvas.GetPixel(16, 16).R);
        var data = canvas.Frame.ToArray();
        Assert.True(data.Count(v => v > 0 && v < 255) > 0, "圆周应有过渡像素");
        Assert.True(data.Max() > 200, "圆周主体应接近纯白");
    }

    [Fact]
    [DisplayName("DrawPolygonAntiAliased_三角形边被绘制")]
    public void DrawPolygonAntiAliased_DrawsEdges()
    {
        var canvas = new ImageCanvas(TestImages.CreateSolid(32, 32, PixelFormat.Gray8, 0, 0, 0));

        canvas.DrawPolygonAntiAliased([new ImagePoint(4, 4), new ImagePoint(28, 10), new ImagePoint(16, 28)], ImageColor.White);

        Assert.True(canvas.GetPixel(4, 4).R > 150);
        Assert.Equal(0, canvas.GetPixel(16, 16).R);
    }

    [Fact]
    [DisplayName("DrawLineAntiAliased_受裁剪区约束")]
    public void DrawLineAntiAliased_RespectsClip()
    {
        var canvas = new ImageCanvas(TestImages.CreateSolid(32, 16, PixelFormat.Gray8, 0, 0, 0));

        canvas.SetClip(0, 0, 8, 16);
        canvas.DrawLineAntiAliased(0, 8, 31, 8, ImageColor.White);

        Assert.True(canvas.GetPixel(4, 8).R > 200);
        Assert.Equal(0, canvas.GetPixel(20, 8).R);
    }
    #endregion

    #region GIF 编码质量
    [Fact]
    [DisplayName("Encode_低质量_调色板颜色数减少")]
    public void Encode_LowQuality_FewerColors()
    {
        var frame = TestImages.CreateNoise(32, 32);

        var high = new GifCodec().Encode(frame, 95);
        var low = new GifCodec().Encode(frame, 20);

        // 低质量应使用更小的全局调色板
        var highBits = (high[10] & 7) + 1;
        var lowBits = (low[10] & 7) + 1;
        Assert.True(lowBits <= highBits, $"低质量调色板位数 {lowBits} 应不大于高质量 {highBits}");
        Assert.True(low.Length <= high.Length, "低质量文件不应更大");
    }

    [Fact]
    [DisplayName("Encode_高质量_保持256色且可解码")]
    public void Encode_HighQuality_Keeps256Colors()
    {
        var frame = TestImages.CreateNoise(16, 16);

        var data = new GifCodec().Encode(frame, 90);
        var bits = (data[10] & 7) + 1;

        Assert.Equal(8, bits);
        Assert.Equal(16, new GifCodec().Decode(data).Width);
    }

    [Fact]
    [DisplayName("Encode_质量1_仍有可解调色板")]
    public void Encode_MinimalQuality_Decodable()
    {
        var frame = TestImages.CreateNoise(8, 8);

        var data = new GifCodec().Encode(frame, 1);
        var decoded = new GifCodec().Decode(data);

        Assert.Equal(8, decoded.Width);
        Assert.Equal(8, decoded.Height);
    }
    #endregion
}
