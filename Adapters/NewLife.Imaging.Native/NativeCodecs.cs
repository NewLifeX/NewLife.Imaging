using NewLife.Imaging.Codecs;

namespace NewLife.Imaging.Native;

/// <summary>原生编解码方向</summary>
public enum NativeCodecDirection
{
    /// <summary>解码</summary>
    Decode,

    /// <summary>编码</summary>
    Encode,
}

/// <summary>原生编解码器状态</summary>
public sealed class NativeCodecStatus
{
    /// <summary>实现名称</summary>
    public String Name { get; init; }

    /// <summary>格式名称，例如 JPEG</summary>
    public String Format { get; init; }

    /// <summary>方向</summary>
    public NativeCodecDirection Direction { get; init; }

    /// <summary>依赖的原生库，例如 libturbojpeg</summary>
    public String Library { get; init; }

    /// <summary>原生库版本；不可用时为空串</summary>
    public String Version { get; init; }

    /// <summary>原生库是否可用</summary>
    public Boolean IsAvailable { get; init; }

    /// <summary>不可用原因；可用时为空串</summary>
    public String UnavailableReason { get; init; }

    /// <summary>注册优先级；未注册时为 0</summary>
    public Int32 Priority { get; init; }

    /// <summary>实现来源</summary>
    public String Source => "Native";
}

/// <summary>原生注册选项</summary>
public sealed class NativeRegisterOptions
{
    /// <summary>是否让原生实现优先于主包托管/系统实现；默认 false，同优先级时托管优先</summary>
    public Boolean PreferNative { get; set; }

    /// <summary>按格式和方向覆盖优先级，键名为 <c>jpeg.decode</c>、<c>png.encode</c> 等</summary>
    public IReadOnlyDictionary<String, Int32> Priorities { get; set; }

    /// <summary>跳过的格式或格式.方向，例如 <c>tiff</c> 或 <c>tiff.encode</c></summary>
    public IReadOnlyCollection<String> Exclude { get; set; }
}

/// <summary>第三方原生编解码器注册入口</summary>
/// <remarks>
/// 安装本包后调用 <see cref="RegisterNative"/> 才会注册原生实现；默认与主包实现同优先级，同分时托管优先。
/// 需要原生优先时传 <see cref="NativeRegisterOptions.PreferNative"/> = true 或按格式指定优先级。
/// 缺库、版本不满足或平台不支持时跳过对应实现，不影响主包默认线。
/// </remarks>
public static class NativeCodecs
{
    private static readonly Object _lock = new();
    private static readonly Dictionary<String, Int32> _priorities = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>注册当前可用的原生编解码器到默认注册表</summary>
    /// <param name="options">注册选项；为空时使用默认策略</param>
    /// <returns>至少注册成功一个实现时返回 true</returns>
    public static Boolean RegisterNative(NativeRegisterOptions options = null) => RegisterNative(ImageCodecs.Default, options);

    /// <summary>注册当前可用的原生编解码器到指定注册表</summary>
    /// <param name="registry">目标注册表</param>
    /// <param name="options">注册选项；为空时使用默认策略</param>
    /// <returns>至少注册成功一个实现时返回 true</returns>
    public static Boolean RegisterNative(ImageCodecRegistry registry, NativeRegisterOptions options = null)
    {
        if (registry == null) throw new ArgumentNullException(nameof(registry));

        options ??= new NativeRegisterOptions();
        var registered = false;

        foreach (var entry in Entries())
        {
            if (!entry.IsAvailable) continue;
            if (IsExcluded(options, entry.Format, entry.Direction)) continue;

            var priority = GetPriority(options, entry.Format, entry.Direction);

            // 始终按类型替换，保证重复调用幂等；托管实现不受影响
            const Boolean replace = true;
            if (entry.Direction == NativeCodecDirection.Decode)
                registry.RegisterDecoder(entry.Decoder, priority, replace);
            else
                registry.RegisterEncoder(entry.Encoder, priority, replace);

            lock (_lock) _priorities[Key(entry.Format, entry.Direction)] = priority;
            registered = true;
        }

        return registered;
    }

    /// <summary>获取全部原生编解码器状态</summary>
    /// <returns>按格式与方向排列的状态列表</returns>
    public static IReadOnlyList<NativeCodecStatus> GetStatus()
    {
        var list = new List<NativeCodecStatus>();
        foreach (var entry in Entries())
        {
            var priority = 0;
            lock (_lock) _priorities.TryGetValue(Key(entry.Format, entry.Direction), out priority);

            list.Add(new NativeCodecStatus
            {
                Name = entry.Name,
                Format = entry.Format,
                Direction = entry.Direction,
                Library = entry.Library,
                Version = entry.Version,
                IsAvailable = entry.IsAvailable,
                UnavailableReason = entry.Reason,
                Priority = priority,
            });
        }

        return list;
    }

    private static Boolean IsExcluded(NativeRegisterOptions options, String format, NativeCodecDirection direction)
    {
        if (options.Exclude == null || options.Exclude.Count == 0) return false;

        var key = Key(format, direction);
        foreach (var item in options.Exclude)
        {
            if (String.Equals(item, format, StringComparison.OrdinalIgnoreCase) ||
                String.Equals(item, key, StringComparison.OrdinalIgnoreCase))
                return true;
        }

        return false;
    }

    private static Int32 GetPriority(NativeRegisterOptions options, String format, NativeCodecDirection direction)
    {
        var key = Key(format, direction);
        if (options.Priorities != null && options.Priorities.TryGetValue(key, out var priority)) return priority;

        return options.PreferNative ? 10 : 0;
    }

    private static String Key(String format, NativeCodecDirection direction) =>
        $"{format}.{(direction == NativeCodecDirection.Decode ? "decode" : "encode")}".ToLowerInvariant();

    private static IEnumerable<Entry> Entries()
    {
        yield return Entry.CreateDecoder("libjpeg-turbo", "JPEG", "libturbojpeg",
            TurboJpegDecoder.IsAvailable, TurboJpegDecoder.LibraryVersion, TurboJpegDecoder.UnavailableReason,
            () => new TurboJpegDecoder());
        yield return Entry.CreateEncoder("libjpeg-turbo", "JPEG", "libturbojpeg",
            TurboJpegEncoder.IsAvailable, TurboJpegEncoder.LibraryVersion, TurboJpegEncoder.UnavailableReason,
            () => new TurboJpegEncoder());

        yield return Entry.CreateDecoder("libpng", "PNG", "libpng",
            LibPngDecoder.IsAvailable, LibPngDecoder.LibraryVersion, LibPngDecoder.UnavailableReason,
            () => new LibPngDecoder());
        yield return Entry.CreateEncoder("libpng", "PNG", "libpng",
            LibPngEncoder.IsAvailable, LibPngEncoder.LibraryVersion, LibPngEncoder.UnavailableReason,
            () => new LibPngEncoder());

        yield return Entry.CreateDecoder("libwebp", "WebP", "libwebp",
            LibWebPDecoder.IsAvailable, LibWebPDecoder.LibraryVersion, LibWebPDecoder.UnavailableReason,
            () => new LibWebPDecoder());
        yield return Entry.CreateEncoder("libwebp", "WebP", "libwebp",
            LibWebPEncoder.IsAvailable, LibWebPEncoder.LibraryVersion, LibWebPEncoder.UnavailableReason,
            () => new LibWebPEncoder());

        yield return Entry.CreateDecoder("libtiff", "TIFF", "libtiff",
            LibTiffDecoder.IsAvailable, LibTiffDecoder.LibraryVersion, LibTiffDecoder.UnavailableReason,
            () => new LibTiffDecoder());
        yield return Entry.CreateEncoder("libtiff", "TIFF", "libtiff",
            LibTiffEncoder.IsAvailable, LibTiffEncoder.LibraryVersion, LibTiffEncoder.UnavailableReason,
            () => new LibTiffEncoder());
    }

    private sealed class Entry
    {
        public String Name { get; init; }
        public String Format { get; init; }
        public NativeCodecDirection Direction { get; init; }
        public String Library { get; init; }
        public String Version { get; init; }
        public Boolean IsAvailable { get; init; }
        public String Reason { get; init; }
        public ImageDecoder Decoder { get; init; }
        public ImageEncoder Encoder { get; init; }

        public static Entry CreateDecoder(String name, String format, String library, Boolean available, String version, String reason, Func<ImageDecoder> factory) => new()
        {
            Name = name,
            Format = format,
            Direction = NativeCodecDirection.Decode,
            Library = library,
            Version = version,
            IsAvailable = available,
            Reason = reason,
            Decoder = available ? factory() : null,
        };

        public static Entry CreateEncoder(String name, String format, String library, Boolean available, String version, String reason, Func<ImageEncoder> factory) => new()
        {
            Name = name,
            Format = format,
            Direction = NativeCodecDirection.Encode,
            Library = library,
            Version = version,
            IsAvailable = available,
            Reason = reason,
            Encoder = available ? factory() : null,
        };
    }
}
