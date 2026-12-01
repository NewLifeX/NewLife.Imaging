using NewLife.Imaging;
using NewLife.Imaging.Codecs;
using NewLife.Imaging.Codecs.Jxl;
using System.ComponentModel;
using Xunit;

namespace XUnitTest;

/// <summary>JPEG XL 纯托管解码的健壮性测试</summary>
/// <remarks>
/// JPEG XL 文件来自网络，损坏或截断时必须抛出「数据不合法」类异常，
/// 不允许把下标越界、空引用、内存耗尽等实现细节异常暴露给调用方。
/// 模糊测试统一带像素上限，避免被篡改的尺寸头在测试机上触发几十 GB 的分配。
/// </remarks>
public class JxlRobustnessTests
{
    /// <summary>模糊测试统一使用的像素上限，防止篡改后的尺寸头触发巨量分配</summary>
    private static readonly ImageDecodeOptions _options = new() { MaxPixels = 4_000_000 };

    private static readonly String[] _samples =
    [
        "libjxl-lossless-gray.jxl",
        "libjxl-lossless-rgb.jxl",
        "libjxl-lossless-rgba.jxl",
        "libjxl-lossless-palette.jxl",
        "libjxl-lossless-groups.jxl",
        "libjxl-container.jxl",
    ];

    [Fact]
    [DisplayName("逐字节截断的 JPEG XL 只抛出可预期异常")]
    public void TruncatedInputThrowsExpectedExceptions()
    {
        var decoder = new JxlDecoder();
        foreach (var name in _samples)
        {
            var data = ReadFile(name);
            var stride = Math.Max(1, data.Length / 96);
            for (var length = 0; length < data.Length; length += stride)
            {
                AssertWellBehaved(decoder, data.AsSpan(0, length).ToArray(), $"{name} 截断到 {length} 字节");
            }

            // 末尾几十个长度逐个覆盖，那里最容易触发「刚好读过头」的问题
            for (var length = Math.Max(0, data.Length - 32); length < data.Length; length++)
            {
                AssertWellBehaved(decoder, data.AsSpan(0, length).ToArray(), $"{name} 截断到 {length} 字节");
            }
        }
    }

    [Fact]
    [DisplayName("随机篡改的 JPEG XL 只抛出可预期异常")]
    public void CorruptedInputThrowsExpectedExceptions()
    {
        var decoder = new JxlDecoder();
        var seed = 20261202u;
        foreach (var name in _samples)
        {
            var data = ReadFile(name);
            for (var round = 0; round < 128; round++)
            {
                var mutated = data.ToArray();
                for (var i = 0; i < 4; i++)
                {
                    seed = seed * 1664525 + 1013904223;
                    var index = (Int32)(seed >> 8) % mutated.Length;
                    seed = seed * 1664525 + 1013904223;
                    mutated[index] = (Byte)(seed >> 16);
                }

                AssertWellBehaved(decoder, mutated, $"{name} 第 {round} 轮篡改");
            }
        }
    }

    private static void AssertWellBehaved(JxlDecoder decoder, Byte[] data, String context)
    {
        try
        {
            decoder.TryDetectFormat(data, out _);
            decoder.Decode(data, _options);
        }
        catch (InvalidDataException)
        {
        }
        catch (NotSupportedException)
        {
        }
        catch (ArgumentException)
        {
        }
        catch (Exception ex)
        {
            Assert.Fail($"{context} 抛出了非预期异常：{ex}");
        }
    }

    [Fact]
    [DisplayName("尺寸头声明超大图像时在分配前被拒绝")]
    public void HugeDeclaredDimensionsAreRejected()
    {
        // 构造一个只在尺寸头里声称 2^29 × 2^29 的码流：合法尺寸头语法，但绝不可能是真实图片
        var writer = new JxlBitWriter();
        writer.WriteBits(JxlSizeHeader.Marker0, 8);
        writer.WriteBits(JxlSizeHeader.Marker1, 8);
        JxlSizeHeader.Write(writer, 1 << 29, 1 << 29);
        var data = writer.ToArray();

        var before = GC.GetTotalAllocatedBytes(true);
        Exception error = null;
        try
        {
            new JxlDecoder().Decode(data);
        }
        catch (Exception ex)
        {
            error = ex;
        }
        var allocated = GC.GetTotalAllocatedBytes(true) - before;

        Assert.IsType<InvalidDataException>(error);
        Assert.Contains("超过上限", error.Message);

        // 关键：整个调用不能真的去申请巨量内存（这里给 8 MB 的宽松余量）
        Assert.True(allocated < 8 << 20, $"拒绝超大尺寸时分配了 {allocated} 字节，疑似仍在按声明尺寸分配缓冲");
    }

    [Fact]
    [DisplayName("合法的正常尺寸不受默认上限影响")]
    public void NormalSizeIsAccepted()
    {
        var data = ReadFile("libjxl-lossless-rgb.jxl");
        var frame = new JxlDecoder().Decode(data);

        Assert.True(frame.Width > 0 && frame.Height > 0);
    }

    private static Byte[] ReadFile(String name)
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Assets", name);
        Assert.True(File.Exists(path), $"缺少样本文件：{path}");

        return File.ReadAllBytes(path);
    }
}
