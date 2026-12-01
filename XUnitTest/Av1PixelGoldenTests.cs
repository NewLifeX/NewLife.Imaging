using System.ComponentModel;
using System.Security.Cryptography;
using System.Text;

using NewLife;
using NewLife.Imaging.Codecs.Avif;

using Xunit;

namespace XUnitTest;

/// <summary>AV1 帧内解码像素级验证</summary>
/// <remarks>
/// 参考像素由 libdav1d（经 pyav）解码同一码流得到，校验和存放在 Assets/av1-pixel-hashes.txt。
/// 解码流程包含预测、反量化、逆变换、重建、去块滤波与 CDEF，任一环节偏差都会导致校验和不符。
/// </remarks>
public class Av1PixelGoldenTests
{
    [Theory]
    [InlineData("libheif-photo.avif")]
    [InlineData("libheif-alpha.avif")]
    [InlineData("libavif-grad-80x64.avif")]
    [InlineData("libavif-big-640x512.avif")]
    [InlineData("libavif-noise-33x17.avif")]
    [InlineData("libavif-tiny-1x1.avif")]
    [InlineData("libavif-444.avif")]
    [InlineData("libavif-gray.avif")]
    [InlineData("libavif-mono16.avif")]
    [InlineData("libavif-tiles4.avif")]
    [DisplayName("解码像素与 libdav1d 参考逐位一致")]
    public void MatchesReferencePixels(String name)
    {
        var expected = LoadHashes(name);
        Assert.NotEmpty(expected);

        var bytes = ReadFile(name);
        var info = AvifReader.Read(bytes);

        Av1SequenceInfo sequence = null;
        Av1FrameInfo frame = null;
        foreach (var obu in info.Obus)
        {
            if (obu.Type == Av1ObuType.SequenceHeader) sequence = Av1FrameParser.ParseSequence(bytes, obu);
            else if (obu.Type == Av1ObuType.Frame) frame = Av1FrameParser.ParseFrame(bytes, sequence, obu);
        }

        Assert.NotNull(frame);

        var decoder = new Av1TileDecoder(bytes, sequence, frame);
        for (var tile = 0; tile < frame.Tiles.Count; tile++) decoder.DecodeTile(tile);
        decoder.ApplyLoopFilter();
        decoder.ApplyCdef();

        foreach (var (plane, width, height, hash) in expected)
        {
            var actual = ComputeHash(decoder, plane, width, height);
            Assert.True(hash == actual, $"{name} 平面 {plane}（{width}×{height}）像素与参考不一致。");
        }
    }

    [Theory]
    [InlineData(256, 3)]
    [InlineData(1, 9)]
    [InlineData(1023, 1023)]
    [InlineData(0, 0)]
    [InlineData(-7, 9)]
    [DisplayName("CDEF constrain 在阈值范围内收敛")]
    public void CdefConstrainStaysWithinThreshold(Int32 diff, Int32 threshold)
    {
        // 去块/CDEF 依赖的 constrain 函数必须把差值限制在 [-threshold, threshold]，且同号或归零
        var value = InvokeConstrain(diff, threshold, 3);
        Assert.True(Math.Abs(value) <= threshold);
        if (threshold == 0) Assert.Equal(0, value);
        if (diff != 0) Assert.True(Math.Sign(value) == Math.Sign(diff) || value == 0);
    }

    private static Int32 InvokeConstrain(Int32 diff, Int32 threshold, Int32 damping)
    {
        var method = typeof(Av1TileDecoder).GetMethod("Constrain", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
        Assert.NotNull(method);

        return (Int32)method.Invoke(null, [diff, threshold, damping]);
    }

    private static String ComputeHash(Av1TileDecoder decoder, Int32 plane, Int32 width, Int32 height)
    {
        var data = decoder.GetPlane(plane);
        var stride = decoder.GetPlaneWidth(plane);
        using var hash = SHA256.Create();
        var buffer = new Byte[width * 2];
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                var value = data[y * stride + x];
                buffer[x * 2] = (Byte)(value >> 8);
                buffer[x * 2 + 1] = (Byte)value;
            }
            hash.TransformBlock(buffer, 0, buffer.Length, null, 0);
        }
        hash.TransformFinalBlock([], 0, 0);

        return Convert.ToHexString(hash.Hash);
    }

    private static List<(Int32 Plane, Int32 Width, Int32 Height, String Hash)> LoadHashes(String name)
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Assets", "av1-pixel-hashes.txt");
        Assert.True(File.Exists(path), $"缺少参考校验和文件：{path}");

        var list = new List<(Int32, Int32, Int32, String)>();
        foreach (var line in File.ReadAllLines(path, Encoding.UTF8))
        {
            if (line.IsNullOrWhiteSpace() || line[0] == '#') continue;

            var parts = line.Split('|');
            if (parts.Length != 5 || parts[0] != name) continue;

            list.Add((parts[1].ToInt(), parts[2].ToInt(), parts[3].ToInt(), parts[4]));
        }

        return list;
    }

    private static Byte[] ReadFile(String name)
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Assets", name);
        Assert.True(File.Exists(path), $"缺少样本文件：{path}");

        return File.ReadAllBytes(path);
    }
}
