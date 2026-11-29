using System.Globalization;
using Xunit.Runners;

// 无 SDK 设备上的 xUnit 执行器：直接加载测试程序集，用 xunit.runner.utility 发现并运行全部用例。
// 主要服务于 linux-arm（.NET 不提供 32 位 ARM SDK）等只能部署 IL 的目标。

var assemblyPath = args.Length > 0 ? Path.GetFullPath(args[0]) : Path.Combine(AppContext.BaseDirectory, "XUnitTest.dll");
if (!File.Exists(assemblyPath))
{
    Console.Error.WriteLine($"测试程序集不存在：{assemblyPath}");
    return 3;
}

var timeoutMinutes = 60;
var maxParallelThreads = 0;
String? filter = null;
for (var i = 1; i < args.Length; i++)
{
    switch (args[i])
    {
        case "--timeout" when i + 1 < args.Length:
            if (Int32.TryParse(args[++i], NumberStyles.Integer, CultureInfo.InvariantCulture, out var minutes) && minutes > 0) timeoutMinutes = minutes;
            break;
        case "--max-parallel" when i + 1 < args.Length:
            if (Int32.TryParse(args[++i], NumberStyles.Integer, CultureInfo.InvariantCulture, out var threads) && threads > 0) maxParallelThreads = threads;
            break;
        case "--filter" when i + 1 < args.Length:
            filter = args[++i];
            break;
    }
}

Console.WriteLine($"程序集：{assemblyPath}");
Console.WriteLine($"运行时：{Environment.Version} / {System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture} / {System.Runtime.InteropServices.RuntimeInformation.OSDescription}");
Console.WriteLine($"超时：{timeoutMinutes} 分钟；并行线程：{(maxParallelThreads == 0 ? "默认" : maxParallelThreads.ToString(CultureInfo.InvariantCulture))}");

using var finished = new ManualResetEventSlim(false);
var failed = 0;
var passed = 0;
var skipped = 0;
var runFailed = false;

var runner = AssemblyRunner.WithoutAppDomain(assemblyPath);
if (!String.IsNullOrWhiteSpace(filter)) runner.TestCaseFilter = testCase => testCase.DisplayName.Contains(filter, StringComparison.OrdinalIgnoreCase);

runner.OnDiscoveryComplete = info =>
{
    Console.WriteLine($"发现：{info.TestCasesDiscovered} 项，待运行 {info.TestCasesToRun} 项");
};

runner.OnTestPassed = info => Interlocked.Increment(ref passed);

runner.OnTestFailed = info =>
{
    Interlocked.Increment(ref failed);
    Console.WriteLine($"[失败] {info.TestDisplayName}");
    Console.WriteLine($"       {info.ExceptionMessage}");
    if (!String.IsNullOrWhiteSpace(info.ExceptionStackTrace)) Console.WriteLine(info.ExceptionStackTrace);
};

runner.OnTestSkipped = info =>
{
    Interlocked.Increment(ref skipped);
    Console.WriteLine($"[跳过] {info.TestDisplayName}：{info.SkipReason}");
};

runner.OnErrorMessage = info =>
{
    runFailed = true;
    Console.Error.WriteLine($"[错误] {info.MesssageType}：{info.ExceptionMessage}");
};

runner.OnExecutionComplete = info =>
{
    if (info.TestsFailed > 0) runFailed = true;
    Console.WriteLine($"完成：共 {info.TotalTests} 项，通过 {info.TotalTests - info.TestsFailed - info.TestsSkipped}，失败 {info.TestsFailed}，跳过 {info.TestsSkipped}，耗时 {info.ExecutionTime:0.00}s");
    finished.Set();
};

var options = new AssemblyRunnerStartOptions
{
    MaxParallelThreads = maxParallelThreads,
    Parallel = maxParallelThreads != 1,
    PreEnumerateTheories = true,
};

runner.Start(options);
if (!finished.Wait(TimeSpan.FromMinutes(timeoutMinutes)))
{
    Console.Error.WriteLine($"测试超时（{timeoutMinutes} 分钟），正在取消；已通过 {passed}，失败 {failed}，跳过 {skipped}");
    runner.Cancel();
    return 2;
}

// ExecutionComplete 回调触发时 runner 仍处于收尾状态，立即 Dispose 会抛“not idle”；
// 进程马上退出，交给运行时回收即可。

return failed == 0 && !runFailed ? 0 : 1;
