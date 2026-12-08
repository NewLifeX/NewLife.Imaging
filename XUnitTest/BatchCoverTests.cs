using System.ComponentModel;
using NewLife.Imaging;
using NewLife.Imaging.Codecs;
using NewLife.Imaging.Composition;
using NewLife.Imaging.Drawing;
using NewLife.Imaging.Rendering;
using Xunit;

namespace XUnitTest;

/// <summary>批量封面与索引测试</summary>
public class BatchCoverTests
{
    #region 辅助
    private static Byte[] Image(Int32 width, Int32 height, ImageColor color)
    {
        var frame = ImageFrame.Create(width, height, PixelFormat.Rgba32);
        new RenderCanvas(frame).Clear(color);

        return ImageCodecs.Encode(frame, "png");
    }

    private static String TempDir()
    {
        var path = Path.Combine(Path.GetTempPath(), "nlcover-" + Guid.NewGuid().ToString("N"));

        return path;
    }
    #endregion

    [Fact]
    [DisplayName("批量输出封面、缩略图与索引文件")]
    public void BuildWritesCoverThumbnailAndIndex()
    {
        var dir = TempDir();
        try
        {
            var batch = new BatchCoverBuilder(dir) { Width = 200, Height = 120, ThumbnailWidth = 40, TitleHeight = 0 };
            var index = batch.Build([("a.jpg", Image(400, 400, ImageColor.Red)), ("b:?.png", Image(400, 100, ImageColor.Blue))]);

            Assert.Equal(2, index.Items.Count);
            Assert.Equal("001-a", index.Items[0].Cover.Replace(".png", String.Empty));
            Assert.StartsWith("002-", index.Items[1].Cover);
            Assert.DoesNotContain(":", index.Items[1].Cover);
            Assert.DoesNotContain("?", index.Items[1].Cover);
            Assert.EndsWith(".thumb.png", index.Items[0].Thumbnail);

            var coverFile = index.Items[0].Cover;
            var thumbFile = index.Items[0].Thumbnail;
            var secondFile = index.Items[1].Cover;
            foreach (var file in new[] { coverFile, thumbFile, secondFile, index.Items[1].Thumbnail })
                Assert.True(File.Exists(Path.Combine(dir, file)), file);

            var cover = ImageCodecs.Decode(File.ReadAllBytes(Path.Combine(dir, coverFile)));
            var thumb = ImageCodecs.Decode(File.ReadAllBytes(Path.Combine(dir, thumbFile)));
            Assert.Equal(200, cover.Width);
            Assert.Equal(120, cover.Height);
            Assert.Equal(40, thumb.Width);
            Assert.Equal(24, thumb.Height);
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }
    }

    [Fact]
    [DisplayName("封面按区域等比填充并居中裁剪")]
    public void RenderFillsAndCrops()
    {
        var batch = new BatchCoverBuilder(TempDir()) { Width = 100, Height = 100, TitleHeight = 0, Background = ImageColor.Black };
        var source = ImageCodecs.Decode(Image(400, 100, ImageColor.Red));

        var cover = batch.Render(source);

        // 宽图铺满后左右溢出被裁掉，四角与中心都应是图片像素，而不是背景
        Assert.Equal(100, cover.Width);
        var canvas = new ImageCanvas(cover);
        foreach (var (x, y) in new[] { (0, 0), (99, 0), (0, 99), (99, 99), (50, 50) })
        {
            var pixel = canvas.GetPixel(x, y);
            Assert.True(pixel.R > 200, $"({x},{y}) R={pixel.R}");
        }
    }

    [Fact]
    [DisplayName("索引 JSON 可往返还原")]
    public void IndexJsonRoundTrips()
    {
        var dir = TempDir();
        try
        {
            var batch = new BatchCoverBuilder(dir) { Width = 60, Height = 40, ThumbnailWidth = 0, TitleHeight = 0 };
            var index = batch.Build([("标题引号\"与反斜杠\\", Image(120, 80, ImageColor.Green))]);

            var json = index.ToJson();
            var again = CoverIndex.FromJson(json);

            Assert.Equal(60, again.Width);
            Assert.Equal(40, again.Height);
            Assert.Single(again.Items);
            Assert.Equal(index.Items[0].Name, again.Items[0].Name);
            Assert.Equal(index.Items[0].Cover, again.Items[0].Cover);
            Assert.Null(again.Items[0].Thumbnail);
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }
    }

    [Fact]
    [DisplayName("空输入不产生文件且索引为空")]
    public void EmptyInputProducesEmptyIndex()
    {
        var dir = TempDir();
        try
        {
            var index = new BatchCoverBuilder(dir).Build([]);

            Assert.Empty(index.Items);
            Assert.False(File.Exists(Path.Combine(dir, "index.json")));
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }
    }
}
