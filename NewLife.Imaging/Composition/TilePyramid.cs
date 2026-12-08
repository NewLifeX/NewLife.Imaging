using NewLife.Imaging.Drawing;
using NewLife.Imaging.Processing;
using NewLife.Imaging.Rendering;

namespace NewLife.Imaging.Composition;

/// <summary>瓦片金字塔，把大图按固定瓦片尺寸切成多级缩小图，支持按坐标取瓦片</summary>
/// <remarks>
/// 第 0 级为原图，第 n 级宽高各为上一步的一半；每级按列优先顺序切瓦片，边缘瓦片不足一整块时裁齐。
/// 适合地图、遥感、超高清预览这类“只渲染可视区域”的场景。
/// </remarks>
/// <example>
/// <code>
/// var pyramid = new TilePyramid(hugePhoto, 256);
/// var tile = pyramid.GetTile(level: 2, column: 3, row: 1);
/// </code>
/// </example>
public sealed class TilePyramid
{
    #region 属性
    private readonly List<ImageFrame> _levels = [];

    /// <summary>瓦片边长（像素）</summary>
    public Int32 TileSize { get; }

    /// <summary>最少保留到的最小边长，达到后停止继续缩小</summary>
    public Int32 MinSize { get; }

    /// <summary>层级数，至少 1</summary>
    public Int32 LevelCount => _levels.Count;
    #endregion

    #region 构造
    /// <summary>按原图与瓦片尺寸构建金字塔</summary>
    /// <param name="source">原图</param>
    /// <param name="tileSize">瓦片边长，默认 256</param>
    /// <param name="minSize">最小边长，默认 32</param>
    public TilePyramid(ImageFrame source, Int32 tileSize = 256, Int32 minSize = 32)
    {
        if (source == null) throw new ArgumentNullException(nameof(source));
        if (tileSize <= 0) throw new ArgumentOutOfRangeException(nameof(tileSize), tileSize, "Tile size must be positive");

        TileSize = tileSize;
        MinSize = Math.Max(1, minSize);
        _levels.Add(source);

        var current = source;
        while (current.Width > MinSize || current.Height > MinSize)
        {
            var width = Math.Max(1, current.Width / 2);
            var height = Math.Max(1, current.Height / 2);
            current = ImageProcessor.Resize(current, width, height, ImageResizeMode.Area);
            _levels.Add(current);

            if (width <= MinSize && height <= MinSize) break;
        }
    }
    #endregion

    #region 方法
    /// <summary>取指定层级的整幅图</summary>
    /// <param name="level">层级，0 为原图</param>
    /// <returns>该层级的图像</returns>
    public ImageFrame GetLevel(Int32 level)
    {
        if (level < 0 || level >= _levels.Count) throw new ArgumentOutOfRangeException(nameof(level), level, "Level out of range");

        return _levels[level];
    }

    /// <summary>取指定层级的瓦片列数</summary>
    /// <param name="level">层级</param>
    /// <returns>列数</returns>
    public Int32 GetColumns(Int32 level) => (GetLevel(level).Width + TileSize - 1) / TileSize;

    /// <summary>取指定层级的瓦片行数</summary>
    /// <param name="level">层级</param>
    /// <returns>行数</returns>
    public Int32 GetRows(Int32 level) => (GetLevel(level).Height + TileSize - 1) / TileSize;

    /// <summary>取一块瓦片，边缘瓦片不足一整块时返回裁齐后的尺寸</summary>
    /// <param name="level">层级</param>
    /// <param name="column">列号</param>
    /// <param name="row">行号</param>
    /// <returns>瓦片图像；越界时返回 null</returns>
    public ImageFrame GetTile(Int32 level, Int32 column, Int32 row)
    {
        var image = GetLevel(level);
        if (column < 0 || row < 0 || column >= GetColumns(level) || row >= GetRows(level)) return null;

        var x = column * TileSize;
        var y = row * TileSize;
        var width = Math.Min(TileSize, image.Width - x);
        var height = Math.Min(TileSize, image.Height - y);

        return ImageProcessor.Crop(image, x, y, width, height);
    }

    /// <summary>按可视区域取一块缩略视图，自动选择能覆盖该区域且不糊的层级</summary>
    /// <param name="left">可视区域左边界（原图坐标）</param>
    /// <param name="top">可视区域上边界（原图坐标）</param>
    /// <param name="width">可视区域宽度（原图坐标）</param>
    /// <param name="height">可视区域高度（原图坐标）</param>
    /// <param name="targetWidth">输出宽度（像素）</param>
    /// <param name="targetHeight">输出高度（像素）</param>
    /// <returns>缩略视图</returns>
    public ImageFrame RenderRegion(Int32 left, Int32 top, Int32 width, Int32 height, Int32 targetWidth, Int32 targetHeight)
    {
        if (width <= 0 || height <= 0 || targetWidth <= 0 || targetHeight <= 0)
            return ImageFrame.Create(1, 1, PixelFormat.Rgba32);

        // 选择缩放比最接近输出的层级，避免在小图上放大糊掉
        var scale = Math.Max(width / (Double)targetWidth, height / (Double)targetHeight);
        var level = 0;
        while (level + 1 < LevelCount && Math.Pow(2, level + 1) <= scale) level++;

        var factor = 1 << level;
        var image = GetLevel(level);
        var cropX = Math.Max(0, left / factor);
        var cropY = Math.Max(0, top / factor);
        var cropWidth = Math.Min(image.Width - cropX, Math.Max(1, width / factor));
        var cropHeight = Math.Min(image.Height - cropY, Math.Max(1, height / factor));

        var cropped = ImageProcessor.Crop(image, cropX, cropY, cropWidth, cropHeight);

        return ImageProcessor.Resize(cropped, targetWidth, targetHeight, ImageResizeMode.Area);
    }
    #endregion
}
