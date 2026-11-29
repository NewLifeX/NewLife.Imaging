#if NET8_0_OR_GREATER
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;

namespace NewLife.Imaging.Processing;

public static partial class ImageProcessor
{
    /// <summary>分离式卷积的 AVX2 快速路径，一次处理两个 RGBA 像素</summary>
    /// <param name="source">源图像帧</param>
    /// <param name="line">归一化的一维卷积核</param>
    /// <returns>结果帧；当前机器不支持 AVX2 或图像太小时返回 null，由标量路径处理</returns>
    private static ImageFrame TryConvolveSeparableSimd(ImageFrame source, Double[] line)
    {
        if (!Avx2.IsSupported) return null;

        var width = source.Width;
        var height = source.Height;
        var radius = line.Length / 2;
        if (width < radius * 2 + 2 || height < 1) return null;

        var fixedLine = ToFixedWeights(line, 1);
        var work = Convert(source, PixelFormat.Rgba32);
        var horizontal = new ImageFrame(width, height, PixelFormat.Rgba32);
        var result = new ImageFrame(width, height, PixelFormat.Rgba32);
        var workStride = work.Stride;
        var horizontalStride = horizontal.Stride;
        var resultStride = result.Stride;
        var taps = fixedLine.Length;
        var simdStart = radius;
        var simdEnd = width - radius - 1;
        var round = Vector256.Create(32768);
        var zero = Vector256<Int32>.Zero;
        var max = Vector256.Create(255);

        void HorizontalRow(Int32 y)
        {
            var src = work.GetPixelSpan();
            var dst = horizontal.GetPixelSpan();
            var row = y * workStride;
            var target = y * horizontalStride;
            ref var srcRef = ref MemoryMarshal.GetReference(src);
            Span<Int32> values8 = stackalloc Int32[8];

            var x = 0;
            for (; x < simdStart && x < width; x++) HorizontalPixel(src, dst, row, target, x);

            for (; x + 1 < simdEnd; x += 2)
            {
                var sum = Vector256<Int32>.Zero;
                for (var k = 0; k < taps; k++)
                {
                    var offset = row + (x + k - radius) * 4;
                    var raw = Unsafe.ReadUnaligned<UInt64>(ref Unsafe.Add(ref srcRef, offset));
                    var values = Avx2.ConvertToVector256Int32(Vector128.Create(raw).AsByte());
                    sum = Avx2.Add(sum, Avx2.MultiplyLow(values, Vector256.Create(fixedLine[k])));
                }

                var rounded = Avx2.ShiftRightArithmetic(Avx2.Add(sum, round), 16);
                var clamped = Avx2.Min(Avx2.Max(rounded, zero), max);
                clamped.CopyTo(values8);

                var index = target + x * 4;
                for (var i = 0; i < 8; i++) dst[index + i] = (Byte)values8[i];
            }

            for (; x < width; x++) HorizontalPixel(src, dst, row, target, x);
        }

        void HorizontalPixel(ReadOnlySpan<Byte> src, Span<Byte> dst, Int32 row, Int32 target, Int32 x)
        {
            var r = 0;
            var g = 0;
            var b = 0;
            var a = 0;
            for (var k = 0; k < taps; k++)
            {
                var sx = x + k - radius;
                if (sx < 0) sx = 0;
                else if (sx >= width) sx = width - 1;

                var weight = fixedLine[k];
                var offset = row + sx * 4;
                r += src[offset] * weight;
                g += src[offset + 1] * weight;
                b += src[offset + 2] * weight;
                a += src[offset + 3] * weight;
            }

            var index = target + x * 4;
            dst[index] = ToByteFixed(r);
            dst[index + 1] = ToByteFixed(g);
            dst[index + 2] = ToByteFixed(b);
            dst[index + 3] = ToByteFixed(a);
        }

        void VerticalRow(Int32 y)
        {
            var middle = horizontal.GetPixelSpan();
            var final = result.GetPixelSpan();
            var rowOffsets = new Int32[taps];
            for (var k = 0; k < taps; k++)
            {
                var sy = y + k - radius;
                if (sy < 0) sy = 0;
                else if (sy >= height) sy = height - 1;
                rowOffsets[k] = sy * horizontalStride;
            }

            ref var middleRef = ref MemoryMarshal.GetReference(middle);
            Span<Int32> values8 = stackalloc Int32[8];

            var x = 0;
            for (; x + 1 < width; x += 2)
            {
                var sum = Vector256<Int32>.Zero;
                for (var k = 0; k < taps; k++)
                {
                    var offset = rowOffsets[k] + x * 4;
                    var raw = Unsafe.ReadUnaligned<UInt64>(ref Unsafe.Add(ref middleRef, offset));
                    var values = Avx2.ConvertToVector256Int32(Vector128.Create(raw).AsByte());
                    sum = Avx2.Add(sum, Avx2.MultiplyLow(values, Vector256.Create(fixedLine[k])));
                }

                var rounded = Avx2.ShiftRightArithmetic(Avx2.Add(sum, round), 16);
                var clamped = Avx2.Min(Avx2.Max(rounded, zero), max);
                clamped.CopyTo(values8);

                var index = y * resultStride + x * 4;
                for (var i = 0; i < 8; i++) final[index + i] = (Byte)values8[i];
            }

            for (; x < width; x++) VerticalPixel(middle, final, rowOffsets, y, x);
        }

        void VerticalPixel(ReadOnlySpan<Byte> middle, Span<Byte> final, Int32[] rowOffsets, Int32 y, Int32 x)
        {
            var r = 0;
            var g = 0;
            var b = 0;
            var a = 0;
            var baseOffset = x * 4;
            for (var k = 0; k < taps; k++)
            {
                var weight = fixedLine[k];
                var offset = rowOffsets[k] + baseOffset;
                r += middle[offset] * weight;
                g += middle[offset + 1] * weight;
                b += middle[offset + 2] * weight;
                a += middle[offset + 3] * weight;
            }

            var index = y * resultStride + x * 4;
            final[index] = ToByteFixed(r);
            final[index + 1] = ToByteFixed(g);
            final[index + 2] = ToByteFixed(b);
            final[index + 3] = ToByteFixed(a);
        }

        if (UseParallel(width, height))
        {
            Parallel.For(0, height, HorizontalRow);
            Parallel.For(0, height, VerticalRow);
        }
        else
        {
            for (var y = 0; y < height; y++) HorizontalRow(y);
            for (var y = 0; y < height; y++) VerticalRow(y);
        }

        return Restore(result, source.Format);
    }

    /// <summary>通用二维卷积的 AVX2 快速路径，一次处理两个 RGBA 像素；仅适用于 9×9 以内的小核</summary>
    /// <param name="source">源图像帧</param>
    /// <param name="fixedKernel">16.16 定点卷积核</param>
    /// <param name="size">卷积核边长</param>
    /// <param name="fixedBias">16.16 定点偏移量</param>
    /// <returns>结果帧；当前机器不支持 AVX2 或图像/核太小时返回 null，由标量路径处理</returns>
    private static ImageFrame TryConvolveSimd(ImageFrame source, Int32[] fixedKernel, Int32 size, Int32 fixedBias)
    {
        if (!Avx2.IsSupported || size > 9) return null;

        var width = source.Width;
        var height = source.Height;
        var half = size / 2;
        if (width < size + 1 || height < size) return null;

        var work = Convert(source, PixelFormat.Rgba32);
        var result = new ImageFrame(width, height, PixelFormat.Rgba32);
        var stride = work.Stride;
        var dstStride = result.Stride;
        var simdStart = half;
        var simdEnd = width - half - 1;
        var round = Vector256.Create(32768 + fixedBias);
        var zero = Vector256<Int32>.Zero;
        var max = Vector256.Create(255);

        void ConvolveRow(Int32 y)
        {
            var src = work.GetPixelSpan();
            var dst = result.GetPixelSpan();
            var rowOffsets = new Int32[size];
            for (var ky = 0; ky < size; ky++)
            {
                var sy = y + ky - half;
                if (sy < 0) sy = 0;
                else if (sy >= height) sy = height - 1;
                rowOffsets[ky] = sy * stride;
            }

            ref var srcRef = ref MemoryMarshal.GetReference(src);
            Span<Int32> values8 = stackalloc Int32[8];

            var x = 0;
            for (; x < simdStart && x < width; x++) ConvolvePixel(src, dst, rowOffsets, x, y);

            for (; x + 1 < simdEnd; x += 2)
            {
                var sum = Vector256<Int32>.Zero;
                for (var ky = 0; ky < size; ky++)
                {
                    var row = rowOffsets[ky];
                    for (var kx = 0; kx < size; kx++)
                    {
                        var offset = row + (x + kx - half) * 4;
                        var raw = Unsafe.ReadUnaligned<UInt64>(ref Unsafe.Add(ref srcRef, offset));
                        var values = Avx2.ConvertToVector256Int32(Vector128.Create(raw).AsByte());
                        sum = Avx2.Add(sum, Avx2.MultiplyLow(values, Vector256.Create(fixedKernel[ky * size + kx])));
                    }
                }

                var rounded = Avx2.ShiftRightArithmetic(Avx2.Add(sum, round), 16);
                var clamped = Avx2.Min(Avx2.Max(rounded, zero), max);
                clamped.CopyTo(values8);

                var index = y * dstStride + x * 4;
                for (var i = 0; i < 8; i++) dst[index + i] = (Byte)values8[i];
            }

            for (; x < width; x++) ConvolvePixel(src, dst, rowOffsets, x, y);
        }

        void ConvolvePixel(ReadOnlySpan<Byte> src, Span<Byte> dst, Int32[] rowOffsets, Int32 x, Int32 y)
        {
            var r = 0L;
            var g = 0L;
            var b = 0L;
            var a = 0L;
            for (var ky = 0; ky < size; ky++)
            {
                var row = rowOffsets[ky];
                for (var kx = 0; kx < size; kx++)
                {
                    var sx = x + kx - half;
                    if (sx < 0) sx = 0;
                    else if (sx >= width) sx = width - 1;

                    var weight = fixedKernel[ky * size + kx];
                    var offset = row + sx * 4;
                    r += src[offset] * (Int64)weight;
                    g += src[offset + 1] * (Int64)weight;
                    b += src[offset + 2] * (Int64)weight;
                    a += src[offset + 3] * (Int64)weight;
                }
            }

            var index = y * dstStride + x * 4;
            dst[index] = ToByteFixed(r + fixedBias);
            dst[index + 1] = ToByteFixed(g + fixedBias);
            dst[index + 2] = ToByteFixed(b + fixedBias);
            dst[index + 3] = ToByteFixed(a + fixedBias);
        }

        if (UseParallel(width, height))
            Parallel.For(0, height, ConvolveRow);
        else
            for (var y = 0; y < height; y++) ConvolveRow(y);

        return Restore(result, source.Format);
    }
}
#endif
