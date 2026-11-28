using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
#if NET8_0_OR_GREATER
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;
#endif

namespace NewLife.Imaging.Codecs.Png;

/// <summary>PNG 编码行滤波选择</summary>
/// <remarks>
/// 逐行对 5 种滤波计算“滤波后字节绝对值和”，只把胜出方式写入输出。
/// 打分与写入都按 32 字节一组走 AVX2，其余情况回退标量；
/// Paeth 用饱和减法在字节通道内完成 |p-a|、|p-b|、|p-c| 的比较。
/// </remarks>
internal static class PngFilterEncoder
{
    /// <summary>选择最优滤波并写入目标缓冲区</summary>
    /// <param name="row">原始像素行</param>
    /// <param name="prior">上一行原始像素</param>
    /// <param name="bpp">每像素字节数</param>
    /// <param name="destination">滤波结果输出</param>
    /// <returns>选中的滤波类型</returns>
    public static Int32 SelectFilter(ReadOnlySpan<Byte> row, ReadOnlySpan<Byte> prior, Int32 bpp, Span<Byte> destination)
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

        ApplyFilter(bestFilter, row, prior, bpp, destination);

        return bestFilter;
    }

    #region 打分
    /// <summary>滤波后字节的绝对值和（PNG 的滤波选择依据）</summary>
    private static Int64 ScoreByte(Byte value) => value < 128 ? value : 256 - value;

    private static Int64 ScoreNone(ReadOnlySpan<Byte> row)
    {
        var i = 0;
        var sum = 0L;
#if NET8_0_OR_GREATER
        if (Avx2.IsSupported && row.Length >= 32)
        {
            ref var start = ref MemoryMarshal.GetReference(row);
            var accumulator = Vector256<UInt64>.Zero;
            for (; i + 32 <= row.Length; i += 32)
            {
                var value = Vector256.LoadUnsafe(ref start, (nuint)i);
                accumulator = Avx2.Add(accumulator, Avx2.SumAbsoluteDifferences(Avx2.Abs(value.AsSByte()), Vector256<Byte>.Zero).AsUInt64());
            }
            sum = Horizontal(accumulator);
        }
#endif
        for (; i < row.Length; i++) sum += ScoreByte(row[i]);

        return sum;
    }

    private static Int64 ScoreSub(ReadOnlySpan<Byte> row, Int32 bpp)
    {
        var length = row.Length;
        var start = Math.Min(bpp, length);
        var sum = 0L;
        for (var i = 0; i < start; i++) sum += ScoreByte(row[i]);

        var index = start;
#if NET8_0_OR_GREATER
        if (Avx2.IsSupported && length >= start + 32)
        {
            ref var startRef = ref MemoryMarshal.GetReference(row);
            var accumulator = Vector256<UInt64>.Zero;
            for (; index + 32 <= length; index += 32)
            {
                var value = Vector256.LoadUnsafe(ref startRef, (nuint)index);
                var left = Vector256.LoadUnsafe(ref startRef, (nuint)(index - bpp));
                var result = Avx2.Subtract(value, left);
                accumulator = Avx2.Add(accumulator, Avx2.SumAbsoluteDifferences(Avx2.Abs(result.AsSByte()), Vector256<Byte>.Zero).AsUInt64());
            }
            sum += Horizontal(accumulator);
        }
#endif
        for (; index < length; index++) sum += ScoreByte((Byte)(row[index] - row[index - bpp]));

        return sum;
    }

    private static Int64 ScoreUp(ReadOnlySpan<Byte> row, ReadOnlySpan<Byte> prior)
    {
        var length = row.Length;
        var index = 0;
        var sum = 0L;
#if NET8_0_OR_GREATER
        if (Avx2.IsSupported && length >= 32)
        {
            ref var start = ref MemoryMarshal.GetReference(row);
            ref var priorStart = ref MemoryMarshal.GetReference(prior);
            var accumulator = Vector256<UInt64>.Zero;
            for (; index + 32 <= length; index += 32)
            {
                var value = Vector256.LoadUnsafe(ref start, (nuint)index);
                var above = Vector256.LoadUnsafe(ref priorStart, (nuint)index);
                var result = Avx2.Subtract(value, above);
                accumulator = Avx2.Add(accumulator, Avx2.SumAbsoluteDifferences(Avx2.Abs(result.AsSByte()), Vector256<Byte>.Zero).AsUInt64());
            }
            sum = Horizontal(accumulator);
        }
#endif
        for (; index < length; index++) sum += ScoreByte((Byte)(row[index] - prior[index]));

        return sum;
    }

    private static Int64 ScoreAverage(ReadOnlySpan<Byte> row, ReadOnlySpan<Byte> prior, Int32 bpp)
    {
        var length = row.Length;
        var start = Math.Min(bpp, length);
        var sum = 0L;
        for (var i = 0; i < start; i++) sum += ScoreByte((Byte)(row[i] - (prior[i] >> 1)));

        var index = start;
#if NET8_0_OR_GREATER
        if (Avx2.IsSupported && length >= start + 32)
        {
            ref var startRef = ref MemoryMarshal.GetReference(row);
            ref var priorStart = ref MemoryMarshal.GetReference(prior);
            var one = Vector256.Create((Byte)1);
            var accumulator = Vector256<UInt64>.Zero;
            for (; index + 32 <= length; index += 32)
            {
                var value = Vector256.LoadUnsafe(ref startRef, (nuint)index);
                var left = Vector256.LoadUnsafe(ref startRef, (nuint)(index - bpp));
                var above = Vector256.LoadUnsafe(ref priorStart, (nuint)index);
                // 平均值向下取整：SSE 风格的平均向上取整，减去 (left^above)&1 修正
                var average = Avx2.Subtract(Avx2.Average(left, above), Avx2.And(Avx2.Xor(left, above), one));
                var result = Avx2.Subtract(value, average);
                accumulator = Avx2.Add(accumulator, Avx2.SumAbsoluteDifferences(Avx2.Abs(result.AsSByte()), Vector256<Byte>.Zero).AsUInt64());
            }
            sum += Horizontal(accumulator);
        }
#endif
        for (; index < length; index++) sum += ScoreByte((Byte)(row[index] - ((row[index - bpp] + prior[index]) >> 1)));

        return sum;
    }

    private static Int64 ScorePaeth(ReadOnlySpan<Byte> row, ReadOnlySpan<Byte> prior, Int32 bpp)
    {
        var length = row.Length;
        var start = Math.Min(bpp, length);
        var sum = 0L;
        for (var i = 0; i < start; i++) sum += ScoreByte((Byte)(row[i] - prior[i]));

        var index = start;
#if NET8_0_OR_GREATER
        if (Avx2.IsSupported && length >= start + 32)
        {
            ref var startRef = ref MemoryMarshal.GetReference(row);
            ref var priorStart = ref MemoryMarshal.GetReference(prior);
            var accumulator = Vector256<UInt64>.Zero;
            for (; index + 32 <= length; index += 32)
            {
                var value = Vector256.LoadUnsafe(ref startRef, (nuint)index);
                var left = Vector256.LoadUnsafe(ref startRef, (nuint)(index - bpp));
                var above = Vector256.LoadUnsafe(ref priorStart, (nuint)index);
                var upperLeft = Vector256.LoadUnsafe(ref priorStart, (nuint)(index - bpp));
                var result = Avx2.Subtract(value, PredictPaeth(left, above, upperLeft));
                accumulator = Avx2.Add(accumulator, Avx2.SumAbsoluteDifferences(Avx2.Abs(result.AsSByte()), Vector256<Byte>.Zero).AsUInt64());
            }
            sum += Horizontal(accumulator);
        }
#endif
        for (; index < length; index++) sum += ScoreByte((Byte)(row[index] - PngShared.Paeth(row[index - bpp], prior[index], prior[index - bpp])));

        return sum;
    }
    #endregion

    #region 写入
    private static void ApplyFilter(Int32 filter, ReadOnlySpan<Byte> row, ReadOnlySpan<Byte> prior, Int32 bpp, Span<Byte> output)
    {
        var length = row.Length;
        switch (filter)
        {
            case 0:
                row.CopyTo(output);
                return;

            case 1:
            {
                var start = Math.Min(bpp, length);
                row.Slice(0, start).CopyTo(output);
                var index = start;
#if NET8_0_OR_GREATER
                if (Avx2.IsSupported && length >= start + 32)
                {
                    ref var rowStart = ref MemoryMarshal.GetReference(row);
                    ref var outputStart = ref MemoryMarshal.GetReference(output);
                    for (; index + 32 <= length; index += 32)
                    {
                        var value = Vector256.LoadUnsafe(ref rowStart, (nuint)index);
                        var left = Vector256.LoadUnsafe(ref rowStart, (nuint)(index - bpp));
                        Avx2.Subtract(value, left).StoreUnsafe(ref outputStart, (nuint)index);
                    }
                }
#endif
                for (; index < length; index++) output[index] = (Byte)(row[index] - row[index - bpp]);
                return;
            }

            case 2:
            {
                var index = 0;
#if NET8_0_OR_GREATER
                if (Avx2.IsSupported && length >= 32)
                {
                    ref var rowStart = ref MemoryMarshal.GetReference(row);
                    ref var priorStart = ref MemoryMarshal.GetReference(prior);
                    ref var outputStart = ref MemoryMarshal.GetReference(output);
                    for (; index + 32 <= length; index += 32)
                    {
                        var value = Vector256.LoadUnsafe(ref rowStart, (nuint)index);
                        var above = Vector256.LoadUnsafe(ref priorStart, (nuint)index);
                        Avx2.Subtract(value, above).StoreUnsafe(ref outputStart, (nuint)index);
                    }
                }
#endif
                for (; index < length; index++) output[index] = (Byte)(row[index] - prior[index]);
                return;
            }

            case 3:
            {
                var start = Math.Min(bpp, length);
                for (var i = 0; i < start; i++) output[i] = (Byte)(row[i] - (prior[i] >> 1));

                var index = start;
#if NET8_0_OR_GREATER
                if (Avx2.IsSupported && length >= start + 32)
                {
                    ref var rowStart = ref MemoryMarshal.GetReference(row);
                    ref var priorStart = ref MemoryMarshal.GetReference(prior);
                    ref var outputStart = ref MemoryMarshal.GetReference(output);
                    var one = Vector256.Create((Byte)1);
                    for (; index + 32 <= length; index += 32)
                    {
                        var value = Vector256.LoadUnsafe(ref rowStart, (nuint)index);
                        var left = Vector256.LoadUnsafe(ref rowStart, (nuint)(index - bpp));
                        var above = Vector256.LoadUnsafe(ref priorStart, (nuint)index);
                        var average = Avx2.Subtract(Avx2.Average(left, above), Avx2.And(Avx2.Xor(left, above), one));
                        Avx2.Subtract(value, average).StoreUnsafe(ref outputStart, (nuint)index);
                    }
                }
#endif
                for (; index < length; index++) output[index] = (Byte)(row[index] - ((row[index - bpp] + prior[index]) >> 1));
                return;
            }

            case 4:
            {
                var start = Math.Min(bpp, length);
                for (var i = 0; i < start; i++) output[i] = (Byte)(row[i] - prior[i]);

                var index = start;
#if NET8_0_OR_GREATER
                if (Avx2.IsSupported && length >= start + 32)
                {
                    ref var rowStart = ref MemoryMarshal.GetReference(row);
                    ref var priorStart = ref MemoryMarshal.GetReference(prior);
                    ref var outputStart = ref MemoryMarshal.GetReference(output);
                    for (; index + 32 <= length; index += 32)
                    {
                        var value = Vector256.LoadUnsafe(ref rowStart, (nuint)index);
                        var left = Vector256.LoadUnsafe(ref rowStart, (nuint)(index - bpp));
                        var above = Vector256.LoadUnsafe(ref priorStart, (nuint)index);
                        var upperLeft = Vector256.LoadUnsafe(ref priorStart, (nuint)(index - bpp));
                        Avx2.Subtract(value, PredictPaeth(left, above, upperLeft)).StoreUnsafe(ref outputStart, (nuint)index);
                    }
                }
#endif
                for (; index < length; index++) output[index] = (Byte)(row[index] - PngShared.Paeth(row[index - bpp], prior[index], prior[index - bpp]));
                return;
            }

            default:
                throw new ArgumentOutOfRangeException(nameof(filter));
        }
    }
    #endregion

    #region 辅助
#if NET8_0_OR_GREATER
    /// <summary>把 32 个绝对差累加进 4 个 64 位通道</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Int64 Horizontal(Vector256<UInt64> value) =>
        (Int64)(value.GetElement(0) + value.GetElement(1) + value.GetElement(2) + value.GetElement(3));

    /// <summary>Paeth 预测器：字节通道内用饱和减法比较，选择平局优先级为 left &gt; above &gt; upperLeft</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector256<Byte> PredictPaeth(Vector256<Byte> left, Vector256<Byte> above, Vector256<Byte> upperLeft)
    {
        var zero = Vector256<Byte>.Zero;

        // pa = |above - upperLeft|，pb = |left - upperLeft|：双向饱和减法再按位或
        var aboveMinus = Avx2.SubtractSaturate(above, upperLeft);
        var leftMinus = Avx2.SubtractSaturate(left, upperLeft);
        var pa = Avx2.Or(Avx2.SubtractSaturate(upperLeft, above), aboveMinus);
        var pb = Avx2.Or(Avx2.SubtractSaturate(upperLeft, left), leftMinus);

        // pc = |(above-upperLeft) + (left-upperLeft)|：两次差值同号时 pc 一定不小于 pa、pb，直接置 255
        var sameSign = Avx2.CompareEqual(Avx2.CompareEqual(aboveMinus, zero), Avx2.CompareEqual(leftMinus, zero));
        var pc = Avx2.Or(sameSign, Avx2.Or(Avx2.SubtractSaturate(pb, pa), Avx2.SubtractSaturate(pa, pb)));

        var minBc = Avx2.Min(pc, pb);
        var candidate = Avx2.BlendVariable(upperLeft, above, Avx2.CompareEqual(minBc, pb));

        return Avx2.BlendVariable(candidate, left, Avx2.CompareEqual(Avx2.Min(minBc, pa), pa));
    }
#endif
    #endregion
}
