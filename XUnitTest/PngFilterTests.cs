using System.ComponentModel;
using NewLife.Imaging.Codecs.Png;
using Xunit;

namespace XUnitTest;

/// <summary>PNG 行滤波与反滤波的向量化实现对照测试</summary>
public class PngFilterTests
{
    /// <summary>所有 bpp、所有滤波类型、跨越向量边界的行长度都与标量参考实现一致</summary>
    [Fact]
    [DisplayName("反滤波向量化结果与标量实现一致")]
    public void UnfilterMatchesScalar()
    {
        var random = new Random(20261129);
        var lengths = new[] { 0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 15, 16, 17, 23, 31, 32, 33, 47, 63, 64, 65, 127, 128, 129, 255, 256, 257, 1023, 1024, 4096 };

        foreach (var bpp in new[] { 1, 2, 3, 4, 6, 8 })
            foreach (var filter in new[] { 0, 1, 2, 3, 4 })
                foreach (var length in lengths)
                {
                    var source = new Byte[length];
                    var prior = new Byte[length];
                    random.NextBytes(source);
                    random.NextBytes(prior);

                    var actual = new Byte[length];
                    PngUnfilter.UnfilterInto(filter, source, actual, prior, bpp);

                    Assert.Equal(UnfilterScalar(filter, source, prior, bpp), actual);
                }
    }

    /// <summary>滤波选择与写入和标量参考实现一致，输出字节完全相同</summary>
    [Fact]
    [DisplayName("滤波选择向量化结果与标量实现一致")]
    public void FilterSelectionMatchesScalar()
    {
        var random = new Random(20261130);
        var lengths = new[] { 1, 2, 3, 4, 5, 6, 7, 8, 9, 15, 16, 17, 31, 32, 33, 63, 64, 65, 127, 128, 129, 255, 256, 257, 1023, 1024, 4096 };

        foreach (var bpp in new[] { 1, 2, 3, 4, 6, 8 })
            foreach (var length in lengths)
                for (var iteration = 0; iteration < 4; iteration++)
                {
                    var row = new Byte[length];
                    var prior = new Byte[length];
                    // 一半随机、一半平滑，覆盖高熵与低熵两类内容
                    random.NextBytes(row);
                    random.NextBytes(prior);
                    if (iteration >= 2)
                        for (var i = 0; i < length; i++)
                        {
                            row[i] = (Byte)(i * 7);
                            prior[i] = (Byte)(i * 5);
                        }

                    var actual = new Byte[length];
                    var actualFilter = PngFilterEncoder.SelectFilter(row, prior, bpp, actual);

                    var (expectedFilter, expected) = SelectFilterScalar(row, prior, bpp);
                    Assert.Equal(expectedFilter, actualFilter);
                    Assert.Equal(expected, actual);
                }
    }

    private static Byte[] UnfilterScalar(Int32 filter, Byte[] source, Byte[] prior, Int32 bpp)
    {
        var dest = new Byte[source.Length];
        switch (filter)
        {
            case 0:
                source.CopyTo(dest, 0);
                break;
            case 1:
                for (var i = 0; i < source.Length; i++) dest[i] = (Byte)(source[i] + (i >= bpp ? dest[i - bpp] : 0));
                break;
            case 2:
                for (var i = 0; i < source.Length; i++) dest[i] = (Byte)(source[i] + prior[i]);
                break;
            case 3:
                for (var i = 0; i < source.Length; i++) dest[i] = (Byte)(source[i] + (((i >= bpp ? dest[i - bpp] : 0) + prior[i]) >> 1));
                break;
            case 4:
                for (var i = 0; i < source.Length; i++) dest[i] = (Byte)(source[i] + PngShared.Paeth(i >= bpp ? dest[i - bpp] : 0, prior[i], i >= bpp ? prior[i - bpp] : 0));
                break;
        }

        return dest;
    }

    private static (Int32 Filter, Byte[] Output) SelectFilterScalar(Byte[] row, Byte[] prior, Int32 bpp)
    {
        var bestFilter = 0;
        var bestScore = ScoreNone(row);

        var score = ScoreSub(row, bpp);
        if (score < bestScore)
        {
            bestScore = score;
            bestFilter = 1;
        }

        score = ScoreUp(row, prior);
        if (score < bestScore)
        {
            bestScore = score;
            bestFilter = 2;
        }

        score = ScoreAverage(row, prior, bpp);
        if (score < bestScore)
        {
            bestScore = score;
            bestFilter = 3;
        }

        if (ScorePaeth(row, prior, bpp) < bestScore) bestFilter = 4;

        var output = new Byte[row.Length];
        switch (bestFilter)
        {
            case 0:
                row.CopyTo(output, 0);
                break;
            case 1:
                for (var i = 0; i < row.Length; i++) output[i] = (Byte)(row[i] - (i >= bpp ? row[i - bpp] : 0));
                break;
            case 2:
                for (var i = 0; i < row.Length; i++) output[i] = (Byte)(row[i] - prior[i]);
                break;
            case 3:
                for (var i = 0; i < row.Length; i++) output[i] = (Byte)(row[i] - (((i >= bpp ? row[i - bpp] : 0) + prior[i]) >> 1));
                break;
            case 4:
                for (var i = 0; i < row.Length; i++) output[i] = (Byte)(row[i] - PngShared.Paeth(i >= bpp ? row[i - bpp] : 0, prior[i], i >= bpp ? prior[i - bpp] : 0));
                break;
        }

        return (bestFilter, output);
    }

    private static Int64 ScoreByte(Byte value) => value < 128 ? value : 256 - value;

    private static Int64 ScoreNone(Byte[] row)
    {
        var score = 0L;
        foreach (var item in row) score += ScoreByte(item);

        return score;
    }

    private static Int64 ScoreSub(Byte[] row, Int32 bpp)
    {
        var score = 0L;
        for (var i = 0; i < row.Length; i++) score += ScoreByte((Byte)(row[i] - (i >= bpp ? row[i - bpp] : 0)));

        return score;
    }

    private static Int64 ScoreUp(Byte[] row, Byte[] prior)
    {
        var score = 0L;
        for (var i = 0; i < row.Length; i++) score += ScoreByte((Byte)(row[i] - prior[i]));

        return score;
    }

    private static Int64 ScoreAverage(Byte[] row, Byte[] prior, Int32 bpp)
    {
        var score = 0L;
        for (var i = 0; i < row.Length; i++)
        {
            var left = i >= bpp ? row[i - bpp] : 0;
            score += ScoreByte((Byte)(row[i] - ((left + prior[i]) >> 1)));
        }

        return score;
    }

    private static Int64 ScorePaeth(Byte[] row, Byte[] prior, Int32 bpp)
    {
        var score = 0L;
        for (var i = 0; i < row.Length; i++)
        {
            var left = i >= bpp ? row[i - bpp] : 0;
            var upLeft = i >= bpp ? prior[i - bpp] : 0;
            score += ScoreByte((Byte)(row[i] - PngShared.Paeth(left, prior[i], upLeft)));
        }

        return score;
    }
}
