#if NET8_0_OR_GREATER
namespace NewLife.Imaging.Processing;

/// <summary>OpenCL C 卷积 kernel 源码，运行时由显卡驱动编译</summary>
internal static class OpenClKernels
{
    public const String Source = @"
__kernel void convolve_h(__global const uchar* src, __global uchar* dst, __global const int* weights, const int taps, const int radius, const int width, const int height, const int stride)
{
    int x0 = get_global_id(0) * 4;
    int y = get_global_id(1);
    if (x0 >= width || y >= height) return;

    int row = y * stride;
    for (int i = 0; i < 4; i++)
    {
        int x = x0 + i;
        if (x >= width) break;

        int r = 0, g = 0, b = 0, a = 0;
        for (int k = 0; k < taps; k++)
        {
            int sx = x + k - radius;
            sx = sx < 0 ? 0 : (sx >= width ? width - 1 : sx);
            int o = row + sx * 4;
            uchar4 p = vload4(0, src + o);
            int w = weights[k];
            r += p.x * w;
            g += p.y * w;
            b += p.z * w;
            a += p.w * w;
        }

        int index = row + x * 4;
        uchar4 value = (uchar4)((uchar)clamp((r + 32768) >> 16, 0, 255),
                                (uchar)clamp((g + 32768) >> 16, 0, 255),
                                (uchar)clamp((b + 32768) >> 16, 0, 255),
                                (uchar)clamp((a + 32768) >> 16, 0, 255));
        vstore4(value, 0, dst + index);
    }
}

__kernel void convolve_v(__global const uchar* src, __global uchar* dst, __global const int* weights, const int taps, const int radius, const int width, const int height, const int stride)
{
    int x0 = get_global_id(0) * 4;
    int y = get_global_id(1);
    if (x0 >= width || y >= height) return;

    for (int i = 0; i < 4; i++)
    {
        int x = x0 + i;
        if (x >= width) break;

        int r = 0, g = 0, b = 0, a = 0;
        for (int k = 0; k < taps; k++)
        {
            int sy = y + k - radius;
            sy = sy < 0 ? 0 : (sy >= height ? height - 1 : sy);
            int o = sy * stride + x * 4;
            uchar4 p = vload4(0, src + o);
            int w = weights[k];
            r += p.x * w;
            g += p.y * w;
            b += p.z * w;
            a += p.w * w;
        }

        int index = y * stride + x * 4;
        uchar4 value = (uchar4)((uchar)clamp((r + 32768) >> 16, 0, 255),
                                (uchar)clamp((g + 32768) >> 16, 0, 255),
                                (uchar)clamp((b + 32768) >> 16, 0, 255),
                                (uchar)clamp((a + 32768) >> 16, 0, 255));
        vstore4(value, 0, dst + index);
    }
}
";
}
#endif
