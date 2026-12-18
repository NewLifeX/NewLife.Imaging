using System.ComponentModel;
using NewLife.Imaging;
using NewLife.Imaging.Codecs;
using NewLife.Imaging.Processing;
using Xunit;

namespace XUnitTest;

/// <summary>图像文件门面测试</summary>
[DisplayName("图像文件门面")]
public class ImageFileTests
{
    [Fact]
    [DisplayName("保存后加载 PNG 保持像素")]
    public void SaveAndLoadPngRoundTrips()
    {
        var dir = CreateTempDirectory();
        try
        {
            var path = Path.Combine(dir, "pixel.png");
            var frame = ImageFrame.Create(2, 2, PixelFormat.Rgba32);
            frame.Data.Span[0] = 12;
            frame.Data.Span[1] = 34;
            frame.Data.Span[2] = 56;
            frame.Data.Span[3] = 255;

            ImageFile.Save(frame, path);
            var loaded = ImageFile.Load(path);

            Assert.Equal(2, loaded.Width);
            Assert.Equal(2, loaded.Height);
            Assert.Equal(new Byte[] { 12, 34, 56, 255 }, loaded.GetPixelSpan()[..4].ToArray());
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    [DisplayName("保存 JPEG 可指定质量并回读")]
    public void SaveJpegWithQuality()
    {
        var dir = CreateTempDirectory();
        try
        {
            var path = Path.Combine(dir, "photo.jpg");
            var frame = CreateGradient(64, 32);

            ImageFile.Save(frame, path, 80);
            var loaded = ImageFile.Load(path);

            Assert.Equal(64, loaded.Width);
            Assert.Equal(32, loaded.Height);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    [DisplayName("加载缩略图保持比例")]
    public void LoadThumbnailKeepsAspectRatio()
    {
        var dir = CreateTempDirectory();
        try
        {
            var path = Path.Combine(dir, "wide.png");
            ImageFile.Save(CreateGradient(100, 50), path);

            var thumb = ImageFile.LoadThumbnail(path, 40, 40);

            Assert.Equal(40, thumb.Width);
            Assert.Equal(20, thumb.Height);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    [DisplayName("加载缩略图 fill 输出固定方图")]
    public void LoadThumbnailFillReturnsSquare()
    {
        var dir = CreateTempDirectory();
        try
        {
            var path = Path.Combine(dir, "wide.png");
            ImageFile.Save(CreateGradient(100, 50), path);

            var thumb = ImageFile.LoadThumbnail(path, 40, 40, fill: true);

            Assert.Equal(40, thumb.Width);
            Assert.Equal(40, thumb.Height);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    [DisplayName("读取文件头信息不解码像素")]
    public void GetInfoReadsHeader()
    {
        var dir = CreateTempDirectory();
        try
        {
            var path = Path.Combine(dir, "info.png");
            ImageFile.Save(CreateGradient(12, 7), path);

            var info = ImageFile.GetInfo(path);

            Assert.NotNull(info);
            Assert.Equal(12, info.Width);
            Assert.Equal(7, info.Height);
            Assert.Equal("PNG", info.Format);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    [DisplayName("普通 PNG 只读 64KB 前缀即可取得信息，不分配整文件缓冲")]
    public void GetInfoReadsOnlyBoundedPrefix()
    {
        var dir = CreateTempDirectory();
        try
        {
            var path = Path.Combine(dir, "large.bin");
            var data = new PngCodec().Encode(CreateGradient(12, 7));
            using (var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write))
            {
                file.Write(data);
                file.SetLength(ImageFile.DefaultPrefixLength * 8);
            }

            var info = ImageFile.GetInfo(path);

            Assert.NotNull(info);
            Assert.Equal((12, 7, "PNG"), (info.Width, info.Height, info.Format));
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    [DisplayName("读取 JPEG 注释元数据")]
    public void GetMetadataReadsComment()
    {
        var dir = CreateTempDirectory();
        try
        {
            var path = Path.Combine(dir, "comment.jpg");
            ImageFile.Save(CreateGradient(16, 16), path, new JpegEncodeOptions
            {
                Quality = 80,
                Metadata = new ImageMetadata { Comment = "hello-image" },
            });

            var metadata = ImageFile.GetMetadata(path);

            Assert.NotNull(metadata);
            Assert.Equal("hello-image", metadata.Comment);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    [DisplayName("无扩展名保存抛参数异常")]
    public void SaveWithoutExtensionThrows()
    {
        var frame = CreateGradient(2, 2);

        Assert.Throws<ArgumentException>(() => ImageFile.Save(frame, "no-extension"));
    }

    [Fact]
    [DisplayName("空路径加载抛参数异常")]
    public void LoadNullThrows()
    {
        Assert.Throws<ArgumentNullException>(() => ImageFile.Load(null));
    }

    private static String CreateTempDirectory()
    {
        var path = Path.Combine(Path.GetTempPath(), "NewLife.Imaging.Tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);

        return path;
    }

    private static ImageFrame CreateGradient(Int32 width, Int32 height)
    {
        var frame = ImageFrame.Create(width, height, PixelFormat.Rgb24);
        var pixels = frame.GetPixelSpan();
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                var i = y * frame.Stride + x * 3;
                pixels[i] = (Byte)(x * 255 / width);
                pixels[i + 1] = (Byte)(y * 255 / height);
                pixels[i + 2] = (Byte)((x + y) & 0xFF);
            }
        }

        return frame;
    }
}
