#if NET8_0_OR_GREATER
using System.Runtime.CompilerServices;
using System.Runtime.Intrinsics;
#endif

namespace NewLife.Imaging.Processing;

public static partial class ImageProcessor
{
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
