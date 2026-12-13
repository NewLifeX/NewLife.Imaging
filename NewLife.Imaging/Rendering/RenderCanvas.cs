using System.Runtime.InteropServices;

using NewLife.Imaging.Codecs;
using NewLife.Imaging.Drawing;
using NewLife.Imaging.Processing;
using NewLife.Imaging.Rendering.Internal;

namespace NewLife.Imaging.Rendering;

/// <summary>状态化 2D 渲染画布</summary>
/// <remarks>
/// 画布把图形、路径与文字按当前变换、裁剪与画笔栅格化进渲染目标，直接改写像素缓冲区，不做额外复制。
/// 支持 Save/Restore 状态栈：变换与裁剪属于状态，绘制调用中的画笔参数不属于状态。
/// 默认启用抗锯齿；实例非线程安全，多个线程应各自创建画布或加锁。
/// 当前只支持 8 位 Gray8/Rgb24/Bgr24/Rgba32/Bgra32 渲染目标。
/// </remarks>
/// <example>
/// <code>
/// var frame = ImageFrame.Create(640, 480, PixelFormat.Rgba32);
/// var canvas = new RenderCanvas(frame);
/// canvas.Clear(ImageColor.White);
///
/// canvas.Save();
/// canvas.Translate(320, 240);
/// canvas.RotateDegrees(-15);
/// var paint = new RenderPaint
/// {
///     Color = ImageColor.Red,
///     Style = RenderPaintStyle.FillAndStroke,
///     StrokeWidth = 4,
///     StrokeJoin = RenderLineJoin.Round,
/// };
/// canvas.FillRect(-120, -60, 240, 120, paint);
/// canvas.Restore();
///
/// File.WriteAllBytes("render.png", ImageCodecs.Encode(frame, "png"));
/// </code>
/// </example>
public sealed partial class RenderCanvas
{
    #region 属性
    private readonly IRenderTarget _target;
    private RenderState _state;
    private readonly List<RenderState> _stack = [];
    private readonly RenderDirtyRegion _dirty = new();
    private readonly RenderDirtyRegion _clipDirty = new();

    /// <summary>渲染目标</summary>
    public IRenderTarget Target => _target;

    /// <summary>画布宽度（像素）</summary>
    public Int32 Width => _target.Width;

    /// <summary>画布高度（像素）</summary>
    public Int32 Height => _target.Height;

    /// <summary>像素格式</summary>
    public PixelFormat Format => _target.Format;

    /// <summary>当前变换矩阵，用户空间到设备空间</summary>
    public ImageMatrix Transform => _state.Matrix;

    /// <summary>状态栈深度</summary>
    public Int32 SaveCount => _stack.Count;

    /// <summary>当前裁剪区域（设备空间整数矩形）</summary>
    public ImageRect ClipBounds => new(_state.ClipLeft, _state.ClipTop, _state.ClipRight - _state.ClipLeft, _state.ClipBottom - _state.ClipTop);

    /// <summary>脏区，记录自上次 <see cref="ResetDirty"/> 起被绘制影响到的设备像素范围</summary>
    /// <remarks>
    /// 局部重绘时用一个只裁剪到脏区的画布重放同一批绘制调用，只需把脏区矩形内的像素写入目标；
    /// 未发生绘制时脏区为空。
    /// </remarks>
    public RenderDirtyRegion DirtyRegion => _dirty;

    /// <summary>可安全按脏区裁剪重放的脏区，排除只能保守登记到裁剪区的部分</summary>
    /// <remarks>
    /// 与 <see cref="DirtyRegion"/> 的区别：受路径裁剪或蒙版影响、只能按裁剪区保守登记的范围不会并入这里，
    /// 因此用 <see cref="CopyFrom"/> 按该脏区复制不会漏掉任何被改写的像素；无裁剪时两者相同。
    /// </remarks>
    public RenderDirtyRegion ClipDirtyRegion => _clipDirty;
    #endregion

    #region 构造
    /// <summary>在指定渲染目标上创建画布</summary>
    /// <param name="target">渲染目标</param>
    public RenderCanvas(IRenderTarget target)
    {
        _target = target ?? throw new ArgumentNullException(nameof(target));

        if (target.Format != PixelFormat.Gray8 &&
            target.Format != PixelFormat.Rgb24 &&
            target.Format != PixelFormat.Bgr24 &&
            target.Format != PixelFormat.Rgba32 &&
            target.Format != PixelFormat.Bgra32)
            throw new NotSupportedException($"The render target pixel format is not supported: {target.Format}.");

        _state = new RenderState
        {
            Matrix = ImageMatrix.Identity,
            ClipLeft = 0,
            ClipTop = 0,
            ClipRight = target.Width,
            ClipBottom = target.Height,
        };
    }

    /// <summary>在图像帧上创建画布</summary>
    /// <param name="frame">底层图像帧，画布直接改写其像素缓冲区</param>
    public RenderCanvas(ImageFrame frame) : this(new ImageFrameRenderTarget(frame)) { }
    #endregion

    #region 状态栈
    /// <summary>保存当前变换与裁剪状态</summary>
    public void Save() => _stack.Add(_state);

    /// <summary>恢复到上一次保存的状态；栈为空时忽略</summary>
    public void Restore()
    {
        if (_stack.Count == 0) return;

        _state = _stack[_stack.Count - 1];
        _stack.RemoveAt(_stack.Count - 1);
    }

    /// <summary>恢复到指定深度的状态，深度不小于当前保存数时忽略</summary>
    /// <param name="saveCount">目标状态栈深度</param>
    public void RestoreToCount(Int32 saveCount)
    {
        if (saveCount < 0) saveCount = 0;
        while (_stack.Count > saveCount) Restore();
    }
    #endregion

    #region 变换
    /// <summary>平移当前坐标系</summary>
    /// <param name="dx">X 方向平移量</param>
    /// <param name="dy">Y 方向平移量</param>
    public void Translate(Single dx, Single dy) => SetMatrix(ImageMatrix.CreateTranslation(dx, dy).Multiply(_state.Matrix));

    /// <summary>缩放当前坐标系</summary>
    /// <param name="scaleX">X 方向缩放比例</param>
    /// <param name="scaleY">Y 方向缩放比例</param>
    public void Scale(Single scaleX, Single scaleY) => SetMatrix(ImageMatrix.CreateScale(scaleX, scaleY).Multiply(_state.Matrix));

    /// <summary>旋转当前坐标系</summary>
    /// <param name="degrees">旋转角度，正值顺时针（Y 轴向下）</param>
    public void RotateDegrees(Single degrees) => SetMatrix(ImageMatrix.CreateRotationDegrees(degrees).Multiply(_state.Matrix));

    /// <summary>错切当前坐标系</summary>
    /// <param name="radiansX">X 方向错切弧度，随 Y 偏移</param>
    /// <param name="radiansY">Y 方向错切弧度，随 X 偏移</param>
    public void Skew(Single radiansX, Single radiansY) => SetMatrix(ImageMatrix.CreateSkew(radiansX, radiansY).Multiply(_state.Matrix));

    /// <summary>把指定矩阵串接到当前变换之后（先应用当前变换，再应用参数矩阵）</summary>
    /// <param name="matrix">追加的仿射矩阵</param>
    public void Concat(ImageMatrix matrix) => SetMatrix(matrix.Multiply(_state.Matrix));

    /// <summary>重置变换为单位矩阵，不影响裁剪</summary>
    public void ResetMatrix() => SetMatrix(ImageMatrix.Identity);

    private void SetMatrix(ImageMatrix matrix)
    {
        var state = _state.Clone();
        state.Matrix = matrix;
        _state = state;
    }
    #endregion

    #region 裁剪
    /// <summary>把矩形裁剪区与当前裁剪区求交</summary>
    /// <param name="rect">用户空间矩形，按当前变换映射到设备空间后取包围盒</param>
    /// <remarks>旋转或错切时使用变换后四角的包围盒，属于保守近似；需要精确旋转裁剪时改用 <see cref="ClipPath(ImagePath, ImageFillRule)"/>。</remarks>
    public void ClipRect(ImageRectF rect)
    {
        if (rect.IsEmpty) return;

        var matrix = _state.Matrix;
        matrix.TransformPoint(rect.X, rect.Y, out var x0, out var y0);
        matrix.TransformPoint(rect.Right, rect.Y, out var x1, out var y1);
        matrix.TransformPoint(rect.Right, rect.Bottom, out var x2, out var y2);
        matrix.TransformPoint(rect.X, rect.Bottom, out var x3, out var y3);

        var minX = Math.Min(Math.Min(x0, x1), Math.Min(x2, x3));
        var minY = Math.Min(Math.Min(y0, y1), Math.Min(y2, y3));
        var maxX = Math.Max(Math.Max(x0, x1), Math.Max(x2, x3));
        var maxY = Math.Max(Math.Max(y0, y1), Math.Max(y2, y3));

        ClipDevice(
            (Int32)Math.Floor(minX),
            (Int32)Math.Floor(minY),
            (Int32)Math.Ceiling(maxX),
            (Int32)Math.Ceiling(maxY));
    }

    /// <summary>把路径裁剪区与当前裁剪区求交，路径边缘按覆盖率抗锯齿</summary>
    /// <param name="path">用户空间路径</param>
    /// <param name="fillRule">填充规则，默认非零</param>
    public void ClipPath(ImagePath path, ImageFillRule fillRule = ImageFillRule.NonZero)
    {
        if (path == null) throw new ArgumentNullException(nameof(path));

        var state = _state;
        var contours = path.FlattenContours(state.Matrix, 0.25f);
        if (contours.Length == 0) return;

        var width = Width;
        var mask = new Byte[width * Height];
        var oldMask = state.Mask;
        var left = state.ClipLeft;
        var top = state.ClipTop;
        var right = state.ClipRight;
        var bottom = state.ClipBottom;

        PathRasterizer.Fill(contours, fillRule, left, top, right, bottom, true, (y, x, coverage, offset, count) =>
        {
            var row = y * width;
            for (var i = 0; i < count; i++)
            {
                var value = (Int32)coverage[offset + i];
                if (oldMask != null) value = value * oldMask[row + x + i] / 255;
                if (value > 0) mask[row + x + i] = (Byte)value;
            }
        });

        var clipped = state.Clone();
        clipped.Mask = mask;
        _state = clipped;
    }

    /// <summary>重置裁剪区为整幅画布</summary>
    public void ResetClip()
    {
        var state = _state.Clone();
        state.ClipLeft = 0;
        state.ClipTop = 0;
        state.ClipRight = Width;
        state.ClipBottom = Height;
        state.Mask = null;
        state.ClipsDirty = true;
        _state = state;
    }

    private void ClipDevice(Int32 left, Int32 top, Int32 right, Int32 bottom)
    {
        var state = _state.Clone();
        state.ClipLeft = Math.Max(state.ClipLeft, Math.Max(0, left));
        state.ClipTop = Math.Max(state.ClipTop, Math.Max(0, top));
        state.ClipRight = Math.Min(state.ClipRight, Math.Min(Width, right));
        state.ClipBottom = Math.Min(state.ClipBottom, Math.Min(Height, bottom));
        state.ClipsDirty = true;
        _state = state;
    }

    #region 脏区
    /// <summary>重置脏区为空，表示之前的绘制已提交到目标</summary>
    public void ResetDirty()
    {
        _dirty.Clear();
        _clipDirty.Clear();
    }

    /// <summary>登记一次绘制在设备空间占据的矩形，与当前裁剪区求交后并入脏区</summary>
    /// <param name="left">左边界（含）</param>
    /// <param name="top">上边界（含）</param>
    /// <param name="right">右边界（不含）</param>
    /// <param name="bottom">下边界（不含）</param>
    public void AddDirty(Int32 left, Int32 top, Int32 right, Int32 bottom)
    {
        var state = _state;
        _dirty.Union(left, top, right, bottom, state.ClipLeft, state.ClipTop, state.ClipRight, state.ClipBottom);

        if (!state.ClipsDirty && state.Mask == null) _clipDirty.Union(left, top, right, bottom, state.ClipLeft, state.ClipTop, state.ClipRight, state.ClipBottom);
    }

    private void AddDirty(Int32 left, Int32 top, Int32 right, Int32 bottom, Int32 clipLeft, Int32 clipTop, Int32 clipRight, Int32 clipBottom)
    {
        _dirty.Union(left, top, right, bottom, clipLeft, clipTop, clipRight, clipBottom);

        // 传入了额外裁剪区时该次登记只能保守到该区，不进可重放的裁剪脏区
    }

    /// <summary>用上一次的完整重放结果只覆盖指定脏区</summary>
    /// <param name="replay">用同一批绘制调用重放出来的完整画面，尺寸与格式必须一致</param>
    /// <param name="dirty">本次脏区；为空时整幅复制</param>
    /// <returns>实际复制的区域</returns>
    /// <remarks>
    /// 重放画布不要渲染到目标自身，否则读写同一块像素会互相污染。
    /// 没有路径裁剪时传 <see cref="DirtyRegion"/> 即可；有路径裁剪时用 <see cref="ClipDirtyRegion"/>。
    /// </remarks>
    public ImageRect CopyFrom(ImageFrame replay, RenderDirtyRegion dirty = null)
    {
        if (replay == null) throw new ArgumentNullException(nameof(replay));
        if (replay.Width != Width || replay.Height != Height)
            throw new ArgumentException("Replay frame size does not match the render target.", nameof(replay));
        if (replay.Format != Format)
            throw new ArgumentException("Replay frame pixel format does not match the render target.", nameof(replay));

        var left = 0;
        var top = 0;
        var right = Width;
        var bottom = Height;
        if (dirty != null && !dirty.IsEmpty)
        {
            left = Math.Max(0, dirty.Left);
            top = Math.Max(0, dirty.Top);
            right = Math.Min(Width, dirty.Right);
            bottom = Math.Min(Height, dirty.Bottom);
        }
        if (left >= right || top >= bottom) return default;

        var bpp = Format.GetBytesPerPixel();
        var rowBytes = (right - left) * bpp;
        var stride = _target.Stride;
        var pixels = _target.GetPixelSpan();
        for (var y = top; y < bottom; y++)
        {
            var source = replay.GetRowSpan(y).Slice(left * bpp, rowBytes);
            source.CopyTo(pixels.Slice(y * stride + left * bpp, rowBytes));
        }

        return new ImageRect(left, top, right - left, bottom - top);
    }
    #endregion
    #endregion

    #region 清空
    /// <summary>用指定颜色覆盖整幅画布，忽略当前变换与裁剪</summary>
    /// <param name="color">填充颜色，32 位格式按原样写入 Alpha</param>
    /// <remarks>整幅画布被改写，脏区扩展为整个画布。</remarks>
    public void Clear(ImageColor color)
    {
        _dirty.Union(0, 0, Width, Height);

        var pixels = _target.GetPixelSpan();
        var format = _target.Format;
        var bpp = format.GetBytesPerPixel();
        var rowBytes = Width * bpp;

        for (var y = 0; y < Height; y++)
        {
            var row = pixels.Slice(y * _target.Stride, rowBytes);
            if (bpp == 4)
            {
                var packed = format == PixelFormat.Rgba32
                    ? (UInt32)(color.R | color.G << 8 | color.B << 16 | color.A << 24)
                    : (UInt32)(color.B | color.G << 8 | color.R << 16 | color.A << 24);
                MemoryMarshal.Cast<Byte, UInt32>(row).Fill(packed);
            }
            else if (bpp == 1)
            {
                row.Fill(ImagePixels.ToGray(color.R, color.G, color.B));
            }
            else
            {
                for (var x = 0; x < rowBytes; x += bpp)
                    ImagePixels.Write(row, x, format, color.R, color.G, color.B, color.A);
            }
        }
    }
    #endregion

    #region 内部状态
    private sealed class RenderState
    {
        public ImageMatrix Matrix;
        public Int32 ClipLeft;
        public Int32 ClipTop;
        public Int32 ClipRight;
        public Int32 ClipBottom;
        public Byte[] Mask;
        public Boolean ClipsDirty;

        public RenderState Clone() => new()
        {
            Matrix = Matrix,
            ClipLeft = ClipLeft,
            ClipTop = ClipTop,
            ClipRight = ClipRight,
            ClipBottom = ClipBottom,
            Mask = Mask,
            ClipsDirty = ClipsDirty,
        };
    }
    #endregion
}
