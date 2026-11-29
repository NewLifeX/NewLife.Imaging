using System.Runtime.InteropServices;
using System.Runtime.Intrinsics.Arm;
using System.Runtime.Intrinsics.X86;

using Imaging.Certification;

return args.Length == 0 ? Help() : args[0].ToLowerInvariant() switch
{
    "selftest" => SelfTestRunner.Run(args[1..]),
    "manifest" => ManifestRunner.Run(args[1..]),
    "verify" => ManifestRunner.Verify(args[1..]),
    "compat" => CompatRunner.Run(args[1..]),
    "gpu" => GpuRunner.Run(args[1..]),
    "fixtures" => FixtureGenerator.Run(args[1..]),
    "info" => Info(),
    _ => Help(),
};

static Int32 Help()
{
    Console.WriteLine("""
        NewLife.Imaging 跨平台认证程序

        usage:
          Imaging.Certification info
          Imaging.Certification selftest
          Imaging.Certification manifest --out manifest.json [--assets <dir>]
          Imaging.Certification verify --baseline manifest.json [--current manifest.json] [--strict-data]
          Imaging.Certification compat [--out compat.csv] [--assets <dir>]
          Imaging.Certification gpu [--out gpu.json]
          Imaging.Certification fixtures [--assets <dir>]

        说明：
          selftest  逐格式往返、处理、绘制、异步与内存冒烟，失败返回非 0。
          manifest  生成编码字节与解码像素的 SHA-256 清单，供跨平台对比。
          verify    与基线清单逐项比较；像素哈希必须一致。
          compat    与 ImageSharp 做 C1/C2/C4 双向交叉验证。
          gpu       探测 OpenCL/nvJPEG，比较 GPU 与 CPU 结果；无 GPU 时返回 2。
          fixtures  用 ImageSharp 生成跨实现样本到 Assets 目录。
        """);

    return 0;
}

static Int32 Info()
{
    Console.WriteLine($"Machine            : {Environment.MachineName}");
    Console.WriteLine($"OS                 : {RuntimeInformation.OSDescription}");
    Console.WriteLine($"OSArchitecture     : {RuntimeInformation.OSArchitecture}");
    Console.WriteLine($"ProcessArchitecture: {RuntimeInformation.ProcessArchitecture}");
    Console.WriteLine($"Framework          : {RuntimeInformation.FrameworkDescription}");
    Console.WriteLine($"Runtime            : {Environment.Version}");
    Console.WriteLine($"ProcessorCount     : {Environment.ProcessorCount}");
    Console.WriteLine($"LittleEndian       : {BitConverter.IsLittleEndian}");
    Console.WriteLine($"VectorAccelerated  : {System.Numerics.Vector.IsHardwareAccelerated}");
    Console.WriteLine($"Avx2               : {Avx2.IsSupported}");
    Console.WriteLine($"Avx512F            : {Avx512F.IsSupported}");
    Console.WriteLine($"AdvSimd            : {AdvSimd.IsSupported}");
    Console.WriteLine($"AdvSimdArm64       : {AdvSimd.Arm64.IsSupported}");
    Console.WriteLine($"GitCommit          : {Environment.GetEnvironmentVariable("GIT_COMMIT") ?? "unknown"}");

    return 0;
}

namespace Imaging.Certification
{
    internal static class CommandArgs
    {
        public static String Get(String[] args, String name, String fallback = null)
        {
            for (var i = 0; i < args.Length - 1; i++)
            {
                if (args[i].Equals(name, StringComparison.OrdinalIgnoreCase)) return args[i + 1];
            }

            return fallback;
        }

        public static Boolean Has(String[] args, String name) => args.Any(e => e.Equals(name, StringComparison.OrdinalIgnoreCase));
    }
}
