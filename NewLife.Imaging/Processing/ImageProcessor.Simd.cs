#if NET8_0_OR_GREATER
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;
#endif

namespace NewLife.Imaging.Processing;

public static partial class ImageProcessor
{
#if NET8_0_OR_GREATER
    private static readonly Vector128<Byte> _expandKeepMask = Vector128.Create((Byte)0, 1, 2, 0x80, 3, 4, 5, 0x80, 6, 7, 8, 0x80, 9, 10, 11, 0x80);
    private static readonly Vector128<Byte> _expandSwapMask = Vector128.Create((Byte)2, 1, 0, 0x80, 5, 4, 3, 0x80, 8, 7, 6, 0x80, 11, 10, 9, 0x80);
    private static readonly Vector128<Byte> _expandAlpha = Vector128.Create(0xFF000000u, 0xFF000000u, 0xFF000000u, 0xFF000000u).AsByte();
    private static readonly Vector256<Byte> _expandKeepMask256 = Vector256.Create(
        (Byte)0, 1, 2, 0x80, 3, 4, 5, 0x80, 6, 7, 8, 0x80, 9, 10, 11, 0x80,
        (Byte)0, 1, 2, 0x80, 3, 4, 5, 0x80, 6, 7, 8, 0x80, 9, 10, 11, 0x80);
    private static readonly Vector256<Byte> _expandSwapMask256 = Vector256.Create(
        (Byte)2, 1, 0, 0x80, 5, 4, 3, 0x80, 8, 7, 6, 0x80, 11, 10, 9, 0x80,
        (Byte)2, 1, 0, 0x80, 5, 4, 3, 0x80, 8, 7, 6, 0x80, 11, 10, 9, 0x80);
    private static readonly Vector256<Byte> _expandAlpha256 = Vector256.Create(
        0xFF000000u, 0xFF000000u, 0xFF000000u, 0xFF000000u,
        0xFF000000u, 0xFF000000u, 0xFF000000u, 0xFF000000u).AsByte();
    private static readonly Vector128<Byte> _narrowKeepMask = Vector128.Create((Byte)0, 1, 2, 4, 5, 6, 8, 9, 10, 12, 13, 14, 0x80, 0x80, 0x80, 0x80);
    private static readonly Vector128<Byte> _narrowSwapMask = Vector128.Create((Byte)2, 1, 0, 6, 5, 4, 10, 9, 8, 14, 13, 12, 0x80, 0x80, 0x80, 0x80);
#endif

    /// <summary>三通道 8 位像素展开为四通道（Alpha 固定 255）</summary>
    /// <param name="source">RGB 或 BGR 源行，长度为像素数乘 3</param>
    /// <param name="destination">RGBA 或 BGRA 目标行，长度为像素数乘 4</param>
    /// <param name="swapRedBlue">true 表示写入时红蓝互换（BGR→RGBA、RGB→BGRA）</param>
#if NET8_0_OR_GREATER
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
#endif
    internal static void ExpandToFourChannels(ReadOnlySpan<Byte> source, Span<Byte> destination, Boolean swapRedBlue)
    {
        var i = 0;
        var o = 0;
#if NET8_0_OR_GREATER
        if (Avx2.IsSupported)
        {
            var wideMask = swapRedBlue ? _expandSwapMask256 : _expandKeepMask256;
            ref var wideSrc = ref MemoryMarshal.GetReference(source);
            ref var wideDst = ref MemoryMarshal.GetReference(destination);
            // 24 字节一组（8 像素）展开成 32 字节；第二块从 12 字节处装载，循环条件保证再读 16 字节不越界
            for (; i + 28 <= source.Length; i += 24, o += 32)
            {
                var low = Vector128.LoadUnsafe(ref wideSrc, (nuint)i);
                var high = Vector128.LoadUnsafe(ref wideSrc, (nuint)(i + 12));
                var result = Avx2.Or(Avx2.Shuffle(Vector256.Create(low, high), wideMask), _expandAlpha256);
                result.StoreUnsafe(ref wideDst, (nuint)o);
            }
        }
        if (Ssse3.IsSupported)
        {
            var mask = swapRedBlue ? _expandSwapMask : _expandKeepMask;
            ref var src = ref MemoryMarshal.GetReference(source);
            ref var dst = ref MemoryMarshal.GetReference(destination);
            // 12 字节一组展开成 16 字节；多读的 4 字节只在行内，结果丢弃
            for (; i + 16 <= source.Length; i += 12, o += 16)
            {
                var value = Vector128.LoadUnsafe(ref src, (nuint)i);
                var result = Sse2.Or(Ssse3.Shuffle(value, mask), _expandAlpha);
                result.StoreUnsafe(ref dst, (nuint)o);
            }
        }
#endif
        var first = swapRedBlue ? 2 : 0;
        var third = swapRedBlue ? 0 : 2;
        for (; i + 3 <= source.Length; i += 3, o += 4)
        {
            destination[o] = source[i + first];
            destination[o + 1] = source[i + 1];
            destination[o + 2] = source[i + third];
            destination[o + 3] = 255;
        }
    }

    /// <summary>四通道 8 位像素压缩为三通道</summary>
    /// <param name="source">RGBA 或 BGRA 源行，长度为像素数乘 4</param>
    /// <param name="destination">RGB 或 BGR 目标行，长度为像素数乘 3</param>
    /// <param name="swapRedBlue">true 表示写入时红蓝互换（RGBA→BGR、BGRA→RGB）</param>
#if NET8_0_OR_GREATER
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
#endif
    internal static void NarrowToThreeChannels(ReadOnlySpan<Byte> source, Span<Byte> destination, Boolean swapRedBlue)
    {
        var i = 0;
        var o = 0;
#if NET8_0_OR_GREATER
        if (Ssse3.IsSupported)
        {
            var mask = swapRedBlue ? _narrowSwapMask : _narrowKeepMask;
            ref var src = ref MemoryMarshal.GetReference(source);
            ref var dst = ref MemoryMarshal.GetReference(destination);
            // 16 字节一组压成 12 字节；只写 8+4 字节，避免越过目标行尾
            for (; i + 16 <= source.Length; i += 16, o += 12)
            {
                var value = Vector128.LoadUnsafe(ref src, (nuint)i);
                var result = Ssse3.Shuffle(value, mask);
                Unsafe.WriteUnaligned(ref Unsafe.Add(ref dst, o), result.AsUInt64().ToScalar());
                Unsafe.WriteUnaligned(ref Unsafe.Add(ref dst, o + 8), Sse2.ShiftRightLogical128BitLane(result, 8).AsUInt32().ToScalar());
            }
        }
#endif
        var first = swapRedBlue ? 2 : 0;
        var third = swapRedBlue ? 0 : 2;
        for (; i + 4 <= source.Length; i += 4, o += 3)
        {
            destination[o] = source[i + first];
            destination[o + 1] = source[i + 1];
            destination[o + 2] = source[i + third];
        }
    }

    private static Boolean TryBinarizeSimd(Span<Byte> data, Int32 stride, Int32 width, Int32 height, Byte threshold)
    {
#if NET8_0_OR_GREATER
        if (!Vector256.IsHardwareAccelerated) return false;

        var limit = Vector256.Create(threshold);
        var white = Vector256.Create((Byte)255);
        for (var y = 0; y < height; y++)
        {
            var row = y * stride;
            var end = row + width;
            var x = row;
            for (; x + Vector256<Byte>.Count <= end; x += Vector256<Byte>.Count)
            {
                var value = Vector256.LoadUnsafe(ref data[x]);
                var mask = Vector256.GreaterThanOrEqual(value, limit);
                Vector256.BitwiseAnd(mask, white).StoreUnsafe(ref data[x]);
            }
            for (; x < end; x++) data[x] = data[x] >= threshold ? (Byte)255 : (Byte)0;
        }

        return true;
#else
        _ = data;
        _ = stride;
        _ = width;
        _ = height;
        _ = threshold;

        return false;
#endif
    }
}

