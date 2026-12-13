using System.Reflection;
namespace NewLife.Imaging.Rendering;

/// <summary>渲染内核边界核查（GRAPH-1）</summary>
/// <remarks>
/// 渲染内核（<c>Rendering</c>/<c>Drawing</c>/<c>Fonts</c>/<c>Composition</c>）只负责像素、光栅与绘制指令：
/// 不引用界面层类型（窗口、输入、控件），也不直接解析文件格式容器。
/// 这里用源码扫描把这条约束固化下来，避免后续改动无意间越过边界。扫描只针对本仓库源码，
/// 发布后的程序集不依赖这些文件，因此对运行时与 AOT 没有任何影响。
/// </remarks>
public static class RenderKernelBoundary
{
    #region 常量
    private static readonly String[] _kernelFolders = ["Rendering", "Drawing", "Fonts", "Composition"];

    /// <summary>禁止出现在内核中的界面层命名空间</summary>
    private static readonly String[] _forbiddenNamespaces =
    [
        "NewLife.Imaging.UI",
        "NewLife.UI.",
        "System.Windows.",
        "Microsoft.UI.",
        "System.Windows.Forms",
        "Avalonia.",
        "WinRT.",
    ];

    #endregion

    #region 方法
    /// <summary>扫描内核目录，返回违反边界的源码位置</summary>
    /// <param name="sourceRoot">包含 <c>NewLife.Imaging</c> 项目的源码根目录；为 null 时从当前程序集位置向上查找</param>
    /// <returns>违规项列表；为空表示边界完整</returns>
    public static IReadOnlyList<String> Scan(String sourceRoot = null)
    {
        var root = FindProjectRoot(sourceRoot);
        var violations = new List<String>();
        if (root == null) return violations;

        var project = Path.Combine(root, "NewLife.Imaging");
        foreach (var folder in _kernelFolders)
        {
            var path = Path.Combine(project, folder);
            if (!Directory.Exists(path)) continue;

            foreach (var file in Directory.GetFiles(path, "*.cs", SearchOption.AllDirectories))
            {
                // 跳过自动生成文件与自身
                if (file.EndsWith(".g.cs") || Path.GetFileName(file) == nameof(RenderKernelBoundary) + ".cs") continue;

                var lines = File.ReadAllLines(file);
                for (var i = 0; i < lines.Length; i++)
                {
                    var line = lines[i];
                    // 注释行里的举例与说明不算违规
                    var trimmed = line.TrimStart();
                    if (trimmed.StartsWith("//") || trimmed.StartsWith("/*") || trimmed.StartsWith("*")) continue;

                    foreach (var ns in _forbiddenNamespaces)
                    {
                        if (line.Contains("using " + ns) || line.Contains("using\t" + ns))
                            violations.Add($"{Rel(root, file)}:{i + 1} 引用了界面层命名空间 {ns}");
                    }
                }
            }
        }

        return violations;
    }

    /// <summary>定位源码根目录</summary>
    /// <param name="sourceRoot">显式指定的源码根目录；为 null 时从当前程序集位置向上查找</param>
    /// <returns>包含 <c>NewLife.Imaging</c> 子目录的根目录；找不到时返回 null</returns>
    public static String FindProjectRoot(String sourceRoot = null)
    {
        if (!String.IsNullOrEmpty(sourceRoot))
            return Directory.Exists(Path.Combine(sourceRoot, "NewLife.Imaging")) ? Path.GetFullPath(sourceRoot) : null;

        var slnx = "NewLife.Imaging.slnx";
        var directory = Path.GetDirectoryName(new Uri(typeof(RenderKernelBoundary).GetTypeInfo().Assembly.CodeBase).LocalPath);
        for (var i = 0; i < 8 && !String.IsNullOrEmpty(directory); i++)
        {
            if (Directory.Exists(Path.Combine(directory, "NewLife.Imaging")) && File.Exists(Path.Combine(directory, slnx)))
                return directory;

            directory = Path.GetDirectoryName(directory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        }

        return null;
    }

    private static String Rel(String root, String file)
    {
        var prefix = root.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;

        return file.StartsWith(prefix) ? file.Substring(prefix.Length) : file;
    }
    #endregion
}
