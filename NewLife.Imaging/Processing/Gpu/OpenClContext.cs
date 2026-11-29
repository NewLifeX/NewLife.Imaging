#if NET8_0_OR_GREATER
using System.Runtime.InteropServices;

namespace NewLife.Imaging.Processing;

/// <summary>OpenCL 设备上下文；负责程序编译、卷积 kernel 调用与失败回退</summary>
internal sealed class OpenClContext : IDisposable
{
    private readonly IntPtr _context;
    private readonly IntPtr _queue;
    private readonly IntPtr _device;
    private readonly IntPtr _program;
    private readonly IntPtr _kernelH;
    private readonly IntPtr _kernelV;
    private readonly Object _sync = new();
    private Boolean _disposed;
    private IntPtr _srcBuffer;
    private IntPtr _tempBuffer;
    private IntPtr _dstBuffer;
    private Int32 _bufferSize;

    /// <summary>设备名称，用于诊断</summary>
    public String DeviceName { get; }

    private OpenClContext(IntPtr context, IntPtr queue, IntPtr device, IntPtr program, IntPtr kernelH, IntPtr kernelV, String deviceName)
    {
        _context = context;
        _queue = queue;
        _device = device;
        _program = program;
        _kernelH = kernelH;
        _kernelV = kernelV;
        DeviceName = deviceName;
    }

    /// <summary>探测并创建可用的 OpenCL 上下文；没有可用 GPU 或编译失败时返回 null</summary>
    /// <returns>可用的上下文，失败返回 null</returns>
    public static OpenClContext TryCreate()
    {
        try
        {
            if (OpenClApi.clGetPlatformIDs(0, IntPtr.Zero, out var platformCount) != OpenClApi.Success || platformCount == 0) return null;

            var platformsPtr = Marshal.AllocHGlobal((Int32)platformCount * IntPtr.Size);
            try
            {
                if (OpenClApi.clGetPlatformIDs(platformCount, platformsPtr, out _) != OpenClApi.Success) return null;

                var fallback = IntPtr.Zero;
                for (var p = 0; p < platformCount; p++)
                {
                    var platform = Marshal.ReadIntPtr(platformsPtr, p * IntPtr.Size);
                    if (OpenClApi.clGetDeviceIDs(platform, OpenClApi.DeviceTypeGpu, 0, IntPtr.Zero, out var deviceCount) != OpenClApi.Success || deviceCount == 0) continue;

                    var devicesPtr = Marshal.AllocHGlobal((Int32)deviceCount * IntPtr.Size);
                    try
                    {
                        if (OpenClApi.clGetDeviceIDs(platform, OpenClApi.DeviceTypeGpu, deviceCount, devicesPtr, out _) != OpenClApi.Success) continue;

                        for (var d = 0; d < deviceCount; d++)
                        {
                            var device = Marshal.ReadIntPtr(devicesPtr, d * IntPtr.Size);
                            // 优先独显；核显（统一内存）留作兜底
                            if (GetDeviceUInt32(device, OpenClApi.DeviceHostUnifiedMemory) != 0)
                            {
                                if (fallback == IntPtr.Zero) fallback = device;
                                continue;
                            }

                            var context = Create(device);
                            if (context != null) return context;
                        }
                    }
                    finally
                    {
                        Marshal.FreeHGlobal(devicesPtr);
                    }
                }

                if (fallback != IntPtr.Zero) return Create(fallback);
            }
            finally
            {
                Marshal.FreeHGlobal(platformsPtr);
            }
        }
        catch (DllNotFoundException) { }
        catch (EntryPointNotFoundException) { }
        catch (Exception) { }

        return null;
    }

    private static OpenClContext Create(IntPtr device)
    {
        var context = IntPtr.Zero;
        var queue = IntPtr.Zero;
        var program = IntPtr.Zero;
        var kernelH = IntPtr.Zero;
        var kernelV = IntPtr.Zero;
        try
        {
            context = OpenClApi.clCreateContext(IntPtr.Zero, 1, [device], IntPtr.Zero, IntPtr.Zero, out var error);
            if (error != OpenClApi.Success || context == IntPtr.Zero) return null;

            queue = OpenClApi.clCreateCommandQueue(context, device, 0, out error);
            if (error != OpenClApi.Success || queue == IntPtr.Zero) return null;

            var sourcePtr = Marshal.StringToHGlobalAnsi(OpenClKernels.Source);
            var stringsPtr = Marshal.AllocHGlobal(IntPtr.Size);
            try
            {
                Marshal.WriteIntPtr(stringsPtr, sourcePtr);
                program = OpenClApi.clCreateProgramWithSource(context, 1, stringsPtr, IntPtr.Zero, out error);
            }
            finally
            {
                Marshal.FreeHGlobal(stringsPtr);
                Marshal.FreeHGlobal(sourcePtr);
            }
            if (error != OpenClApi.Success || program == IntPtr.Zero) return null;

            if (OpenClApi.clBuildProgram(program, 0, IntPtr.Zero, "-cl-std=CL1.2", IntPtr.Zero, IntPtr.Zero) != OpenClApi.Success) return null;

            kernelH = OpenClApi.clCreateKernel(program, "convolve_h", out error);
            if (error != OpenClApi.Success || kernelH == IntPtr.Zero) return null;

            kernelV = OpenClApi.clCreateKernel(program, "convolve_v", out error);
            if (error != OpenClApi.Success || kernelV == IntPtr.Zero) return null;

            var result = new OpenClContext(context, queue, device, program, kernelH, kernelV, GetDeviceString(device, OpenClApi.DeviceName));
            context = queue = program = kernelH = kernelV = IntPtr.Zero;

            if (!result.SelfTest())
            {
                result.Dispose();
                return null;
            }

            return result;
        }
        catch (Exception)
        {
            return null;
        }
        finally
        {
            if (kernelV != IntPtr.Zero) OpenClApi.clReleaseKernel(kernelV);
            if (kernelH != IntPtr.Zero) OpenClApi.clReleaseKernel(kernelH);
            if (program != IntPtr.Zero) OpenClApi.clReleaseProgram(program);
            if (queue != IntPtr.Zero) OpenClApi.clReleaseCommandQueue(queue);
            if (context != IntPtr.Zero) OpenClApi.clReleaseContext(context);
        }
    }

    /// <summary>用单位核对小图做一次自检，失败则禁用 GPU</summary>
    /// <returns>自检通过返回 true</returns>
    private Boolean SelfTest()
    {
        try
        {
            var frame = ImageFrame.Create(32, 32, PixelFormat.Rgba32);
            for (var y = 0; y < frame.Height; y++)
            {
                var row = frame.GetRowSpan(y);
                for (var x = 0; x < frame.Width; x++)
                {
                    var offset = x * 4;
                    row[offset] = 200;
                    row[offset + 1] = 200;
                    row[offset + 2] = 200;
                    row[offset + 3] = 255;
                }
            }

            var result = Run(frame, [0, 65536, 0], 1);
            if (result == null) return false;

            var data = result.ToArray();
            for (var i = 0; i < data.Length; i += 4)
            {
                if (data[i] != 200 || data[i + 1] != 200 || data[i + 2] != 200 || data[i + 3] != 255) return false;
            }

            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>执行分离式卷积；失败返回 null，由 CPU 路径兜底</summary>
    /// <param name="source">源图像帧</param>
    /// <param name="line">归一化的一维卷积核</param>
    /// <returns>结果帧，失败返回 null</returns>
    public ImageFrame TryConvolveSeparable(ImageFrame source, Double[] line)
    {
        lock (_sync)
        {
            if (_disposed) return null;

            try
            {
                var fixedLine = ImageProcessor.ToFixedWeights(line, 1);
                return Run(source, fixedLine, line.Length / 2);
            }
            catch (Exception)
            {
                return null;
            }
        }
    }

    private ImageFrame Run(ImageFrame source, Int32[] fixedLine, Int32 radius)
    {
        var work = source;
        if (source.Format != PixelFormat.Rgba32) work = ImageProcessor.Convert(source, PixelFormat.Rgba32);
        if (!MemoryMarshal.TryGetArray<Byte>(work.Data, out var srcSegment))
        {
            work = ImageProcessor.Convert(source, PixelFormat.Rgba32);
            if (!MemoryMarshal.TryGetArray<Byte>(work.Data, out srcSegment)) return null;
        }

        var width = work.Width;
        var height = work.Height;
        var stride = work.Stride;
        var size = stride * height;
        var result = new ImageFrame(width, height, PixelFormat.Rgba32);
        if (!MemoryMarshal.TryGetArray<Byte>(result.Data, out var dstSegment)) return null;

        var weightsMem = IntPtr.Zero;
        GCHandle srcHandle = default;
        GCHandle weightsHandle = default;
        GCHandle dstHandle = default;
        try
        {
            EnsureBuffers(size);

            srcHandle = GCHandle.Alloc(srcSegment.Array, GCHandleType.Pinned);
            weightsHandle = GCHandle.Alloc(fixedLine, GCHandleType.Pinned);
            dstHandle = GCHandle.Alloc(dstSegment.Array, GCHandleType.Pinned);

            var srcPtr = IntPtr.Add(srcHandle.AddrOfPinnedObject(), srcSegment.Offset);
            var weightsPtr = weightsHandle.AddrOfPinnedObject();
            var dstPtr = IntPtr.Add(dstHandle.AddrOfPinnedObject(), dstSegment.Offset);

            weightsMem = OpenClApi.clCreateBuffer(_context, OpenClApi.MemReadOnly | OpenClApi.MemCopyHostPtr, (UIntPtr)(fixedLine.Length * sizeof(Int32)), weightsPtr, out var error);
            if (error != OpenClApi.Success || weightsMem == IntPtr.Zero) return null;

            if (OpenClApi.clEnqueueWriteBuffer(_queue, _srcBuffer, 1, UIntPtr.Zero, (UIntPtr)size, srcPtr, 0, IntPtr.Zero, IntPtr.Zero) != OpenClApi.Success) return null;

            unsafe
            {
                var src = _srcBuffer;
                var temp = _tempBuffer;
                var dst = _dstBuffer;
                var weights = weightsMem;
                var taps = fixedLine.Length;
                var radiusValue = radius;
                var w = width;
                var h = height;
                var s = stride;

                SetArg(_kernelH, 0, (IntPtr)(&src));
                SetArg(_kernelH, 1, (IntPtr)(&temp));
                SetArg(_kernelH, 2, (IntPtr)(&weights));
                SetArg(_kernelH, 3, (IntPtr)(&taps));
                SetArg(_kernelH, 4, (IntPtr)(&radiusValue));
                SetArg(_kernelH, 5, (IntPtr)(&w));
                SetArg(_kernelH, 6, (IntPtr)(&h));
                SetArg(_kernelH, 7, (IntPtr)(&s));

                SetArg(_kernelV, 0, (IntPtr)(&temp));
                SetArg(_kernelV, 1, (IntPtr)(&dst));
                SetArg(_kernelV, 2, (IntPtr)(&weights));
                SetArg(_kernelV, 3, (IntPtr)(&taps));
                SetArg(_kernelV, 4, (IntPtr)(&radiusValue));
                SetArg(_kernelV, 5, (IntPtr)(&w));
                SetArg(_kernelV, 6, (IntPtr)(&h));
                SetArg(_kernelV, 7, (IntPtr)(&s));
            }

            var global = new[] { (IntPtr)((width + 3) / 4), (IntPtr)height };
            if (OpenClApi.clEnqueueNDRangeKernel(_queue, _kernelH, 2, IntPtr.Zero, global, null, 0, IntPtr.Zero, IntPtr.Zero) != OpenClApi.Success) return null;
            if (OpenClApi.clEnqueueNDRangeKernel(_queue, _kernelV, 2, IntPtr.Zero, global, null, 0, IntPtr.Zero, IntPtr.Zero) != OpenClApi.Success) return null;
            if (OpenClApi.clEnqueueReadBuffer(_queue, _dstBuffer, 1, UIntPtr.Zero, (UIntPtr)size, dstPtr, 0, IntPtr.Zero, IntPtr.Zero) != OpenClApi.Success) return null;
            if (OpenClApi.clFinish(_queue) != OpenClApi.Success) return null;

            return source.Format == PixelFormat.Rgba32 ? result : ImageProcessor.Convert(result, source.Format);
        }
        finally
        {
            if (weightsMem != IntPtr.Zero) OpenClApi.clReleaseMemObject(weightsMem);
            if (dstHandle.IsAllocated) dstHandle.Free();
            if (weightsHandle.IsAllocated) weightsHandle.Free();
            if (srcHandle.IsAllocated) srcHandle.Free();
        }
    }

    private void EnsureBuffers(Int32 size)
    {
        if (_bufferSize >= size) return;

        ReleaseBuffers();

        var src = OpenClApi.clCreateBuffer(_context, OpenClApi.MemReadWrite, (UIntPtr)size, IntPtr.Zero, out var error);
        if (error != OpenClApi.Success || src == IntPtr.Zero) throw new InvalidOperationException("clCreateBuffer failed");

        var temp = OpenClApi.clCreateBuffer(_context, OpenClApi.MemReadWrite, (UIntPtr)size, IntPtr.Zero, out error);
        if (error != OpenClApi.Success || temp == IntPtr.Zero)
        {
            OpenClApi.clReleaseMemObject(src);
            throw new InvalidOperationException("clCreateBuffer failed");
        }

        var dst = OpenClApi.clCreateBuffer(_context, OpenClApi.MemReadWrite, (UIntPtr)size, IntPtr.Zero, out error);
        if (error != OpenClApi.Success || dst == IntPtr.Zero)
        {
            OpenClApi.clReleaseMemObject(temp);
            OpenClApi.clReleaseMemObject(src);
            throw new InvalidOperationException("clCreateBuffer failed");
        }

        _srcBuffer = src;
        _tempBuffer = temp;
        _dstBuffer = dst;
        _bufferSize = size;
    }

    private void ReleaseBuffers()
    {
        if (_dstBuffer != IntPtr.Zero) OpenClApi.clReleaseMemObject(_dstBuffer);
        if (_tempBuffer != IntPtr.Zero) OpenClApi.clReleaseMemObject(_tempBuffer);
        if (_srcBuffer != IntPtr.Zero) OpenClApi.clReleaseMemObject(_srcBuffer);
        _dstBuffer = _tempBuffer = _srcBuffer = IntPtr.Zero;
        _bufferSize = 0;
    }

    private static unsafe void SetArg(IntPtr kernel, Int32 index, IntPtr value)
    {
        var size = index <= 2 ? IntPtr.Size : sizeof(Int32);
        if (OpenClApi.clSetKernelArg(kernel, (UInt32)index, (UIntPtr)size, value) != OpenClApi.Success)
            throw new InvalidOperationException("clSetKernelArg failed");
    }

    private static String GetDeviceString(IntPtr device, UInt32 param)
    {
        try
        {
            OpenClApi.clGetDeviceInfo(device, param, UIntPtr.Zero, IntPtr.Zero, out var size);
            if (size == UIntPtr.Zero) return String.Empty;

            var ptr = Marshal.AllocHGlobal((Int32)size);
            try
            {
                if (OpenClApi.clGetDeviceInfo(device, param, size, ptr, out _) == OpenClApi.Success)
                    return Marshal.PtrToStringAnsi(ptr) ?? String.Empty;
            }
            finally
            {
                Marshal.FreeHGlobal(ptr);
            }
        }
        catch (Exception) { }

        return String.Empty;
    }

    private static UInt32 GetDeviceUInt32(IntPtr device, UInt32 param)
    {
        var ptr = Marshal.AllocHGlobal(sizeof(UInt32));
        try
        {
            return OpenClApi.clGetDeviceInfo(device, param, (UIntPtr)sizeof(UInt32), ptr, out _) == OpenClApi.Success
                ? (UInt32)Marshal.ReadInt32(ptr)
                : 0;
        }
        finally
        {
            Marshal.FreeHGlobal(ptr);
        }
    }

    /// <summary>释放 OpenCL 资源</summary>
    public void Dispose()
    {
        lock (_sync)
        {
            if (_disposed) return;
            _disposed = true;

            ReleaseBuffers();
            if (_kernelV != IntPtr.Zero) OpenClApi.clReleaseKernel(_kernelV);
            if (_kernelH != IntPtr.Zero) OpenClApi.clReleaseKernel(_kernelH);
            if (_program != IntPtr.Zero) OpenClApi.clReleaseProgram(_program);
            if (_queue != IntPtr.Zero) OpenClApi.clReleaseCommandQueue(_queue);
            if (_context != IntPtr.Zero) OpenClApi.clReleaseContext(_context);
        }
    }
}
#endif
