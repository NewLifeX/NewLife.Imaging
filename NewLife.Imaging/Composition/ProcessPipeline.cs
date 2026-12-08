using NewLife.Imaging.Drawing;
using NewLife.Imaging.Processing;

namespace NewLife.Imaging.Composition;

/// <summary>管线步骤，描述一次算子调用</summary>
/// <remarks>步骤只保存参数，不持有图片；执行器按顺序把当前帧交给每个步骤。</remarks>
public sealed class ProcessStep
{
    #region 属性
    /// <summary>算子名称，与文本 DSL 中的指令名一致</summary>
    public String Op { get; set; }

    /// <summary>参数键值对，按算子需要读取</summary>
    public Dictionary<String, String> Arguments { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>未命名参数的原始文本</summary>
    public String Raw { get; set; }
    #endregion

    #region 方法
    /// <summary>取字符串参数，不存在时返回默认值</summary>
    /// <param name="name">参数名</param>
    /// <param name="defaultValue">默认值</param>
    /// <returns>参数值</returns>
    public String Get(String name, String defaultValue = null) =>
        Arguments.TryGetValue(name, out var value) ? value : defaultValue;

    /// <summary>取整数参数</summary>
    /// <param name="name">参数名</param>
    /// <param name="defaultValue">默认值</param>
    /// <returns>参数值</returns>
    public Int32 GetInt32(String name, Int32 defaultValue = 0) =>
        Arguments.TryGetValue(name, out var value) && Int32.TryParse(value, out var result) ? result : defaultValue;

    /// <summary>取浮点参数</summary>
    /// <param name="name">参数名</param>
    /// <param name="defaultValue">默认值</param>
    /// <returns>参数值</returns>
    public Single GetSingle(String name, Single defaultValue = 0) =>
        Arguments.TryGetValue(name, out var value) && Single.TryParse(value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var result) ? result : defaultValue;

    /// <summary>取布尔参数</summary>
    /// <param name="name">参数名</param>
    /// <param name="defaultValue">默认值</param>
    /// <returns>参数值</returns>
    public Boolean GetBoolean(String name, Boolean defaultValue = false) =>
        Arguments.TryGetValue(name, out var value) && Boolean.TryParse(value, out var result) ? result : defaultValue;

    /// <summary>还原为文本形式，便于日志与持久化</summary>
    /// <returns>指令文本</returns>
    public override String ToString()
    {
        if (Arguments.Count == 0) return Raw ?? Op;

        var parts = new List<String>();
        foreach (var pair in Arguments)
            parts.Add($"{pair.Key}={pair.Value}");

        return $"{Op}?{String.Join("&", parts)}";
    }
    #endregion
}

/// <summary>处理管线，把缩放、裁剪、滤镜等算子串成可序列化的一步一步执行</summary>
/// <remarks>
/// 文本 DSL 与强类型 builder 产出同一份步骤列表，执行器逐级把上一步结果传给下一步；
/// 步骤内部全部复用 <see cref="ImageProcessor"/>，不另写算子。
/// <para>文本格式：步骤之间用 <c>|</c> 分隔，参数用 <c>&amp;</c> 分隔，未命名参数写在指令后（如 <c>resize:800x600</c>）。</para>
/// <para>支持的指令：resize / crop / rotate / flip / grayscale / binarize / blur / gaussian / sharpen / adjust / gamma / saturation / quantize / thumbnail / flatten / format。</para>
/// </remarks>
/// <example>
/// <code>
/// var pipeline = ProcessPipeline.Parse("resize:800x600|grayscale|sharpen|quantize:64");
/// var output = pipeline.Execute(input);
/// </code>
/// </example>
public sealed class ProcessPipeline
{
    #region 属性
    private readonly List<ProcessStep> _steps = [];

    /// <summary>步骤列表</summary>
    public IReadOnlyList<ProcessStep> Steps => _steps;
    #endregion

    #region 构建
    /// <summary>追加一个算子调用</summary>
    /// <param name="op">算子名称</param>
    /// <param name="arguments">参数键值对</param>
    /// <returns>管线本身，便于链式调用</returns>
    public ProcessPipeline Add(String op, params (String Key, String Value)[] arguments)
    {
        if (op == null) throw new ArgumentNullException(nameof(op));

        var step = new ProcessStep { Op = op };
        foreach (var (key, value) in arguments ?? []) step.Arguments[key] = value;
        _steps.Add(step);

        return this;
    }

    /// <summary>缩放</summary>
    /// <param name="width">目标宽度</param>
    /// <param name="height">目标高度</param>
    /// <param name="mode">采样模式</param>
    /// <returns>管线本身</returns>
    public ProcessPipeline Resize(Int32 width, Int32 height, ImageResizeMode mode = ImageResizeMode.Bilinear) =>
        Add("resize", ("width", width.ToString()), ("height", height.ToString()), ("mode", mode.ToString()));

    /// <summary>裁剪</summary>
    /// <param name="x">左上角 X</param>
    /// <param name="y">左上角 Y</param>
    /// <param name="width">宽度</param>
    /// <param name="height">高度</param>
    /// <returns>管线本身</returns>
    public ProcessPipeline Crop(Int32 x, Int32 y, Int32 width, Int32 height) =>
        Add("crop", ("x", x.ToString()), ("y", y.ToString()), ("width", width.ToString()), ("height", height.ToString()));

    /// <summary>按角度旋转</summary>
    /// <param name="degrees">角度</param>
    /// <returns>管线本身</returns>
    public ProcessPipeline Rotate(Int32 degrees) => Add("rotate", ("degrees", degrees.ToString()));

    /// <summary>翻转</summary>
    /// <param name="horizontal">是否水平翻转</param>
    /// <param name="vertical">是否垂直翻转</param>
    /// <returns>管线本身</returns>
    public ProcessPipeline Flip(Boolean horizontal, Boolean vertical) =>
        Add("flip", ("horizontal", horizontal.ToString()), ("vertical", vertical.ToString()));

    /// <summary>灰度化</summary>
    /// <returns>管线本身</returns>
    public ProcessPipeline Grayscale() => Add("grayscale");

    /// <summary>二值化</summary>
    /// <param name="threshold">阈值；小于 0 时使用 Otsu 自动阈值</param>
    /// <returns>管线本身</returns>
    public ProcessPipeline Binarize(Int32 threshold = -1) => Add("binarize", ("threshold", threshold.ToString()));

    /// <summary>高斯模糊</summary>
    /// <param name="sigma">标准差</param>
    /// <returns>管线本身</returns>
    public ProcessPipeline GaussianBlur(Double sigma) => Add("gaussian", ("sigma", sigma.ToString(System.Globalization.CultureInfo.InvariantCulture)));

    /// <summary>锐化</summary>
    /// <returns>管线本身</returns>
    public ProcessPipeline Sharpen() => Add("sharpen");

    /// <summary>亮度与对比度</summary>
    /// <param name="brightness">亮度增量</param>
    /// <param name="contrast">对比度比例</param>
    /// <returns>管线本身</returns>
    public ProcessPipeline Adjust(Double brightness, Double contrast) =>
        Add("adjust", ("brightness", brightness.ToString(System.Globalization.CultureInfo.InvariantCulture)), ("contrast", contrast.ToString(System.Globalization.CultureInfo.InvariantCulture)));

    /// <summary>伽马校正</summary>
    /// <param name="gamma">伽马值</param>
    /// <returns>管线本身</returns>
    public ProcessPipeline Gamma(Double gamma) => Add("gamma", ("value", gamma.ToString(System.Globalization.CultureInfo.InvariantCulture)));

    /// <summary>饱和度</summary>
    /// <param name="factor">倍数</param>
    /// <returns>管线本身</returns>
    public ProcessPipeline Saturation(Double factor) => Add("saturation", ("factor", factor.ToString(System.Globalization.CultureInfo.InvariantCulture)));

    /// <summary>调色板量化</summary>
    /// <param name="colors">颜色数</param>
    /// <param name="dither">是否抖动</param>
    /// <returns>管线本身</returns>
    public ProcessPipeline Quantize(Int32 colors = 256, Boolean dither = true) =>
        Add("quantize", ("colors", colors.ToString()), ("dither", dither.ToString()));

    /// <summary>等比缩略图</summary>
    /// <param name="maxWidth">最大宽度</param>
    /// <param name="maxHeight">最大高度</param>
    /// <returns>管线本身</returns>
    public ProcessPipeline Thumbnail(Int32 maxWidth, Int32 maxHeight) =>
        Add("thumbnail", ("width", maxWidth.ToString()), ("height", maxHeight.ToString()));

    /// <summary>按底色铺平透明背景</summary>
    /// <param name="color">底色</param>
    /// <returns>管线本身</returns>
    public ProcessPipeline Flatten(ImageColor color) =>
        Add("flatten", ("r", color.R.ToString()), ("g", color.G.ToString()), ("b", color.B.ToString()));

    /// <summary>目标像素格式</summary>
    /// <param name="format">格式</param>
    /// <returns>管线本身</returns>
    public ProcessPipeline Format(PixelFormat format) => Add("format", ("value", format.ToString()));

    /// <summary>清空所有步骤</summary>
    /// <returns>管线本身</returns>
    public ProcessPipeline Clear()
    {
        _steps.Clear();

        return this;
    }
    #endregion

    #region 解析
    /// <summary>从文本 DSL 解析管线</summary>
    /// <param name="text">管线文本，如 <c>resize:800x600|grayscale</c></param>
    /// <returns>管线</returns>
    /// <remarks>
    /// 步骤语法：<c>op</c>、<c>op:未命名参数</c>、<c>op?key=value&amp;key=value</c>，三者可组合。
    /// 冒号后的未命名参数按指令含义解析（如 <c>resize:800x600</c>、<c>crop:10,10,100,100</c>）。
    /// </remarks>
    public static ProcessPipeline Parse(String text)
    {
        if (text == null) throw new ArgumentNullException(nameof(text));

        var pipeline = new ProcessPipeline();
        foreach (var token in text.Split('|'))
        {
            var chunk = token.Trim();
            if (chunk.Length == 0) continue;

            var step = new ProcessStep();
            var queryIndex = chunk.IndexOf('?');
            var colonIndex = chunk.IndexOf(':');
            var headEnd = queryIndex >= 0 && (colonIndex < 0 || queryIndex < colonIndex) ? queryIndex
                : colonIndex >= 0 ? colonIndex
                : chunk.Length;
            step.Op = chunk.Substring(0, headEnd).Trim();
            if (step.Op.Length == 0) throw new FormatException($"Pipeline step has no operator: '{chunk}'");

            var rest = chunk.Substring(headEnd + (headEnd < chunk.Length ? 1 : 0)).Trim();
            if (rest.Length > 0)
            {
                var nameEnd = rest.IndexOf('?');
                if (nameEnd >= 0)
                {
                    step.Raw = rest.Substring(0, nameEnd).Trim();
                    rest = rest.Substring(nameEnd + 1);
                }
                else if (queryIndex < 0 && colonIndex >= 0)
                {
                    step.Raw = rest;
                    rest = String.Empty;
                }

                foreach (var pair in rest.Split('&'))
                {
                    if (pair.Length == 0) continue;

                    var equalIndex = pair.IndexOf('=');
                    if (equalIndex < 0)
                        step.Arguments[pair.Trim()] = "true";
                    else
                        step.Arguments[pair.Substring(0, equalIndex).Trim()] = pair.Substring(equalIndex + 1).Trim();
                }
            }

            ApplyRaw(step);
            pipeline._steps.Add(step);
        }

        return pipeline;
    }

    /// <summary>还原为文本 DSL，便于日志与持久化</summary>
    /// <returns>管线文本</returns>
    public override String ToString() => String.Join("|", _steps.ConvertAll(static x => x.ToString()));

    private static void ApplyRaw(ProcessStep step)
    {
        if (step.Raw == null) return;

        var raw = step.Raw;
        switch (step.Op.ToLowerInvariant())
        {
            case "resize":
            case "thumbnail":
                {
                    var parts = raw.Split('x', 'X');
                    if (parts.Length == 2)
                    {
                        step.Arguments["width"] = parts[0];
                        step.Arguments["height"] = parts[1];
                    }
                    break;
                }
            case "crop":
                {
                    var parts = raw.Split(',');
                    if (parts.Length == 4)
                    {
                        step.Arguments["x"] = parts[0];
                        step.Arguments["y"] = parts[1];
                        step.Arguments["width"] = parts[2];
                        step.Arguments["height"] = parts[3];
                    }
                    break;
                }
            case "rotate":
                step.Arguments["degrees"] = raw;
                break;
            case "binarize":
                step.Arguments["threshold"] = raw;
                break;
            case "gaussian":
                step.Arguments["sigma"] = raw;
                break;
            case "quantize":
                step.Arguments["colors"] = raw;
                break;
            case "gamma":
                step.Arguments["value"] = raw;
                break;
            case "saturation":
                step.Arguments["factor"] = raw;
                break;
            case "format":
                step.Arguments["value"] = raw;
                break;
        }
    }
    #endregion

    #region 执行
    /// <summary>执行管线，返回最终帧；不修改输入帧</summary>
    /// <param name="source">输入帧</param>
    /// <returns>处理结果</returns>
    public ImageFrame Execute(ImageFrame source)
    {
        if (source == null) throw new ArgumentNullException(nameof(source));

        var current = source;
        foreach (var step in _steps) current = ExecuteStep(step, current);

        return current;
    }

    /// <summary>判断管线是否为空</summary>
    /// <returns>没有步骤时返回 true</returns>
    public Boolean IsEmpty => _steps.Count == 0;

    private static ImageFrame ExecuteStep(ProcessStep step, ImageFrame source)
    {
        switch (step.Op.ToLowerInvariant())
        {
            case "resize":
                return ImageProcessor.Resize(source, step.GetInt32("width", source.Width), step.GetInt32("height", source.Height), ParseMode(step.Get("mode")));

            case "crop":
                return ImageProcessor.Crop(source, step.GetInt32("x"), step.GetInt32("y"), step.GetInt32("width", source.Width), step.GetInt32("height", source.Height));

            case "rotate":
                return ImageProcessor.Rotate(source, step.GetInt32("degrees"));

            case "flip":
                return ImageProcessor.Flip(source, step.GetBoolean("horizontal"), step.GetBoolean("vertical"));

            case "grayscale":
                return ImageProcessor.ToGrayscale(source);

            case "binarize":
                {
                    var threshold = step.GetInt32("threshold", -1);
                    if (threshold < 0) threshold = ImageProcessor.OtsuThreshold(source);

                    return ImageProcessor.Binarize(source, (Byte)Math.Min(255, threshold));
                }

            case "blur":
                return ImageProcessor.Blur(source, step.GetInt32("radius", 1));

            case "gaussian":
                return ImageProcessor.GaussianBlur(source, step.GetSingle("sigma", 1.5f));

            case "sharpen":
                return ImageProcessor.Sharpen(source);

            case "sobel":
                return ImageProcessor.Sobel(source, step.GetSingle("threshold"));

            case "adjust":
                return ImageProcessor.Adjust(source, step.GetSingle("brightness"), step.GetSingle("contrast", 1));

            case "gamma":
                return ImageProcessor.AdjustGamma(source, step.GetSingle("value", 1));

            case "saturation":
                return ImageProcessor.AdjustSaturation(source, step.GetSingle("factor", 1));

            case "quantize":
                return ImageProcessor.Quantize(source, step.GetInt32("colors", 256), step.GetBoolean("dither", true));

            case "thumbnail":
                return ImageProcessor.CreateThumbnail(source, step.GetInt32("width", source.Width), step.GetInt32("height", source.Height));

            case "flatten":
                return ImageProcessor.Flatten(source, ImageColor.FromRgb((Byte)step.GetInt32("r"), (Byte)step.GetInt32("g"), (Byte)step.GetInt32("b")));

            case "format":
                return ImageProcessor.Convert(source, ParseFormat(step.Get("value")));

            default:
                throw new NotSupportedException($"Unknown pipeline step: '{step.Op}'");
        }
    }

    private static ImageResizeMode ParseMode(String value) =>
        Enum.TryParse<ImageResizeMode>(value, true, out var mode) ? mode : ImageResizeMode.Bilinear;

    private static PixelFormat ParseFormat(String value) =>
        Enum.TryParse<PixelFormat>(value, true, out var format) ? format : PixelFormat.Rgba32;
    #endregion
}
