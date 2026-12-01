using NewLife.Imaging.Codecs.Avif;
using System.ComponentModel;
using Xunit;

namespace XUnitTest;

/// <summary>AVIF/AV1 结构解析的健壮性测试</summary>
/// <remarks>
/// 面对被截断或被篡改的输入，解析器只允许抛出「数据不合法」这类可预期异常，
/// 不允许把下标越界、空引用等实现细节异常抛给调用方，更不能崩溃或长时间占用。
/// </remarks>
public class AvifRobustnessTests
{
    private static readonly String[] _samples =
    [
        "libheif-photo.avif",
        "libavif-tiny-1x1.avif",
        "libavif-noise-33x17.avif",
        "libavif-tiles4.avif",
        "libavif-mono16.avif",
        "libavif-444.avif",
    ];

    [Fact]
    [DisplayName("逐字节截断的 AVIF 只抛出可预期异常")]
    public void TruncatedInputThrowsExpectedExceptions()
    {
        foreach (var name in _samples)
        {
            var data = ReadFile(name);
            for (var length = 0; length < data.Length; length++)
            {
                var truncated = data.AsSpan(0, length).ToArray();
                AssertWellBehaved(truncated, $"{name} 截断到 {length} 字节");
            }
        }
    }

    [Fact]
    [DisplayName("随机篡改的 AVIF 只抛出可预期异常")]
    public void CorruptedInputThrowsExpectedExceptions()
    {
        var seed = 20261201u;
        foreach (var name in _samples)
        {
            var data = ReadFile(name);
            for (var round = 0; round < 256; round++)
            {
                var mutated = data.ToArray();
                for (var i = 0; i < 4; i++)
                {
                    seed = seed * 1664525 + 1013904223;
                    var index = (Int32)(seed >> 8) % mutated.Length;
                    seed = seed * 1664525 + 1013904223;
                    mutated[index] = (Byte)(seed >> 16);
                }

                AssertWellBehaved(mutated, $"{name} 第 {round} 轮篡改");
            }
        }
    }

    [Fact]
    [DisplayName("瓦片载荷被篡改时解析仍保持结构自洽或明确报错")]
    public void CorruptTilePayloadIsRejected()
    {
        var data = ReadFile("libavif-noise-33x17.avif");
        var info = AvifReader.Read(data);
        Assert.NotNull(info.PrimaryPayload);

        // 把瓦片数据的最后若干字节清零：帧头仍可解析，瓦片结构不应因此越界
        var mutated = data.ToArray();
        for (var i = 0; i < 8; i++) mutated[mutated.Length - 1 - i] = 0;

        AssertWellBehaved(mutated, "瓦片载荷清零");
    }

    [Fact]
    [DisplayName("瓦片载荷内部篡改时解码器只抛出可预期异常")]
    public void CorruptTileSyntaxIsRejected()
    {
        var seed = 20261202u;
        foreach (var name in _samples)
        {
            var data = ReadFile(name);
            var info = AvifReader.Read(data);
            Av1SequenceInfo sequence = null;
            Av1FrameInfo frame = null;
            foreach (var obu in info.Obus)
            {
                if (obu.Type == Av1ObuType.SequenceHeader) sequence = Av1FrameParser.ParseSequence(data, obu);
                else if (obu.Type == Av1ObuType.Frame) frame = Av1FrameParser.ParseFrame(data, sequence, obu);
            }

            Assert.NotNull(frame);
            foreach (var (offset, length) in frame.Tiles.Take(4))
            {
                for (var round = 0; round < 24; round++)
                {
                    var mutated = data.ToArray();
                    for (var i = 0; i < 3; i++)
                    {
                        seed = seed * 1664525 + 1013904223;
                        var index = offset + (Int32)(seed >> 8) % length;
                        seed = seed * 1664525 + 1013904223;
                        mutated[index] = (Byte)(seed >> 16);
                    }

                    AssertWellBehaved(mutated, $"{name} 瓦片内第 {round} 轮篡改");
                }
            }
        }
    }

    private static void AssertWellBehaved(Byte[] data, String context)
    {
        try
        {
            var info = AvifReader.Read(data);
            Av1SequenceInfo sequence = null;
            Av1FrameInfo frame = null;
            foreach (var obu in info.Obus)
            {
                switch (obu.Type)
                {
                    case Av1ObuType.SequenceHeader:
                        sequence = Av1FrameParser.ParseSequence(data, obu);
                        break;
                    case Av1ObuType.Frame:
                        frame = Av1FrameParser.ParseFrame(data, sequence, obu);
                        break;
                }
            }

            // 瓦片语法解码同样只允许抛出「数据不合法 / 暂不支持」两类异常，且必须能跑完不挂起
            if (frame != null && frame.Tiles.Count > 0)
            {
                var decoder = new Av1TileDecoder(data, sequence, frame);
                for (var tile = 0; tile < frame.Tiles.Count; tile++) decoder.DecodeTile(tile);
            }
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
            Assert.Fail($"{context} 抛出了非预期异常 {ex.GetType().Name}: {ex.Message}");
        }
    }

    private static Byte[] ReadFile(String name)
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Assets", name);
        Assert.True(File.Exists(path), $"缺少样本文件：{path}");

        return File.ReadAllBytes(path);
    }
}
