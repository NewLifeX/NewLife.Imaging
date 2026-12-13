using System.ComponentModel;
using NewLife.Imaging.Rendering;
using Xunit;

namespace XUnitTest;

/// <summary>渲染内核边界核查测试（GRAPH-1）</summary>
/// <remarks>
/// 内核目录（Rendering/Drawing/Fonts/Composition）不引用界面层命名空间、不直接解析文件格式。
/// 扫描依赖本仓库源码，在仓库中运行；程序集独立安装时无源码可扫，返回空结果视为通过。
/// </remarks>
public class RenderKernelBoundaryTests
{
    [Fact]
    [DisplayName("渲染内核不引用界面层，也不直接解析文件格式")]
    public void KernelDoesNotCrossUiOrCodecBoundary()
    {
        var root = RenderKernelBoundary.FindProjectRoot();
        if (root == null) return;

        var violations = RenderKernelBoundary.Scan(root);

        Assert.True(violations.Count == 0, String.Join(Environment.NewLine, violations));
    }

    [Fact]
    [DisplayName("边界扫描能识别违规的源码目录")]
    public void ScanDetectsViolations()
    {
        var temp = Path.Combine(Path.GetTempPath(), "RenderKernelBoundary-" + Guid.NewGuid().ToString("N"));
        try
        {
            var folder = Path.Combine(temp, "NewLife.Imaging", "Rendering");
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(temp, "NewLife.Imaging.slnx"), "<Solution />");
            File.WriteAllText(Path.Combine(folder, "BadRenderer.cs"),
                "using NewLife.Imaging.UI;\n\nnamespace Sample;\n\npublic class BadRenderer\n{\n    // 这个类直接引用界面层\n}\n");

            var violations = RenderKernelBoundary.Scan(temp);

            Assert.Single(violations);
            Assert.Contains("NewLife.Imaging.UI", violations[0]);
        }
        finally
        {
            if (Directory.Exists(temp)) Directory.Delete(temp, true);
        }
    }

    [Fact]
    [DisplayName("指定非项目根目录时扫描返回空而不误报")]
    public void ScanIgnoresMissingProject()
    {
        Assert.Null(RenderKernelBoundary.FindProjectRoot(Path.GetTempPath()));

        var temp = Path.Combine(Path.GetTempPath(), "RenderKernelBoundary-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(temp);
        try
        {
            Assert.Empty(RenderKernelBoundary.Scan(temp));
        }
        finally
        {
            if (Directory.Exists(temp)) Directory.Delete(temp, true);
        }
    }
}
