using NewLife.Imaging.Codecs;
using NewLife.Imaging.Drawing;
using NewLife.Imaging.Processing;
using NewLife.Imaging.Rendering;

namespace NewLife.Imaging.Composition;

/// <summary>拼版布局方式</summary>
public enum CollageLayout
{
    /// <summary>按行从左到右填满一行再换行，单元格等大</summary>
    Grid = 0,

    /// <summary>自由摆放，每个格子单独指定位置与尺寸</summary>
    Free = 1,
}

/// <summary>拼版单元，描述一张图片放在拼版画布的哪个格子</summary>
public sealed class CollageItem
{
    /// <summary>图片</summary>
    public ImageFrame Image { get; set; }

    /// <summary>自由布局下的左上角 X；网格布局忽略</summary>
    public Single X { get; set; }

    /// <summary>自由布局下的左上角 Y；网格布局忽略</summary>
    public Single Y { get; set; }

    /// <summary>单元格宽度；小于等于 0 时按内容宽度</summary>
    public Single Width { get; set; }

    /// <summary>单元格高度；小于等于 0 时按内容高度</summary>
    public Single Height { get; set; }

    /// <summary>图片在单元格内的缩放方式，默认等比缩放并居中留白</summary>
    public ImageResizeMode Fit { get; set; } = ImageResizeMode.Area;
}

/// <summary>拼版与水印，把多张图片按网格或自由位置排到一张画布上</summary>
/// <remarks>
/// 输出统一走 <see cref="CompositionDocument"/>，因此拼版结果同样可以直接做增量重绘和批量导出。
/// 网格布局按列数把可用区域等分，等比缩放时保持原图宽高比。
/// </remarks>
/// <example>
/// <code>
/// var collage = new CollageBuilder(1200, 900, columns: 3) { Spacing = 8, Background = ImageColor.White };
/// foreach (var photo in photos) collage.Add(photo);
/// var poster = collage.Build();
/// </code>
/// </example>
public sealed class CollageBuilder
{
    #region 属性
    private readonly List<CollageItem> _items = [];

    /// <summary>画布宽度（像素）</summary>
    public Int32 Width { get; }

    /// <summary>画布高度（像素）</summary>
    public Int32 Height { get; }

    /// <summary>布局方式</summary>
    public CollageLayout Layout { get; set; } = CollageLayout.Grid;

    /// <summary>网格列数，仅网格布局使用</summary>
    public Int32 Columns { get; set; } = 1;

    /// <summary>单元格间距（像素）</summary>
    public Single Spacing { get; set; }

    /// <summary>画布外边距（像素）</summary>
    public Single Padding { get; set; }

    /// <summary>背景色</summary>
    public ImageColor Background { get; set; } = ImageColor.White;
    #endregion

    #region 构造
    /// <summary>按画布尺寸与列数创建拼版构建器</summary>
    /// <param name="width">画布宽度（像素）</param>
    /// <param name="height">画布高度（像素）</param>
    /// <param name="columns">网格列数，自由布局忽略</param>
    public CollageBuilder(Int32 width, Int32 height, Int32 columns = 1)
    {
        if (width <= 0) throw new ArgumentOutOfRangeException(nameof(width), width, "Width must be positive");
        if (height <= 0) throw new ArgumentOutOfRangeException(nameof(height), height, "Height must be positive");
        if (columns <= 0) throw new ArgumentOutOfRangeException(nameof(columns), columns, "Columns must be positive");

        Width = width;
        Height = height;
        Columns = columns;
    }
    #endregion

    #region 添加
    /// <summary>按网格添加图片，位置由行列与间距自动计算</summary>
    /// <param name="image">图片</param>
    /// <returns>构建器本身，便于链式调用</returns>
    public CollageBuilder Add(ImageFrame image)
    {
        if (image == null) throw new ArgumentNullException(nameof(image));

        _items.Add(new CollageItem { Image = image });

        return this;
    }

    /// <summary>按自由位置添加图片</summary>
    /// <param name="image">图片</param>
    /// <param name="x">左上角 X</param>
    /// <param name="y">左上角 Y</param>
    /// <param name="width">宽度；小于等于 0 时按图片宽度</param>
    /// <param name="height">高度；小于等于 0 时按图片高度</param>
    /// <returns>构建器本身，便于链式调用</returns>
    public CollageBuilder AddAt(ImageFrame image, Single x, Single y, Single width = 0, Single height = 0)
    {
        if (image == null) throw new ArgumentNullException(nameof(image));

        Layout = CollageLayout.Free;
        _items.Add(new CollageItem { Image = image, X = x, Y = y, Width = width, Height = height });

        return this;
    }
    #endregion

    #region 构建
    /// <summary>把拼版结果转成合成文档</summary>
    /// <returns>合成文档，图层顺序与添加顺序一致</returns>
    public CompositionDocument ToDocument()
    {
        var doc = new CompositionDocument(Width, Height) { Background = Background };
        var index = 0;
        foreach (var item in _items)
        {
            var (x, y, width, height) = GetCell(index++);
            doc.Add(new CompositionLayer
            {
                Name = $"Cell{index}",
                Image = item.Image,
                X = x,
                Y = y,
                Width = width,
                Height = height,
            });
        }

        return doc;
    }

    /// <summary>直接生成拼版结果</summary>
    /// <returns>拼版图像</returns>
    public ImageFrame Build() => ToDocument().Render();
    #endregion

    #region 辅助
    private (Single X, Single Y, Single Width, Single Height) GetCell(Int32 index)
    {
        var item = _items[index];
        if (Layout == CollageLayout.Free)
        {
            var freeWidth = item.Width > 0 ? item.Width : item.Image.Width;
            var freeHeight = item.Height > 0 ? item.Height : item.Image.Height;

            return (item.X, item.Y, freeWidth, freeHeight);
        }

        var columns = Math.Max(1, Columns);
        var rows = (Int32)Math.Ceiling(_items.Count / (Double)columns);
        var usableWidth = Width - Padding * 2 - Spacing * (columns - 1);
        var usableHeight = Height - Padding * 2 - Spacing * (rows - 1);
        if (usableWidth <= 0 || usableHeight <= 0) return (0, 0, 0, 0);

        var cellWidth = usableWidth / columns;
        var cellHeight = usableHeight / rows;
        var column = index % columns;
        var row = index / columns;
        var cellX = Padding + column * (cellWidth + Spacing);
        var cellY = Padding + row * (cellHeight + Spacing);

        // 等比缩放后居中，避免图片被拉伸
        var scale = Math.Min(cellWidth / item.Image.Width, cellHeight / item.Image.Height);
        var width = item.Image.Width * scale;
        var height = item.Image.Height * scale;
        var x = cellX + (cellWidth - width) / 2;
        var y = cellY + (cellHeight - height) / 2;

        return (x, y, width, height);
    }
    #endregion
}
