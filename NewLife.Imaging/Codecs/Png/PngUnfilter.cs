using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
#if NET8_0_OR_GREATER
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;
#endif

namespace NewLife.Imaging.Codecs.Png;

/// <summary>PNG 行反滤波</summary>
/// <remarks>
/// 从滤波源直接写入目标行，省掉“先整行复制、再原地反滤波”的一次拷贝。
/// bpp 为 4（8 位 RGBA/BGRA）时按像素走 SSE2/SSSE3，行内依赖保持在寄存器中；其余情况走标量实现。
/// </remarks>
internal static class PngUnfilter
{
    /// <summary>对一行滤波数据反滤波并写入目标行</summary>
    /// <param name="filter">滤波类型，0~4</param>
    /// <param name="source">滤波后的行数据</param>
    /// <param name="dest">反滤波后的目标行</param>
    /// <param name="prior">上一行反滤波后的数据，首行传全零</param>
    /// <param name="bpp">每像素字节数</param>
    public static void UnfilterInto(Int32 filter, ReadOnlySpan<Byte> source, Span<Byte> dest, ReadOnlySpan<Byte> prior, Int32 bpp)
    {
        switch (filter)
        {
            case 0:
                source.CopyTo(dest);
                break;

            case 1:
#if NET8_0_OR_GREATER
                if (bpp == 4)
                {
                    Sub4(source, dest);
                    break;
                }
#endif
                SubScalar(source, dest, bpp);
                break;

            case 2:
                Up(source, dest, prior);
                break;

            case 3:
#if NET8_0_OR_GREATER
                if (bpp == 4)
                {
                    Average4(source, dest, prior);
                    break;
                }
#endif
                AverageScalar(source, dest, prior, bpp);
                break;

            case 4:
#if NET8_0_OR_GREATER
                if (bpp == 4)
                {
                    Paeth4(source, dest, prior);
                    break;
                }
#endif
                PaethScalar(source, dest, prior, bpp);
                break;

            default:
                throw new InvalidDataException($"Unsupported PNG filter type {filter}.");
        }
    }

    #region 标量
    private static void SubScalar(ReadOnlySpan<Byte> source, Span<Byte> dest, Int32 bpp)
    {
        // 行首 bpp 字节的左侧视为 0
        var start = Math.Min(bpp, source.Length);
        source.Slice(0, start).CopyTo(dest);
        for (var i = start; i < source.Length; i++) dest[i] = (Byte)(source[i] + dest[i - bpp]);
    }

    private static void AverageScalar(ReadOnlySpan<Byte> source, Span<Byte> dest, ReadOnlySpan<Byte> prior, Int32 bpp)
    {
        var start = Math.Min(bpp, source.Length);
        for (var i = 0; i < start; i++) dest[i] = (Byte)(source[i] + (prior[i] >> 1));
        for (var i = start; i < source.Length; i++) dest[i] = (Byte)(source[i] + ((dest[i - bpp] + prior[i]) >> 1));
    }

    private static void PaethScalar(ReadOnlySpan<Byte> source, Span<Byte> dest, ReadOnlySpan<Byte> prior, Int32 bpp)
    {
        var start = Math.Min(bpp, source.Length);
        for (var i = 0; i < start; i++) dest[i] = (Byte)(source[i] + prior[i]);
        for (var i = start; i < source.Length; i++) dest[i] = (Byte)(source[i] + PngShared.Paeth(dest[i - bpp], prior[i], prior[i - bpp]));
    }
    #endregion

    #region Up
    private static void Up(ReadOnlySpan<Byte> source, Span<Byte> dest, ReadOnlySpan<Byte> prior)
    {
        var length = source.Length;
        var i = 0;

#if NET8_0_OR_GREATER
        ref var src = ref MemoryMarshal.GetReference(source);
        ref var dst = ref MemoryMarshal.GetReference(dest);
        ref var pre = ref MemoryMarshal.GetReference(prior);

        if (Avx2.IsSupported)
        {
            for (; i + Vector256<Byte>.Count <= length; i += Vector256<Byte>.Count)
            {
                var value = Avx2.Add(Vector256.LoadUnsafe(ref src, (nuint)i), Vector256.LoadUnsafe(ref pre, (nuint)i));
                value.StoreUnsafe(ref dst, (nuint)i);
            }
        }
        if (Sse2.IsSupported)
        {
            for (; i + Vector128<Byte>.Count <= length; i += Vector128<Byte>.Count)
            {
                var value = Sse2.Add(Vector128.LoadUnsafe(ref src, (nuint)i), Vector128.LoadUnsafe(ref pre, (nuint)i));
                value.StoreUnsafe(ref dst, (nuint)i);
            }
        }
#endif

        for (; i < length; i++) dest[i] = (Byte)(source[i] + prior[i]);
    }
    #endregion

    #region 四字节像素向量化
#if NET8_0_OR_GREATER
    /// <summary>Sub：每 16 字节做一次前缀和（stride 4），块末像素广播为下一块的进位</summary>
    private static void Sub4(ReadOnlySpan<Byte> source, Span<Byte> dest)
    {
        var length = source.Length;
        var i = 0;

        if (Sse2.IsSupported)
        {
            ref var src = ref MemoryMarshal.GetReference(source);
            ref var dst = ref MemoryMarshal.GetReference(dest);
            var carry = Vector128<Byte>.Zero;
            for (; i + Vector128<Byte>.Count <= length; i += Vector128<Byte>.Count)
            {
                var value = Vector128.LoadUnsafe(ref src, (nuint)i);
                value = Sse2.Add(value, Sse2.ShiftLeftLogical128BitLane(value, 4));
                value = Sse2.Add(value, Sse2.ShiftLeftLogical128BitLane(value, 8));
                value = Sse2.Add(value, carry);
                value.StoreUnsafe(ref dst, (nuint)i);

                carry = Sse2.Shuffle(value.AsUInt32(), 0xFF).AsByte();
            }
        }

        // 不足 16 字节时块内前缀和没有执行，行首 4 字节要单独视为左侧为 0
        if (i < 4)
        {
            var start = Math.Min(4, length);
            source.Slice(0, start).CopyTo(dest);
            i = start;
        }

        for (; i < length; i++) dest[i] = (Byte)(source[i] + dest[i - 4]);
    }

    /// <summary>Average：一次一个像素，左像素取自上一轮输出，避免回读内存</summary>
    private static void Average4(ReadOnlySpan<Byte> source, Span<Byte> dest, ReadOnlySpan<Byte> prior)
    {
        var length = source.Length;
        var i = 0;

        if (Sse2.IsSupported)
        {
            ref var src = ref MemoryMarshal.GetReference(source);
            ref var pre = ref MemoryMarshal.GetReference(prior);
            ref var dst = ref MemoryMarshal.GetReference(dest);
            var one = Vector128.Create((Byte)1);

            // a 为上一步输出像素；Average 的平均是向下取整，而 SSE2 的平均向上取整，用 (a^b)&1 修正
            var a = Vector128<Byte>.Zero;
            for (; i + 4 <= length; i += 4)
            {
                var b = Vector128.Create(Unsafe.ReadUnaligned<UInt32>(ref Unsafe.Add(ref pre, i))).AsByte();
                var d = Vector128.Create(Unsafe.ReadUnaligned<UInt32>(ref Unsafe.Add(ref src, i))).AsByte();

                var avg = Sse2.Subtract(Sse2.Average(a, b), Sse2.And(Sse2.Xor(a, b), one));
                a = Sse2.Add(d, avg);

                Unsafe.WriteUnaligned(ref Unsafe.Add(ref dst, i), a.AsUInt32().ToScalar());
            }
        }

        for (; i < length; i++) dest[i] = (Byte)(source[i] + (((i >= 4 ? dest[i - 4] : 0) + prior[i]) >> 1));
    }

    /// <summary>Paeth：一次一个像素，左像素与左上像素都在寄存器里迭代</summary>
    private static void Paeth4(ReadOnlySpan<Byte> source, Span<Byte> dest, ReadOnlySpan<Byte> prior)
    {
        var length = source.Length;
        var i = 0;

        if (Ssse3.IsSupported)
        {
            ref var src = ref MemoryMarshal.GetReference(source);
            ref var pre = ref MemoryMarshal.GetReference(prior);
            ref var dst = ref MemoryMarshal.GetReference(dest);

            // a 为左像素输出，b 为上一行当前像素，c 为上一行左像素；四字节按 [b0,0,b1,0,b2,0,b3,0] 展开，便于 16 位通道比较
            var a = Vector128<Byte>.Zero;
            var b = Vector128<Byte>.Zero;
            var c = Vector128<Byte>.Zero;
            for (; i + 4 <= length; i += 4)
            {
                c = b;
                b = Widen4(Unsafe.ReadUnaligned<UInt32>(ref Unsafe.Add(ref pre, i)));
                var d = Widen4(Unsafe.ReadUnaligned<UInt32>(ref Unsafe.Add(ref src, i)));

                // 相邻像素按字节排进 16 位通道，再算 |p-a|、|p-b|、|p-c|
                var a16 = a.AsInt16();
                var b16 = b.AsInt16();
                var c16 = c.AsInt16();

                var pa = Ssse3.Abs(Sse2.Subtract(b16, c16)).AsInt16();
                var pb = Ssse3.Abs(Sse2.Subtract(a16, c16)).AsInt16();
                var pc = Ssse3.Abs(Sse2.Add(Sse2.Subtract(b16, c16), Sse2.Subtract(a16, c16))).AsInt16();

                var smallest = Sse2.Min(pc, Sse2.Min(pa, pb));
                var nearest = Blend(c, b, Sse2.CompareEqual(smallest, pb).AsByte());
                nearest = Blend(nearest, a, Sse2.CompareEqual(smallest, pa).AsByte());

                // 偶数位置相加按字节回绕，奇数位置是占位的 0
                a = Sse2.Add(d, nearest);
                Unsafe.WriteUnaligned(ref Unsafe.Add(ref dst, i), Sse2.PackUnsignedSaturate(a.AsInt16(), a.AsInt16()).AsUInt32().ToScalar());
            }
        }

        for (; i < length; i++) dest[i] = (Byte)(source[i] + (i >= 4 ? PngShared.Paeth(dest[i - 4], prior[i], prior[i - 4]) : prior[i]));
    }

    /// <summary>把低 4 字节展开成每字节占一个 16 位通道的低字节</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector128<Byte> Widen4(UInt32 value) =>
        Sse2.UnpackLow(Vector128.Create(value).AsByte(), Vector128<Byte>.Zero);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector128<Byte> Blend(Vector128<Byte> left, Vector128<Byte> right, Vector128<Byte> mask) =>
        Sse2.Or(Sse2.And(mask, right), Sse2.And(Sse2.Xor(mask, Vector128<Byte>.AllBitsSet), left));
#endif
    #endregion
}
