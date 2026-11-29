#if NET8_0_OR_GREATER
using System.Runtime.InteropServices;

namespace NewLife.Imaging.Processing;

/// <summary>OpenCL 1.2 的 P/Invoke 声明；由显卡驱动提供 OpenCL 运行时，不随包分发原生文件</summary>
internal static class OpenClApi
{
    public const Int32 Success = 0;

    public const UInt32 DeviceTypeGpu = 1 << 2;

    public const UInt64 MemReadOnly = 1UL << 2;
    public const UInt64 MemWriteOnly = 1UL << 1;
    public const UInt64 MemReadWrite = 1UL << 0;
    public const UInt64 MemCopyHostPtr = 1UL << 5;

    public const UInt32 DeviceName = 0x102B;
    public const UInt32 DeviceGlobalMemSize = 0x101F;
    public const UInt32 DeviceMaxComputeUnits = 0x1002;
    public const UInt32 DeviceHostUnifiedMemory = 0x1035;
    public const UInt32 DeviceVersion = 0x102F;
    public const UInt32 ProgramBuildLog = 0x1183;

    private const String Library = "OpenCL";
    private const CallingConvention Convention = CallingConvention.Winapi;

    [DllImport(Library, CallingConvention = Convention)]
    public static extern Int32 clGetPlatformIDs(UInt32 entries, IntPtr platforms, out UInt32 count);

    [DllImport(Library, CallingConvention = Convention)]
    public static extern Int32 clGetDeviceIDs(IntPtr platform, UInt32 deviceType, UInt32 entries, IntPtr devices, out UInt32 count);

    [DllImport(Library, CallingConvention = Convention)]
    public static extern Int32 clGetDeviceInfo(IntPtr device, UInt32 param, UIntPtr size, IntPtr value, out UIntPtr sizeRet);

    [DllImport(Library, CallingConvention = Convention)]
    public static extern IntPtr clCreateContext(IntPtr properties, UInt32 count, IntPtr[] devices, IntPtr notify, IntPtr userData, out Int32 error);

    [DllImport(Library, CallingConvention = Convention)]
    public static extern IntPtr clCreateCommandQueue(IntPtr context, IntPtr device, UInt64 properties, out Int32 error);

    [DllImport(Library, CallingConvention = Convention)]
    public static extern IntPtr clCreateProgramWithSource(IntPtr context, UInt32 count, IntPtr strings, IntPtr lengths, out Int32 error);

    [DllImport(Library, CallingConvention = Convention)]
    public static extern Int32 clBuildProgram(IntPtr program, UInt32 count, IntPtr devices, String options, IntPtr notify, IntPtr userData);

    [DllImport(Library, CallingConvention = Convention)]
    public static extern Int32 clGetProgramBuildInfo(IntPtr program, IntPtr device, UInt32 param, UIntPtr size, IntPtr value, out UIntPtr sizeRet);

    [DllImport(Library, CallingConvention = Convention)]
    public static extern IntPtr clCreateKernel(IntPtr program, String name, out Int32 error);

    [DllImport(Library, CallingConvention = Convention)]
    public static extern Int32 clSetKernelArg(IntPtr kernel, UInt32 index, UIntPtr size, IntPtr value);

    [DllImport(Library, CallingConvention = Convention)]
    public static extern IntPtr clCreateBuffer(IntPtr context, UInt64 flags, UIntPtr size, IntPtr host, out Int32 error);

    [DllImport(Library, CallingConvention = Convention)]
    public static extern Int32 clEnqueueWriteBuffer(IntPtr queue, IntPtr buffer, UInt32 blocking, UIntPtr offset, UIntPtr size, IntPtr ptr, UInt32 events, IntPtr waitList, IntPtr evt);

    [DllImport(Library, CallingConvention = Convention)]
    public static extern Int32 clEnqueueReadBuffer(IntPtr queue, IntPtr buffer, UInt32 blocking, UIntPtr offset, UIntPtr size, IntPtr ptr, UInt32 events, IntPtr waitList, IntPtr evt);

    [DllImport(Library, CallingConvention = Convention)]
    public static extern Int32 clEnqueueNDRangeKernel(IntPtr queue, IntPtr kernel, UInt32 dimensions, IntPtr globalOffset, IntPtr[] globalSize, IntPtr[] localSize, UInt32 events, IntPtr waitList, IntPtr evt);

    [DllImport(Library, CallingConvention = Convention)]
    public static extern Int32 clFinish(IntPtr queue);

    [DllImport(Library, CallingConvention = Convention)]
    public static extern Int32 clReleaseMemObject(IntPtr buffer);

    [DllImport(Library, CallingConvention = Convention)]
    public static extern Int32 clReleaseKernel(IntPtr kernel);

    [DllImport(Library, CallingConvention = Convention)]
    public static extern Int32 clReleaseProgram(IntPtr program);

    [DllImport(Library, CallingConvention = Convention)]
    public static extern Int32 clReleaseCommandQueue(IntPtr queue);

    [DllImport(Library, CallingConvention = Convention)]
    public static extern Int32 clReleaseContext(IntPtr context);
}
#endif
