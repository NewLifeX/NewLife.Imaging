using NewLife.Imaging.Drawing;
using NewLife.Imaging.Rendering;

namespace NewLife.Imaging.Composition;

/// <summary>关键帧：在指定时间把图层属性设为给定值，帧间按线性插值</summary>
public sealed class CompositionKeyframe
{
    /// <summary>时间（毫秒）</summary>
    public Double Time { get; set; }

    /// <summary>左上角 X</summary>
    public Single X { get; set; }

    /// <summary>左上角 Y</summary>
    public Single Y { get; set; }

    /// <summary>宽度；小于等于 0 时按图片原始宽度</summary>
    public Single Width { get; set; }

    /// <summary>高度；小于等于 0 时按图片原始高度</summary>
    public Single Height { get; set; }

    /// <summary>顺时针旋转角度</summary>
    public Single Rotation { get; set; }

    /// <summary>不透明度，0~1</summary>
    public Single Opacity { get; set; } = 1;
}

/// <summary>时间轴，把多个关键帧串成一段动画，并按帧导出</summary>
/// <remarks>
/// 时间轴只做“按时间求图层属性”，实际像素仍由 <see cref="CompositionDocument"/> 合成。
/// 每帧输出统一尺寸的 <see cref="ImageFrame"/>，可直接交给 GIF/APNG/WebP 多帧编码。
/// </remarks>
/// <example>
/// <code>
/// var timeline = new CompositionTimeline(320, 240) { Duration = 1000, Fps = 12, Background = ImageColor.White };
/// var layer = timeline.Add(logo);
/// layer.AddKeyframe(new CompositionKeyframe { Time = 0, X = 0, Opacity = 0 });
/// layer.AddKeyframe(new CompositionKeyframe { Time = 1000, X = 160, Opacity = 1 });
/// var frames = timeline.RenderFrames();
/// </code>
/// </example>
public sealed class CompositionTimeline
{
    #region 属性
    private readonly List<TimelineLayer> _layers = [];

    /// <summary>画布宽度（像素）</summary>
    public Int32 Width { get; }

    /// <summary>画布高度（像素）</summary>
    public Int32 Height { get; }

    /// <summary>动画时长（毫秒）</summary>
    public Double Duration { get; set; } = 1000;

    /// <summary>每秒帧数，默认 12</summary>
    public Int32 Fps { get; set; } = 12;

    /// <summary>背景色</summary>
    public ImageColor Background { get; set; } = ImageColor.White;

    /// <summary>像素格式</summary>
    public PixelFormat Format { get; set; } = PixelFormat.Rgba32;

    /// <summary>图层列表</summary>
    public IReadOnlyList<TimelineLayer> Layers => _layers;
    #endregion

    #region 构造
    /// <summary>按画布尺寸创建时间轴</summary>
    /// <param name="width">画布宽度（像素）</param>
    /// <param name="height">画布高度（像素）</param>
    public CompositionTimeline(Int32 width, Int32 height)
    {
        if (width <= 0) throw new ArgumentOutOfRangeException(nameof(width), width, "Width must be positive");
        if (height <= 0) throw new ArgumentOutOfRangeException(nameof(height), height, "Height must be positive");

        Width = width;
        Height = height;
    }
    #endregion

    #region 图层管理
    /// <summary>添加带关键帧的图层</summary>
    /// <param name="image">图片</param>
    /// <returns>时间轴图层，便于追加关键帧</returns>
    public TimelineLayer Add(ImageFrame image)
    {
        if (image == null) throw new ArgumentNullException(nameof(image));

        var layer = new TimelineLayer(image);
        _layers.Add(layer);

        return layer;
    }
    #endregion

    #region 渲染
    /// <summary>计算总帧数</summary>
    /// <returns>帧数，至少 1</returns>
    public Int32 GetFrameCount()
    {
        if (Duration <= 0 || Fps <= 0) return 1;

        return Math.Max(1, (Int32)Math.Round(Duration * Fps / 1000));

        // 含末帧：0 到 Duration
    }

    /// <summary>按时间合成单帧</summary>
    /// <param name="time">时间（毫秒）</param>
    /// <returns>该时刻的合成结果</returns>
    public ImageFrame RenderAt(Double time)
    {
        var doc = new CompositionDocument(Width, Height) { Background = Background, Format = Format };
        foreach (var layer in _layers) doc.Add(layer.CreateLayer(time));

        return doc.Render();
    }

    /// <summary>按帧率导出全部帧</summary>
    /// <returns>逐帧图像，尺寸一致</returns>
    public IReadOnlyList<ImageFrame> RenderFrames()
    {
        var count = GetFrameCount();
        var frames = new List<ImageFrame>(count);
        for (var i = 0; i < count; i++)
        {
            var time = count <= 1 ? 0 : Duration * i / (count - 1);
            frames.Add(RenderAt(time));
        }

        return frames;
    }

    /// <summary>按帧率导出全部帧并编码为指定动画格式</summary>
    /// <param name="format">容器格式，如 gif、apng、webp</param>
    /// <returns>编码后的字节</returns>
    public Byte[] Encode(String format)
    {
        if (format == null) throw new ArgumentNullException(nameof(format));

        return Codecs.ImageCodecs.Encode(RenderFrames(), format);
    }
    #endregion
}

/// <summary>时间轴图层，持有图片与关键帧列表</summary>
public sealed class TimelineLayer
{
    #region 属性
    /// <summary>图片</summary>
    public ImageFrame Image { get; }

    /// <summary>图层名称</summary>
    public String Name { get; set; }

    /// <summary>叠放顺序</summary>
    public Int32 ZIndex { get; set; }

    /// <summary>混合模式</summary>
    public RenderBlendMode BlendMode { get; set; } = RenderBlendMode.SourceOver;

    /// <summary>关键帧，按时间升序求值</summary>
    public IList<CompositionKeyframe> Keyframes { get; } = [];
    #endregion

    #region 构造
    /// <summary>用图片创建时间轴图层</summary>
    /// <param name="image">图片</param>
    public TimelineLayer(ImageFrame image) => Image = image ?? throw new ArgumentNullException(nameof(image));
    #endregion

    #region 方法
    /// <summary>追加关键帧，按时间自动排序</summary>
    /// <param name="keyframe">关键帧</param>
    /// <returns>图层本身</returns>
    public TimelineLayer AddKeyframe(CompositionKeyframe keyframe)
    {
        if (keyframe == null) throw new ArgumentNullException(nameof(keyframe));

        Keyframes.Add(keyframe);
        ((List<CompositionKeyframe>)Keyframes).Sort(static (a, b) => a.Time.CompareTo(b.Time));

        return this;
    }

    /// <summary>按时间取合成图层，关键帧之间线性插值；没有关键帧时使用原图位置</summary>
    /// <param name="time">时间（毫秒）</param>
    /// <returns>该时刻的合成图层</returns>
    public CompositionLayer CreateLayer(Double time)
    {
        var layer = new CompositionLayer
        {
            Name = Name,
            Image = Image,
            ZIndex = ZIndex,
            BlendMode = BlendMode,
        };
        if (Keyframes.Count == 0) return layer;

        var first = Keyframes[0];
        var last = Keyframes[Keyframes.Count - 1];
        if (time <= first.Time)
        {
            Apply(layer, first);

            return layer;
        }
        if (time >= last.Time)
        {
            Apply(layer, last);

            return layer;
        }

        for (var i = 0; i < Keyframes.Count - 1; i++)
        {
            var from = Keyframes[i];
            var to = Keyframes[i + 1];
            if (time > to.Time) continue;

            var span = to.Time - from.Time;
            var t = span <= 0 ? 1 : (time - from.Time) / span;
            layer.X = Lerp(from.X, to.X, t);
            layer.Y = Lerp(from.Y, to.Y, t);
            layer.Width = Lerp(from.Width, to.Width, t);
            layer.Height = Lerp(from.Height, to.Height, t);
            layer.Rotation = Lerp(from.Rotation, to.Rotation, t);
            layer.Opacity = Lerp(from.Opacity, to.Opacity, t);

            return layer;
        }

        Apply(layer, last);

        return layer;
    }
    #endregion

    #region 辅助
    private static void Apply(CompositionLayer layer, CompositionKeyframe keyframe)
    {
        layer.X = keyframe.X;
        layer.Y = keyframe.Y;
        layer.Width = keyframe.Width;
        layer.Height = keyframe.Height;
        layer.Rotation = keyframe.Rotation;
        layer.Opacity = keyframe.Opacity;
    }

    private static Single Lerp(Single from, Single to, Double t) => (Single)(from + (to - from) * t);
    #endregion
}
