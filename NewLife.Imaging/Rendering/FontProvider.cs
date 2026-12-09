using NewLife.Imaging.Fonts;

namespace NewLife.Imaging.Rendering;

/// <summary>字体集合提供器，按字体目录与文本覆盖度挑选 TrueType 字体</summary>
/// <remarks>
/// 渲染引擎只识别字体文件，不查询系统字体族名。本类负责扫描字体目录、缓存已加载字体，
/// 并按文本的书写系统与字符覆盖度挑选合适的字体，供渲染与文档管线复用。
/// <para>扫描顺序：构造参数指定的目录 → 系统字体目录（Windows Fonts、Linux /usr/share/fonts、macOS 字体目录）。</para>
/// <para>实例可跨线程共享；字体文件只在首次访问时加载，之后走缓存。</para>
/// </remarks>
/// <example>
/// <code>
/// var provider = new FontProvider(@"D:\App\fonts");
/// var font = provider.GetFont(null, 18, "Hello 你好");
/// var fonts = provider.GetFonts("Microsoft YaHei", 18, "中文段落");
/// </code>
/// </example>
public sealed class FontProvider
{
    #region 属性
    private readonly String[] _directories;
    private readonly Object _lock = new();
    private readonly List<TrueTypeFont> _fonts = [];
    private readonly Dictionary<String, TrueTypeFont> _byName = new(StringComparer.OrdinalIgnoreCase);
    private Boolean _scanned;

    /// <summary>是否同时扫描系统字体目录</summary>
    public Boolean IncludeSystemFonts { get; } = true;

    /// <summary>是否扫描到可用的 TrueType 字体</summary>
    public Boolean HasFonts
    {
        get
        {
            EnsureScanned();
            lock (_lock) return _fonts.Count > 0;
        }
    }

    /// <summary>已加载的字体快照</summary>
    public IReadOnlyList<TrueTypeFont> Fonts
    {
        get
        {
            EnsureScanned();
            lock (_lock) return [.. _fonts];
        }
    }
    #endregion

    #region 构造
    /// <summary>创建字体提供器</summary>
    /// <param name="fontDirectories">优先扫描的字体目录，为空时只扫描系统字体目录</param>
    public FontProvider(params String[] fontDirectories) => _directories = fontDirectories ?? [];

    /// <summary>
    /// 构造字体提供器
    /// </summary>
    /// <param name="fontDirectories">优先扫描的字体目录</param>
    /// <param name="includeSystemFonts">是否同时扫描系统字体目录，默认 true</param>
    public FontProvider(IEnumerable<String> fontDirectories, Boolean includeSystemFonts)
    {
        _directories = fontDirectories?.ToArray() ?? [];
        IncludeSystemFonts = includeSystemFonts;
    }

    /// <summary>创建字体提供器，同时扫描应用目录下的 fonts 与系统字体目录</summary>
    /// <returns>字体提供器</returns>
    public static FontProvider CreateDefault()
    {
        var dirs = new List<String>();
        try
        {
            var baseDir = AppDomain.CurrentDomain.BaseDirectory;
            if (!baseDir.IsNullOrEmpty())
            {
                dirs.Add(Path.Combine(baseDir, "fonts"));
                dirs.Add(Path.Combine(baseDir, "Fonts"));
            }
        }
        catch
        {
            // AppContext 不可用时只扫描系统目录
        }

        return new FontProvider([.. dirs]);
    }
    #endregion

    #region 查找
    /// <summary>按字体族名查找 TrueType 字体，未找到返回 null</summary>
    /// <param name="familyName">字体族名（忽略大小写，兼容 "Helvetica-Bold" 这类带样式后缀的名称）</param>
    /// <returns>字体实例或 null</returns>
    public TrueTypeFont FindFont(String familyName)
    {
        if (familyName.IsNullOrEmpty()) return null;

        EnsureScanned();
        lock (_lock)
        {
            if (_byName.TryGetValue(familyName, out var cached)) return cached;

            var font = MatchByName(familyName);
            _byName[familyName] = font;
            return font;
        }
    }

    /// <summary>取得可绘制指定文本的字体集合，首个字体为默认字体</summary>
    /// <param name="familyName">首选字体族名，可为 null</param>
    /// <param name="size">字号（像素）</param>
    /// <param name="text">待绘制文本，用于挑选覆盖其字符的字体</param>
    /// <returns>字体集合；无可用字体时返回 null</returns>
    public RenderFontCollection GetFonts(String familyName, Single size, String text)
    {
        if (size <= 0) return null;

        EnsureScanned();

        var list = new List<RenderFont>();
        var preferred = FindFont(familyName);
        if (preferred != null && !Contains(list, preferred))
        {
            var font = CreateFont(preferred, size);
            if (font != null) list.Add(font);
        }

        List<TrueTypeFont> snapshot;
        lock (_lock) snapshot = [.. _fonts];

        foreach (var item in snapshot)
        {
            if (!item.HasOutlines || Contains(list, item)) continue;
            if (list.Count > 0 && !IsWellCovered(item, text)) continue;

            var font = CreateFont(item, size);
            if (font != null) list.Add(font);
        }

        return list.Count > 0 ? new RenderFontCollection([.. list]) : null;
    }

    /// <summary>按文本挑选单个渲染字体</summary>
    /// <param name="familyName">首选字体族名，可为 null</param>
    /// <param name="size">字号（像素）</param>
    /// <param name="text">待绘制文本，用于挑选完整覆盖的字体，可为 null</param>
    /// <returns>渲染字体或 null</returns>
    /// <remarks>
    /// 指定族名且完整覆盖文本时直接使用；否则按书写系统候选族（西文 Arial、中文雅黑/宋体）挑选，
    /// 再退化为「覆盖字符数最多」的字体，最后才回落到指定族名。
    /// </remarks>
    public RenderFont GetFont(String familyName, Single size, String text = null)
    {
        if (size <= 0) return null;

        EnsureScanned();

        if (!familyName.IsNullOrEmpty())
        {
            var specified = CreateFont(FindFont(familyName), size);
            if (specified != null && IsWellCovered(specified.Font, text)) return specified;
        }

        var covering = FindCoveringFont(text, size);
        if (covering != null) return covering;

        return familyName.IsNullOrEmpty() ? null : CreateFont(FindFont(familyName), size);
    }

    /// <summary>查找完整覆盖指定文本的字体</summary>
    /// <param name="text">待绘制文本</param>
    /// <param name="size">字号（像素）</param>
    /// <returns>覆盖全部字符的渲染字体，未找到返回 null</returns>
    public RenderFont FindCoveringFont(String text, Single size)
    {
        if (String.IsNullOrEmpty(text) || size <= 0) return null;

        EnsureScanned();

        // 根据文本的书写系统给出候选族优先级，例如西文优先 Arial，中文优先雅黑/宋体
        foreach (var family in GetPreferredFamilies(text))
        {
            var ttf = FindFont(family);
            if (ttf == null) continue;

            var font = CreateFont(ttf, size);
            if (font != null && IsWellCovered(ttf, text)) return font;
        }

        List<TrueTypeFont> snapshot;
        lock (_lock) snapshot = [.. _fonts];

        // 全量扫描：优先完整覆盖，其次取覆盖字符数最多的字体
        TrueTypeFont best = null;
        var bestScore = -1;
        foreach (var item in snapshot)
        {
            if (!item.HasOutlines) continue;

            var covered = IsWellCovered(item, text);
            var score = covered ? 1000 + text.Length : CoverageScore(item, text);
            if (score <= bestScore) continue;

            bestScore = score;
            best = item;
        }

        return best == null ? null : CreateFont(best, size);
    }
    #endregion

    #region 辅助
    /// <summary>按书写系统给出候选字体族，描述性名称优先</summary>
    /// <param name="text">待绘制文本</param>
    /// <returns>候选族名</returns>
    public static String[] GetPreferredFamilies(String text)
    {
        var hasCjk = false;
        var hasLatin = false;
        foreach (var ch in text)
        {
            if (ch < 128) hasLatin = true;
            else if ((ch >= '\u4e00' && ch <= '\u9fff') || (ch >= '\u3000' && ch <= '\u303f') || (ch >= '\uff00' && ch <= '\uffef')) hasCjk = true;
        }

        if (hasCjk && !hasLatin) return ["Microsoft YaHei", "SimSun", "SimHei", "Noto Sans CJK SC", "Source Han Sans SC", "WenQuanYi Micro Hei"];
        if (hasLatin && !hasCjk) return ["Arial", "Helvetica", "Liberation Sans", "DejaVu Sans", "Verdana", "Segoe UI"];
        if (hasCjk) return ["Microsoft YaHei", "SimSun", "Arial", "Noto Sans CJK SC", "DejaVu Sans"];

        return ["Arial", "Helvetica", "Liberation Sans", "DejaVu Sans"];
    }

    /// <summary>统计字体对文本的字符覆盖数量</summary>
    private static Int32 CoverageScore(TrueTypeFont font, String text)
    {
        var score = 0;
        foreach (var ch in text)
        {
            if (ch is '\r' or '\n' or '\t' or ' ') continue;
            if (font.GetGlyphIndex(ch) > 0) score++;
        }

        return score;
    }

    /// <summary>判断字体是否完整覆盖文本（空格、制表符不参与判断）</summary>
    private static Boolean IsWellCovered(TrueTypeFont font, String text)
    {
        if (String.IsNullOrEmpty(text)) return true;

        foreach (var ch in text)
        {
            if (ch is '\r' or '\n' or '\t' or ' ') continue;
            if (font.GetGlyphIndex(ch) <= 0) return false;
        }

        return true;
    }

    private static RenderFont CreateFont(TrueTypeFont font, Single size)
    {
        if (font == null || !font.HasOutlines) return null;

        try
        {
            return new RenderFont(font, size);
        }
        catch (NotSupportedException)
        {
            // CFF/OTF 轮廓不支持，跳过
            return null;
        }
    }

    private static Boolean Contains(List<RenderFont> list, TrueTypeFont font)
    {
        foreach (var item in list)
            if (ReferenceEquals(item.Font, font)) return true;

        return false;
    }

    private TrueTypeFont MatchByName(String familyName)
    {
        foreach (var font in _fonts)
        {
            if (font.HasOutlines && String.Equals(font.FamilyName, familyName, StringComparison.OrdinalIgnoreCase)) return font;
        }

        // 族名可能带样式后缀（如 "Helvetica-Bold"），去掉后重试
        var index = familyName.LastIndexOf('-');
        if (index <= 0) return null;

        var shortName = familyName[..index];
        foreach (var font in _fonts)
        {
            if (font.HasOutlines && String.Equals(font.FamilyName, shortName, StringComparison.OrdinalIgnoreCase)) return font;
        }

        return null;
    }

    private void EnsureScanned()
    {
        if (_scanned) return;

        lock (_lock)
        {
            if (_scanned) return;
            _scanned = true;

            foreach (var dir in EnumerateDirectories())
            {
                try
                {
                    if (!Directory.Exists(dir)) continue;

                    foreach (var file in Directory.GetFiles(dir, "*.ttf"))
                    {
                        try
                        {
                            var font = TrueTypeFont.LoadFromFile(file);
                            if (font.HasOutlines) _fonts.Add(font);
                        }
                        catch
                        {
                            // 单个字体损坏不影响其它字体扫描
                        }
                    }
                }
                catch
                {
                    // 目录不可访问时跳过
                }
            }
        }
    }

    private IEnumerable<String> EnumerateDirectories()
    {
        foreach (var dir in _directories)
            if (!dir.IsNullOrEmpty()) yield return dir;

        if (!IncludeSystemFonts) yield break;

        var windir = Environment.GetEnvironmentVariable("WINDIR");
        if (!windir.IsNullOrEmpty()) yield return Path.Combine(windir, "Fonts");

        yield return "/usr/share/fonts";
        yield return "/System/Library/Fonts";
        yield return "/Library/Fonts";
    }
    #endregion
}
