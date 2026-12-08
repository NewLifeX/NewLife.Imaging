namespace NewLife.Imaging.Rendering;

/// <summary>渲染脏区，记录一帧内被绘制调用影响到的设备像素范围</summary>
/// <remarks>
/// 坐标取左闭右开区间，与渲染目标像素格对齐；空区的宽高之一为 0。
/// 只做登记，不参与绘制决策；需要局部重绘时按脏区裁剪后重放即可。
/// 最常见场景是一个包围盒，<see cref="IsSingle"/> 为 true。
/// </remarks>
public sealed class RenderDirtyRegion
{
    #region 属性
    /// <summary>脏矩形个数</summary>
    public Int32 Count => _items == null ? 1 : _items.Count / 4;

    /// <summary>是否只有一个脏矩形且从未发生合并</summary>
    /// <remarks>为 true 时可直接用 <see cref="Left"/>/<see cref="Top"/>/<see cref="Right"/>/<see cref="Bottom"/> 取包围盒，无需分配。</remarks>
    public Boolean IsSingle => _items == null;

    /// <summary>包围盒左边界（含）</summary>
    public Int32 Left { get; private set; }

    /// <summary>包围盒上边界（含）</summary>
    public Int32 Top { get; private set; }

    /// <summary>包围盒右边界（不含）</summary>
    public Int32 Right { get; private set; }

    /// <summary>包围盒下边界（不含）</summary>
    public Int32 Bottom { get; private set; }

    /// <summary>脏区是否为空</summary>
    public Boolean IsEmpty => Right <= Left || Bottom <= Top;

    private List<Int32> _items;
    #endregion

    #region 合并
    /// <summary>并入一个矩形，矩形先与包围盒求交，完全落在包围盒外时忽略</summary>    /// <param name="left">左边界（含）</param>
    /// <param name="top">上边界（含）</param>
    /// <param name="right">右边界（不含）</param>
    /// <param name="bottom">下边界（不含）</param>
    /// <param name="clipLeft">包围盒左边界（含）</param>
    /// <param name="clipTop">包围盒上边界（含）</param>
    /// <param name="clipRight">包围盒右边界（不含）</param>
    /// <param name="clipBottom">包围盒下边界（不含）</param>
    public void Union(Int32 left, Int32 top, Int32 right, Int32 bottom, Int32 clipLeft, Int32 clipTop, Int32 clipRight, Int32 clipBottom)
    {
        if (left < clipLeft) left = clipLeft;
        if (top < clipTop) top = clipTop;
        if (right > clipRight) right = clipRight;
        if (bottom > clipBottom) bottom = clipBottom;
        if (left >= right || top >= bottom) return;

        Union(left, top, right, bottom);
    }

    /// <summary>并入一个矩形；在包围盒内时只扩展包围盒，跑到包围盒外时保留独立矩形</summary>
    /// <param name="left">左边界（含）</param>
    /// <param name="top">上边界（含）</param>
    /// <param name="right">右边界（不含）</param>
    /// <param name="bottom">下边界（不含）</param>
    public void Union(Int32 left, Int32 top, Int32 right, Int32 bottom)
    {
        if (left >= right || top >= bottom) return;

        if (IsEmpty)
        {
            Left = left;
            Top = top;
            Right = right;
            Bottom = bottom;

            return;
        }

        // 只在单个脏矩形内时保持包围盒，避免反复扩大导致整屏重绘
        if (_items == null && left >= Left && top >= Top && right <= Right && bottom <= Bottom) return;

        if (_items == null)
        {
            _items = [Left, Top, Right, Bottom];
        }

        // 相邻或重叠时直接扩到相连矩形，减少碎片数
        for (var i = 0; i < _items.Count; i += 4)
        {
            if (left <= _items[i + 2] && right >= _items[i] && top <= _items[i + 3] && bottom >= _items[i + 1])
            {
                left = Math.Min(left, _items[i]);
                top = Math.Min(top, _items[i + 1]);
                right = Math.Max(right, _items[i + 2]);
                bottom = Math.Max(bottom, _items[i + 3]);
                _items.RemoveRange(i, 4);
                i -= 4;
                // 已扩展的矩形可能同时覆盖后面的碎片，重新从头合并
                i = -4;
            }
        }

        _items.Add(left);
        _items.Add(top);
        _items.Add(right);
        _items.Add(bottom);

        // 合并后重新计算包围盒，保证包围盒始终覆盖所有碎片
        Left = _items[0];
        Top = _items[1];
        Right = _items[2];
        Bottom = _items[3];
        for (var i = 4; i < _items.Count; i += 4)
        {
            if (_items[i] < Left) Left = _items[i];
            if (_items[i + 1] < Top) Top = _items[i + 1];
            if (_items[i + 2] > Right) Right = _items[i + 2];
            if (_items[i + 3] > Bottom) Bottom = _items[i + 3];
        }
    }

    /// <summary>并入另一份脏区，用于把多个子画布的脏区汇总到父画布</summary>
    /// <param name="other">另一份脏区</param>
    public void Union(RenderDirtyRegion other)
    {
        if (other == null || other.IsEmpty) return;

        if (other.IsSingle)
        {
            Union(other.Left, other.Top, other.Right, other.Bottom);

            return;
        }

        for (var i = 0; i < other._items.Count; i += 4)
            Union(other._items[i], other._items[i + 1], other._items[i + 2], other._items[i + 3]);
    }

    /// <summary>重置为空</summary>
    public void Clear()
    {
        Left = 0;
        Top = 0;
        Right = 0;
        Bottom = 0;
        _items = null;
    }
    #endregion

    #region 辅助
    /// <summary>把脏区矩形逐个回调，左闭右开</summary>
    /// <param name="callback">接收左、上、右、下边界的回调</param>
    public void ForEach(Action<Int32, Int32, Int32, Int32> callback)
    {
        if (callback == null) throw new ArgumentNullException(nameof(callback));
        if (IsEmpty) return;

        if (_items == null)
        {
            callback(Left, Top, Right, Bottom);

            return;
        }

        for (var i = 0; i < _items.Count; i += 4)
            callback(_items[i], _items[i + 1], _items[i + 2], _items[i + 3]);
    }
    #endregion
}
