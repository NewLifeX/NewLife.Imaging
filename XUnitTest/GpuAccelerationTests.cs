using System;
using System.ComponentModel;
using NewLife.Imaging;
using NewLife.Imaging.Codecs;
using NewLife.Imaging.Processing;
using Xunit;

namespace XUnitTest;

/// <summary>GPU 加速路径与 CPU 回退测试</summary>
public class GpuAccelerationTests
{
    [Fact]
    [DisplayName("GaussianBlur_GPU与CPU结果一致或自动回退")]
    public void GpuMatchesCpuOrFallsBack()
    {
        var source = TestImages.CreateNoise(1024, 1024);
        var old = ImageProcessor.GpuEnabled;
        try
        {
            ImageProcessor.GpuEnabled = false;
            var cpu = ImageProcessor.GaussianBlur(source, 1.2);

            ImageProcessor.GpuEnabled = true;
            var gpu = ImageProcessor.GaussianBlur(source, 1.2);

            Assert.Equal(cpu.ToArray(), gpu.ToArray());
        }
        finally
        {
            ImageProcessor.GpuEnabled = old;
        }
    }

    [Fact]
    [DisplayName("JPEG_可选nvJPEG解码_尺寸正确且平均误差小")]
    public void JpegGpuDecodeMatchesCpu()
    {
        var source = TestImages.CreateGradient(128, 96);
        var jpeg = new JpegCodec().Encode(source, 90);

        var cpu = ImageCodecs.Decode(jpeg, new ImageDecodeOptions { Format = PixelFormat.Rgba32 });
        var gpu = ImageCodecs.Decode(jpeg, new ImageDecodeOptions { Format = PixelFormat.Rgba32, UseGpu = true });

        Assert.Equal(cpu.Width, gpu.Width);
        Assert.Equal(cpu.Height, gpu.Height);

        var a = cpu.ToArray();
        var b = gpu.ToArray();
        Assert.Equal(a.Length, b.Length);

        var sum = 0L;
        for (var i = 0; i < a.Length; i++) sum += Math.Abs(a[i] - b[i]);
        Assert.InRange(sum / (Double)a.Length, 0, 3);
    }
}
