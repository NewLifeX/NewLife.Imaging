#if NET8_0_OR_GREATER
using System.Runtime.InteropServices;
using NewLife.Imaging.Processing;

namespace NewLife.Imaging.Codecs;

/// <summary>NVIDIA nvJPEG 的可选 GPU 解码路径；CUDA 12.x 运行时缺失或解码失败时回退托管解码</summary>
internal static class NvJpegDecoder
{
    private const String NvJpegLib = "nvjpeg64_12";
    private const String CudaLib = "cudart64_12";
    private const Int32 OutputRgbi = 5;
    private const Int32 MemcpyDeviceToHost = 2;

    private static readonly Object _sync = new();
    private static Boolean _initialized;
    private static Boolean _available;
    private static IntPtr _handle;
    private static IntPtr _state;
    private static IntPtr _deviceBuffer;
    private static Int32 _deviceSize;

    /// <summary>尝试用 nvJPEG 解码；不可用或失败时返回 false，由调用方走托管解码</summary>
    /// <param name="data">JPEG 数据</param>
    /// <param name="target">目标像素格式</param>
    /// <param name="frame">解码结果</param>
    /// <returns>成功返回 true</returns>
    public static Boolean TryDecode(ReadOnlySpan<Byte> data, PixelFormat target, out ImageFrame frame)
    {
        frame = null;
        lock (_sync)
        {
            if (!EnsureInitialized()) return false;

            try
            {
                return DecodeCore(data, target, out frame);
            }
            catch (DllNotFoundException)
            {
                _available = false;
                return false;
            }
            catch (EntryPointNotFoundException)
            {
                _available = false;
                return false;
            }
            catch (Exception)
            {
                return false;
            }
        }
    }

    private static Boolean EnsureInitialized()
    {
        if (_initialized) return _available;
        _initialized = true;

        try
        {
            TryLoadCudaNative();
            Check(nvjpegCreateSimple(out _handle));
            Check(nvjpegJpegStateCreate(_handle, out _state));
            _available = true;
        }
        catch (DllNotFoundException)
        {
            _available = false;
        }
        catch (EntryPointNotFoundException)
        {
            _available = false;
        }
        catch (Exception)
        {
            _available = false;
        }

        return _available;
    }

    private static Boolean DecodeCore(ReadOnlySpan<Byte> data, PixelFormat target, out ImageFrame frame)
    {
        frame = null;

        var widths = new Int32[4];
        var heights = new Int32[4];
        unsafe
        {
            fixed (Byte* p = data)
            {
                var ptr = (IntPtr)p;
                var length = (UIntPtr)data.Length;
                if (nvjpegGetImageInfo(_handle, ptr, length, out var components, out _, widths, heights) != 0) return false;
                // 只处理灰度与三通道；CMYK 等交回托管解码
                if (components != 1 && components != 3) return false;

                var width = widths[0];
                var height = heights[0];
                if (width <= 0 || height <= 0) return false;

                var size64 = (Int64)width * height * 3;
                if (size64 <= 0 || size64 > Int32.MaxValue) return false;
                var size = (Int32)size64;
                EnsureDeviceBuffer(size);

                var image = new NvJpegImage
                {
                    Channel0 = _deviceBuffer,
                    Pitch0 = (UIntPtr)(width * 3),
                };
                if (nvjpegDecode(_handle, _state, ptr, length, OutputRgbi, ref image, IntPtr.Zero) != 0) return false;
                if (cudaDeviceSynchronize() != 0) return false;

                var host = Marshal.AllocHGlobal(size);
                try
                {
                    if (cudaMemcpy(host, _deviceBuffer, (UIntPtr)size, MemcpyDeviceToHost) != 0) return false;

                    var result = new ImageFrame(width, height, PixelFormat.Rgba32);
                    var span = result.GetPixelSpan();
                    var rgb = new ReadOnlySpan<Byte>((void*)host, size);
                    var si = 0;
                    var di = 0;
                    for (var i = 0; i < width * height; i++)
                    {
                        span[di] = rgb[si];
                        span[di + 1] = rgb[si + 1];
                        span[di + 2] = rgb[si + 2];
                        span[di + 3] = 255;
                        si += 3;
                        di += 4;
                    }

                    frame = target == PixelFormat.Rgba32 ? result : ImageProcessor.Convert(result, target);
                    return true;
                }
                finally
                {
                    Marshal.FreeHGlobal(host);
                }
            }
        }
    }

    private static void EnsureDeviceBuffer(Int32 size)
    {
        if (_deviceSize >= size) return;

        if (_deviceBuffer != IntPtr.Zero)
        {
            cudaFree(_deviceBuffer);
            _deviceBuffer = IntPtr.Zero;
            _deviceSize = 0;
        }

        Check(cudaMalloc(out _deviceBuffer, (UIntPtr)size));
        _deviceSize = size;
    }

    private static void TryLoadCudaNative()
    {
        if (!OperatingSystem.IsWindows()) return;

        var cudaPath = Environment.GetEnvironmentVariable("CUDA_PATH");
        if (String.IsNullOrEmpty(cudaPath)) return;

        var dll = System.IO.Path.Combine(cudaPath, "bin", "nvjpeg64_12.dll");
        if (System.IO.File.Exists(dll)) LoadLibraryEx(dll, IntPtr.Zero, 0x8);
    }

    private static void Check(Int32 status)
    {
        if (status != 0) throw new InvalidOperationException($"nvJPEG/CUDA status={status}");
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NvJpegImage
    {
        public IntPtr Channel0;
        public IntPtr Channel1;
        public IntPtr Channel2;
        public IntPtr Channel3;
        public UIntPtr Pitch0;
        public UIntPtr Pitch1;
        public UIntPtr Pitch2;
        public UIntPtr Pitch3;
    }

    [DllImport(NvJpegLib, CallingConvention = CallingConvention.Winapi)]
    private static extern Int32 nvjpegCreateSimple(out IntPtr handle);

    [DllImport(NvJpegLib, CallingConvention = CallingConvention.Winapi)]
    private static extern Int32 nvjpegJpegStateCreate(IntPtr handle, out IntPtr state);

    [DllImport(NvJpegLib, CallingConvention = CallingConvention.Winapi)]
    private static extern Int32 nvjpegGetImageInfo(IntPtr handle, IntPtr data, UIntPtr length, out Int32 components, out Int32 subsampling, Int32[] widths, Int32[] heights);

    [DllImport(NvJpegLib, CallingConvention = CallingConvention.Winapi)]
    private static extern Int32 nvjpegDecode(IntPtr handle, IntPtr state, IntPtr data, UIntPtr length, Int32 outputFormat, ref NvJpegImage destination, IntPtr stream);

    [DllImport(CudaLib, CallingConvention = CallingConvention.Winapi)]
    private static extern Int32 cudaMalloc(out IntPtr ptr, UIntPtr size);

    [DllImport(CudaLib, CallingConvention = CallingConvention.Winapi)]
    private static extern Int32 cudaFree(IntPtr ptr);

    [DllImport(CudaLib, CallingConvention = CallingConvention.Winapi)]
    private static extern Int32 cudaMemcpy(IntPtr dst, IntPtr src, UIntPtr size, Int32 kind);

    [DllImport(CudaLib, CallingConvention = CallingConvention.Winapi)]
    private static extern Int32 cudaDeviceSynchronize();

    [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr LoadLibraryEx(String fileName, IntPtr file, UInt32 flags);
}
#endif
