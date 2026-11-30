using System;
using System.ComponentModel;

using NewLife.Imaging.Codecs;

using Xunit;

namespace XUnitTest;

/// <summary>Windows 系统图像管线注册测试</summary>
/// <remarks>覆盖适配包并入主包后的 <see cref="WindowsImagingCodec.RegisterAll"/> 快捷注册。</remarks>
public class WindowsImagingRegistrationTests
{
    [Fact]
    [DisplayName("RegisterAll 以高优先级把 HEIC/AVIF 注册到全局表")]
    public void RegistersHeicAndAvif()
    {
        var codecs = WindowsImagingCodec.RegisterAll(["heic", "avif"], 10);
        Assert.Equal(2, codecs.Length);

        var decoder = ImageCodecs.FindDecoder("heic");
        Assert.NotNull(decoder);
        Assert.Contains("Windows Imaging", decoder.Name);
        Assert.NotNull(ImageCodecs.FindDecoder("avif"));
    }
}
