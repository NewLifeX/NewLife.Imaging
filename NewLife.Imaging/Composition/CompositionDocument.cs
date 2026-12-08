using NewLife.Imaging.Codecs;
using NewLife.Imaging.Drawing;
using NewLife.Imaging.Rendering;

namespace NewLife.Imaging.Composition;

/// <summary>合成文档，把若干图层按顺序合成到目标画布，并支持增量重绘</summary>
/// <remarks>
/// 文档只负责组织图层与合成，像素运算全部复用 <see cref="RenderCanvas"/>：
/// 先清底，再按 <see cref="CompositionLayer.ZIndex"/> 从小到大逐个绘制。
/// <see cref="Render()"/> 每次重绘整幅；<see cref="RenderIncremental"/> 只重绘“上次包围盒 ∪ 本次包围盒”的并集，
/// 因此修改图层位置、图片或可见性后调用增量重绘即可，结果与整幅重绘逐像素一致。实例非线程安全。
/// </remarks>
/// <example>
/// <code>
/// var doc = new CompositionDocument(800, 600) { Background = ImageColor.White };
/// doc.Add(new CompositionLayer { Image = photo, X = 40, Y = 40 });
/// doc.Add(new CompositionLayer { Image = logo, X = 640, Y = 40, Width = 120, Height = 40 });
/// var output = doc.Render();
/// </code>
/// </example>
public sealed class CompositionDocument
{
    #region 属性
    private readonly List<CompositionLayer> _layers = [];
    private readonly Dictionary<CompositionLayer, ImageRect> _lastBounds = [];
    private readonly Dictionary<CompositionLayer, ImageFrame> _lastImages = [];
    private Boolean _fullRedraw = true;

    /// <summary>画布宽度（像素）</summary>
    public Int32 Width { get; }

    /// <summary>画布高度（像素）</summary>
    public Int32 Height { get; }

    /// <summary>目标像素格式，默认 Rgba32</summary>
    public PixelFormat Format { get; set; } = PixelFormat.Rgba32;

    /// <summary>背景色，Alpha 小于 255 时先清成透明再合成</summary>
    public ImageColor Background { get; set; } = ImageColor.White;

    /// <summary>图层列表（按添加顺序）</summary>
    public IReadOnlyList<CompositionLayer> Layers => _layers;
    #endregion

    #region 构造
    /// <summary>按画布尺寸创建合成文档</summary>
    /// <param name="width">画布宽度（像素）</param>
    /// <param name="height">画布高度（像素）</param>
    public CompositionDocument(Int32 width, Int32 height)
    {
        if (width <= 0) throw new ArgumentOutOfRangeException(nameof(width), width, "Width must be positive");
        if (height <= 0) throw new ArgumentOutOfRangeException(nameof(height), height, "Height must be positive");

        Width = width;
        Height = height;
    }
    #endregion

    #region 图层管理
    /// <summary>添加图层，返回同一实例便于链式设置</summary>
    /// <param name="layer">图层</param>
    /// <returns>传入的图层</returns>
    public CompositionLayer Add(CompositionLayer layer)
    {
        if (layer == null) throw new ArgumentNullException(nameof(layer));

        layer.ZIndex = layer.ZIndex == 0 ? _layers.Count + 1 : layer.ZIndex;
        _layers.Add(layer);
        _fullRedraw = true;

        return layer;
    }

    /// <summary>移除图层</summary>
    /// <param name="layer">图层</param>
    /// <returns>存在并移除时返回 true</returns>
    public Boolean Remove(CompositionLayer layer)
    {
        if (layer == null) return false;
        if (!_layers.Remove(layer)) return false;

        // 图层消失后，其上次覆盖区域需要被背景重绘
        _lastBounds.Remove(layer);
        _fullRedraw = true;

        return true;
    }

    /// <summary>按名称查找图层，找不到返回 null</summary>
    /// <param name="name">图层名称</param>
    /// <returns>第一个同名图层</returns>
    public CompositionLayer Find(String name)
    {
        if (name == null) return null;

        foreach (var layer in _layers)
            if (layer.Name == name) return layer;

        return null;
    }

    /// <summary>标记整个文档需要重绘，例如图层顺序改变后</summary>
    public void MarkFull() => _fullRedraw = true;
    #endregion

    #region 合成
    /// <summary>整幅重绘，返回新的输出帧</summary>
    /// <returns>合成结果</returns>
    public ImageFrame Render()
    {
        var frame = ImageFrame.Create(Width, Height, Format);
        Render(frame);

        return frame;
    }

    /// <summary>整幅重绘到调用方提供的帧，节省一次分配</summary>
    /// <param name="frame">目标帧，尺寸与格式必须匹配</param>
    /// <returns>传入的帧</returns>
    public ImageFrame Render(ImageFrame frame)
    {
        EnsureTarget(frame);

        var canvas = new RenderCanvas(frame);
        canvas.Clear(Background);
        foreach (var layer in GetSortedLayers()) layer.DrawTo(canvas);

        CaptureBounds();
        _fullRedraw = false;

        return frame;
    }

    /// <summary>只重绘自上次同步后被改动过的区域</summary>
    /// <param name="frame">目标帧，保存上一次的合成结果</param>
    /// <returns>本次实际重绘的像素范围；无改动时宽高为 0</returns>
    /// <remarks>
    /// 脏区按“上次包围盒 ∪ 本次包围盒”计算：图层移动后旧位置的像素也会被背景覆盖。
    /// 局部重绘只写入脏区，其余像素保持 <paramref name="frame"/> 原样，调用方必须复用同一帧。
    /// </remarks>
    public ImageRect RenderIncremental(ImageFrame frame)
    {
        EnsureTarget(frame);

        if (_fullRedraw)
        {
            Render(frame);

            return new ImageRect(0, 0, Width, Height);
        }

        var region = CollectDirty();
        CaptureBounds();
        if (region.IsEmpty) return new ImageRect(0, 0, 0, 0);

        var layers = GetSortedLayers();

        // 先画到整幅工作缓冲区，再只把脏区拷回目标帧：源与目标像素不重叠，双线性采样结果与整幅重绘一致
        var buffer = ImageFrame.Create(Width, Height, Format);
        var bufferCanvas = new RenderCanvas(buffer);
        bufferCanvas.Clear(Background);
        foreach (var layer in layers) layer.DrawTo(bufferCanvas);

        var bpp = Format.GetBytesPerPixel();
        region.ForEach((left, top, right, bottom) =>
        {
            var count = (right - left) * bpp;
            for (var y = top; y < bottom; y++)
                buffer.GetRowSpan(y).Slice(left * bpp, count).CopyTo(frame.GetRowSpan(y).Slice(left * bpp, count));
        });

        CaptureBounds();

        return new ImageRect(region.Left, region.Top, region.Right - region.Left, region.Bottom - region.Top);
    }

    /// <summary>只同步脏区状态、不做实际绘制，用于调用方自行把改动合并进目标后刷新内部状态</summary>
    /// <returns>本次待重绘范围；无改动时宽高为 0</returns>
    public ImageRect Commit()
    {
        if (_fullRedraw)
        {
            CaptureBounds();
            _fullRedraw = false;

            return new ImageRect(0, 0, Width, Height);
        }

        var region = CollectDirty();
        CaptureBounds();

        return region.IsEmpty ? new ImageRect(0, 0, 0, 0) : new ImageRect(region.Left, region.Top, region.Right - region.Left, region.Bottom - region.Top);
    }
    #endregion

    #region 辅助
    private void EnsureTarget(ImageFrame frame)
    {
        if (frame == null) throw new ArgumentNullException(nameof(frame));
        if (frame.Width != Width || frame.Height != Height || frame.Format != Format)
            throw new ArgumentException("The target frame size or format does not match the document.", nameof(frame));
    }

    private CompositionLayer[] GetSortedLayers()
    {
        var layers = _layers.ToArray();
        Array.Sort(layers, static (a, b) => a.ZIndex.CompareTo(b.ZIndex));

        return layers;
    }

    /// <summary>收集受影响区域：所有图层上次与本次包围盒的并集</summary>
    private RenderDirtyRegion CollectDirty()
    {
        var region = new RenderDirtyRegion();
        foreach (var layer in _layers)
        {
            var current = layer.GetBounds(0, 0, Width, Height);
            if (!_lastBounds.TryGetValue(layer, out var last))
            {
                if (current.Width > 0 && current.Height > 0)
                    region.Union(current.X, current.Y, current.X + current.Width, current.Y + current.Height);
                continue;
            }

            // 变化判定：位置、尺寸、可见性或被替换的图片
            if (last.Width == current.Width && last.Height == current.Height && last.X == current.X && last.Y == current.Y && _lastImages.TryGetValue(layer, out var image) && ReferenceEquals(image, layer.Image))
                continue;

            if (last.Width > 0 && last.Height > 0)
                region.Union(last.X, last.Y, last.X + last.Width, last.Y + last.Height);
            if (current.Width > 0 && current.Height > 0)
                region.Union(current.X, current.Y, current.X + current.Width, current.Y + current.Height);
        }

        return region;
    }

    private void CaptureBounds()
    {
        _lastBounds.Clear();
        _lastImages.Clear();
        foreach (var layer in _layers)
        {
            _lastBounds[layer] = layer.GetBounds(0, 0, Width, Height);
            _lastImages[layer] = layer.Image;
        }
    }
    #endregion
}
