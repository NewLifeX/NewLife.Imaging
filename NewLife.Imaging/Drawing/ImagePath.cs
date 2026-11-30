namespace NewLife.Imaging.Drawing;

/// <summary>路径填充规则</summary>
public enum ImageFillRule
{
    /// <summary>非零环绕数规则，路径方向决定内外，为默认规则</summary>
    NonZero = 0,

    /// <summary>奇偶规则，射线与路径交叉次数的奇偶决定内外</summary>
    EvenOdd = 1
}

/// <summary>二维仿射矩阵</summary>
/// <remarks>
/// 采用行向量约定：<c>[x y 1] × M</c>，字段顺序与 System.Drawing 一致。
/// 通过静态工厂方法创建平移、缩放、旋转与错切，再用 <see cref="Multiply"/> 依次组合。
/// </remarks>
public readonly struct ImageMatrix
{
    #region 属性
    /// <summary>第一行第一列，X 方向缩放与旋转分量</summary>
    public Single M11 { get; }

    /// <summary>第一行第二列，Y 方向随 X 的错切与旋转分量</summary>
    public Single M12 { get; }

    /// <summary>第二行第一列，X 方向随 Y 的错切与旋转分量</summary>
    public Single M21 { get; }

    /// <summary>第二行第二列，Y 方向缩放与旋转分量</summary>
    public Single M22 { get; }

    /// <summary>X 方向平移量</summary>
    public Single OffsetX { get; }

    /// <summary>Y 方向平移量</summary>
    public Single OffsetY { get; }
    #endregion

    #region 构造
    /// <summary>用六个分量创建仿射矩阵</summary>
    /// <param name="m11">第一行第一列</param>
    /// <param name="m12">第一行第二列</param>
    /// <param name="m21">第二行第一列</param>
    /// <param name="m22">第二行第二列</param>
    /// <param name="offsetX">X 方向平移量</param>
    /// <param name="offsetY">Y 方向平移量</param>
    public ImageMatrix(Single m11, Single m12, Single m21, Single m22, Single offsetX, Single offsetY)
    {
        M11 = m11;
        M12 = m12;
        M21 = m21;
        M22 = m22;
        OffsetX = offsetX;
        OffsetY = offsetY;
    }
    #endregion

    #region 工厂
    /// <summary>单位矩阵</summary>
    public static ImageMatrix Identity => new(1, 0, 0, 1, 0, 0);

    /// <summary>是否为单位矩阵</summary>
    public Boolean IsIdentity => M11 == 1 && M12 == 0 && M21 == 0 && M22 == 1 && OffsetX == 0 && OffsetY == 0;

    /// <summary>创建平移矩阵</summary>
    /// <param name="offsetX">X 方向平移量</param>
    /// <param name="offsetY">Y 方向平移量</param>
    /// <returns>平移矩阵</returns>
    public static ImageMatrix CreateTranslation(Single offsetX, Single offsetY) => new(1, 0, 0, 1, offsetX, offsetY);

    /// <summary>创建缩放矩阵</summary>
    /// <param name="scaleX">X 方向缩放比例</param>
    /// <param name="scaleY">Y 方向缩放比例</param>
    /// <returns>缩放矩阵</returns>
    public static ImageMatrix CreateScale(Single scaleX, Single scaleY) => new(scaleX, 0, 0, scaleY, 0, 0);

    /// <summary>创建旋转矩阵</summary>
    /// <param name="radians">旋转弧度，正值顺时针（Y 轴向下）</param>
    /// <returns>旋转矩阵</returns>
    public static ImageMatrix CreateRotation(Single radians)
    {
        var cos = (Single)Math.Cos(radians);
        var sin = (Single)Math.Sin(radians);

        return new ImageMatrix(cos, sin, -sin, cos, 0, 0);
    }

    /// <summary>创建旋转矩阵</summary>
    /// <param name="degrees">旋转角度，正值顺时针（Y 轴向下）</param>
    /// <returns>旋转矩阵</returns>
    public static ImageMatrix CreateRotationDegrees(Single degrees) => CreateRotation(degrees * (Single)Math.PI / 180);

    /// <summary>创建错切矩阵</summary>
    /// <param name="radiansX">X 方向错切弧度，随 Y 偏移</param>
    /// <param name="radiansY">Y 方向错切弧度，随 X 偏移</param>
    /// <returns>错切矩阵</returns>
    public static ImageMatrix CreateSkew(Single radiansX, Single radiansY) =>
        new(1, (Single)Math.Tan(radiansY), (Single)Math.Tan(radiansX), 1, 0, 0);
    #endregion

    #region 组合与变换
    /// <summary>组合变换：先应用当前矩阵，再应用参数矩阵</summary>
    /// <param name="matrix">后应用的矩阵</param>
    /// <returns>组合后的矩阵</returns>
    public ImageMatrix Multiply(ImageMatrix matrix) => new(
        M11 * matrix.M11 + M12 * matrix.M21,
        M11 * matrix.M12 + M12 * matrix.M22,
        M21 * matrix.M11 + M22 * matrix.M21,
        M21 * matrix.M12 + M22 * matrix.M22,
        OffsetX * matrix.M11 + OffsetY * matrix.M21 + matrix.OffsetX,
        OffsetX * matrix.M12 + OffsetY * matrix.M22 + matrix.OffsetY);

    /// <summary>变换坐标</summary>
    /// <param name="x">X 坐标</param>
    /// <param name="y">Y 坐标</param>
    /// <param name="resultX">变换后的 X 坐标</param>
    /// <param name="resultY">变换后的 Y 坐标</param>
    public void TransformPoint(Single x, Single y, out Single resultX, out Single resultY)
    {
        resultX = x * M11 + y * M21 + OffsetX;
        resultY = x * M12 + y * M22 + OffsetY;
    }

    /// <summary>尝试求逆矩阵</summary>
    /// <param name="inverse">逆矩阵</param>
    /// <returns>矩阵可逆时返回 true，奇异矩阵返回 false</returns>
    public Boolean TryInvert(out ImageMatrix inverse)
    {
        var determinant = M11 * M22 - M12 * M21;
        if (Math.Abs(determinant) < 1e-6f)
        {
            inverse = Identity;

            return false;
        }

        var scale = 1 / determinant;
        inverse = new ImageMatrix(
            M22 * scale,
            -M12 * scale,
            -M21 * scale,
            M11 * scale,
            (OffsetY * M21 - OffsetX * M22) * scale,
            (OffsetX * M12 - OffsetY * M11) * scale);

        return true;
    }
    #endregion
}

/// <summary>二维浮点坐标点</summary>
public readonly struct ImagePointF : IEquatable<ImagePointF>
{
    /// <summary>X 坐标</summary>
    public Single X { get; }

    /// <summary>Y 坐标</summary>
    public Single Y { get; }

    /// <summary>创建坐标点</summary>
    /// <param name="x">X 坐标</param>
    /// <param name="y">Y 坐标</param>
    public ImagePointF(Single x, Single y)
    {
        X = x;
        Y = y;
    }

    /// <summary>判断坐标是否相同</summary>
    /// <param name="other">另一个坐标点</param>
    /// <returns>坐标完全相同时返回 true</returns>
    public Boolean Equals(ImagePointF other) => X.Equals(other.X) && Y.Equals(other.Y);

    /// <inheritdoc/>
    public override Boolean Equals(Object obj) => obj is ImagePointF other && Equals(other);

    /// <inheritdoc/>
    public override Int32 GetHashCode() => X.GetHashCode() ^ (Y.GetHashCode() << 2);

    /// <inheritdoc/>
    public override String ToString() => $"({X}, {Y})";
}

/// <summary>矢量路径，支持直线、二次与三次贝塞尔曲线</summary>
/// <remarks>
/// 路径只描述几何，不持有画布；填充时由 <see cref="ImageCanvas.FillPath(ImagePath, ImageColor, ImageFillRule)"/> 转成像素。
/// 曲线在填充或描边前按容差自适应折线化，不引入完整的 2D 矢量引擎与字体排版。
/// </remarks>
public sealed class ImagePath
{
    #region 内部结构
    private enum CommandType : Byte
    {
        MoveTo = 0,
        LineTo = 1,
        QuadTo = 2,
        CubicTo = 3,
        Close = 4
    }

    private readonly struct Command
    {
        public readonly CommandType Type;
        public readonly Single X1;
        public readonly Single Y1;
        public readonly Single X2;
        public readonly Single Y2;
        public readonly Single X3;
        public readonly Single Y3;

        public Command(CommandType type, Single x1, Single y1, Single x2, Single y2, Single x3, Single y3)
        {
            Type = type;
            X1 = x1;
            Y1 = y1;
            X2 = x2;
            Y2 = y2;
            X3 = x3;
            Y3 = y3;
        }
    }

    private readonly List<Command> _commands = [];
    #endregion

    #region 属性
    /// <summary>当前命令数量</summary>
    public Int32 CommandCount => _commands.Count;
    #endregion

    #region 构建
    /// <summary>清空所有命令</summary>
    public void Reset() => _commands.Clear();

    /// <summary>移动到新子路径起点，不产生绘制</summary>
    /// <param name="x">X 坐标</param>
    /// <param name="y">Y 坐标</param>
    public void MoveTo(Single x, Single y) => _commands.Add(new Command(CommandType.MoveTo, x, y, 0, 0, 0, 0));

    /// <summary>追加直线段</summary>
    /// <param name="x">终点 X 坐标</param>
    /// <param name="y">终点 Y 坐标</param>
    public void LineTo(Single x, Single y) => _commands.Add(new Command(CommandType.LineTo, x, y, 0, 0, 0, 0));

    /// <summary>追加二次贝塞尔曲线</summary>
    /// <param name="controlX">控制点 X 坐标</param>
    /// <param name="controlY">控制点 Y 坐标</param>
    /// <param name="x">终点 X 坐标</param>
    /// <param name="y">终点 Y 坐标</param>
    public void QuadTo(Single controlX, Single controlY, Single x, Single y) =>
        _commands.Add(new Command(CommandType.QuadTo, controlX, controlY, x, y, 0, 0));

    /// <summary>追加三次贝塞尔曲线</summary>
    /// <param name="control1X">第一个控制点 X 坐标</param>
    /// <param name="control1Y">第一个控制点 Y 坐标</param>
    /// <param name="control2X">第二个控制点 X 坐标</param>
    /// <param name="control2Y">第二个控制点 Y 坐标</param>
    /// <param name="x">终点 X 坐标</param>
    /// <param name="y">终点 Y 坐标</param>
    public void CubicTo(Single control1X, Single control1Y, Single control2X, Single control2Y, Single x, Single y) =>
        _commands.Add(new Command(CommandType.CubicTo, control1X, control1Y, control2X, control2Y, x, y));

    /// <summary>闭合当前子路径</summary>
    public void Close() => _commands.Add(new Command(CommandType.Close, 0, 0, 0, 0, 0, 0));

    /// <summary>追加矩形子路径</summary>
    /// <param name="x">左上角 X 坐标</param>
    /// <param name="y">左上角 Y 坐标</param>
    /// <param name="width">宽度</param>
    /// <param name="height">高度</param>
    public void AddRectangle(Single x, Single y, Single width, Single height)
    {
        MoveTo(x, y);
        LineTo(x + width, y);
        LineTo(x + width, y + height);
        LineTo(x, y + height);
        Close();
    }

    /// <summary>追加椭圆子路径，用四段三次贝塞尔近似</summary>
    /// <param name="centerX">中心 X 坐标</param>
    /// <param name="centerY">中心 Y 坐标</param>
    /// <param name="radiusX">X 方向半径</param>
    /// <param name="radiusY">Y 方向半径</param>
    public void AddEllipse(Single centerX, Single centerY, Single radiusX, Single radiusY)
    {
        if (radiusX <= 0 || radiusY <= 0) return;

        // 四分之一圆弧的控制点系数
        const Single kappa = 0.55228475f;
        var cx = radiusX * kappa;
        var cy = radiusY * kappa;

        MoveTo(centerX + radiusX, centerY);
        CubicTo(centerX + radiusX, centerY + cy, centerX + cx, centerY + radiusY, centerX, centerY + radiusY);
        CubicTo(centerX - cx, centerY + radiusY, centerX - radiusX, centerY + cy, centerX - radiusX, centerY);
        CubicTo(centerX - radiusX, centerY - cy, centerX - cx, centerY - radiusY, centerX, centerY - radiusY);
        CubicTo(centerX + cx, centerY - radiusY, centerX + radiusX, centerY - cy, centerX + radiusX, centerY);
        Close();
    }
    #endregion

    #region 折线化
    /// <summary>按容差折线化为一条轮廓</summary>
    /// <param name="tolerance">最大弦高误差（像素），建议 0.1~1，过小会显著增加顶点数</param>
    /// <returns>折线顶点，按命令顺序拼接所有子路径，不重复闭合点</returns>
    public ImagePointF[] Flatten(Single tolerance = 0.25f) => Flatten(ImageMatrix.Identity, tolerance);

    /// <summary>按容差折线化为一条轮廓</summary>
    /// <param name="transform">先应用到控制点的仿射变换</param>
    /// <param name="tolerance">最大弦高误差（像素），建议 0.1~1，过小会显著增加顶点数</param>
    /// <returns>折线顶点，按命令顺序拼接所有子路径，不重复闭合点</returns>
    public ImagePointF[] Flatten(ImageMatrix transform, Single tolerance = 0.25f)
    {
        var contours = FlattenContours(transform, tolerance);
        if (contours.Length == 0) return [];
        if (contours.Length == 1) return contours[0];

        var count = 0;
        foreach (var contour in contours) count += contour.Length;

        var points = new ImagePointF[count];
        var offset = 0;
        foreach (var contour in contours)
        {
            Array.Copy(contour, 0, points, offset, contour.Length);
            offset += contour.Length;
        }

        return points;
    }

    /// <summary>按容差折线化为多条闭合轮廓</summary>
    /// <param name="tolerance">最大弦高误差（像素），建议 0.1~1，过小会显著增加顶点数</param>
    /// <returns>每条子路径一个顶点数组，不重复闭合点</returns>
    public ImagePointF[][] FlattenContours(Single tolerance = 0.25f) => FlattenContours(ImageMatrix.Identity, tolerance);

    /// <summary>按容差折线化为多条闭合轮廓</summary>
    /// <param name="transform">先应用到控制点的仿射变换</param>
    /// <param name="tolerance">最大弦高误差（像素），建议 0.1~1，过小会显著增加顶点数</param>
    /// <returns>每条子路径一个顶点数组，不重复闭合点</returns>
    public ImagePointF[][] FlattenContours(ImageMatrix transform, Single tolerance = 0.25f) =>
        FlattenContours(transform, tolerance, out _);

    /// <summary>按容差折线化为多条轮廓，并返回每条轮廓是否显式闭合</summary>
    /// <param name="transform">先应用到控制点的仿射变换</param>
    /// <param name="tolerance">最大弦高误差（像素）</param>
    /// <param name="closed">每条轮廓是否以 Close 命令结束</param>
    /// <returns>每条子路径一个顶点数组，不重复闭合点</returns>
    internal ImagePointF[][] FlattenContours(ImageMatrix transform, Single tolerance, out Boolean[] closed)
    {
        if (tolerance < 0.05f) tolerance = 0.05f;
        if (tolerance > 16) tolerance = 16;

        var contours = new List<ImagePointF[]>();
        var closures = new List<Boolean>();
        List<ImagePointF> points = null;
        var x = 0f;
        var y = 0f;
        var startX = 0f;
        var startY = 0f;

        foreach (var command in _commands)
        {
            switch (command.Type)
            {
                case CommandType.MoveTo:
                    FlushContour(contours, closures, points, false);
                    transform.TransformPoint(command.X1, command.Y1, out x, out y);
                    startX = x;
                    startY = y;
                    points = [new ImagePointF(x, y)];
                    break;

                case CommandType.LineTo:
                    if (points == null)
                    {
                        points = [new ImagePointF(x, y)];
                        startX = x;
                        startY = y;
                    }
                    transform.TransformPoint(command.X1, command.Y1, out x, out y);
                    AddPoint(points, x, y);
                    break;

                case CommandType.QuadTo:
                    if (points == null)
                    {
                        points = [new ImagePointF(x, y)];
                        startX = x;
                        startY = y;
                    }
                    transform.TransformPoint(command.X1, command.Y1, out var qx, out var qy);
                    transform.TransformPoint(command.X2, command.Y2, out var qex, out var qey);
                    FlattenQuad(points, new ImagePointF(x, y), new ImagePointF(qx, qy), new ImagePointF(qex, qey), tolerance, 0);
                    x = qex;
                    y = qey;
                    break;

                case CommandType.CubicTo:
                    if (points == null)
                    {
                        points = [new ImagePointF(x, y)];
                        startX = x;
                        startY = y;
                    }
                    transform.TransformPoint(command.X1, command.Y1, out var c1x, out var c1y);
                    transform.TransformPoint(command.X2, command.Y2, out var c2x, out var c2y);
                    transform.TransformPoint(command.X3, command.Y3, out var cex, out var cey);
                    FlattenCubic(points, new ImagePointF(x, y), new ImagePointF(c1x, c1y), new ImagePointF(c2x, c2y), new ImagePointF(cex, cey), tolerance, 0);
                    x = cex;
                    y = cey;
                    break;

                case CommandType.Close:
                    if (points != null) FlushContour(contours, closures, points, true);
                    points = null;
                    x = startX;
                    y = startY;
                    break;
            }
        }

        FlushContour(contours, closures, points, false);

        closed = closures.ToArray();

        return contours.ToArray();
    }

    private static void FlushContour(List<ImagePointF[]> contours, List<Boolean> closures, List<ImagePointF> points, Boolean closed)
    {
        if (points == null || points.Count < 2) return;

        contours.Add(points.ToArray());
        closures.Add(closed);
    }

    private static void AddPoint(List<ImagePointF> points, Single x, Single y)
    {
        var last = points[points.Count - 1];
        if (last.X == x && last.Y == y) return;

        points.Add(new ImagePointF(x, y));
    }

    private static void FlattenQuad(List<ImagePointF> points, ImagePointF p0, ImagePointF control, ImagePointF p1, Single tolerance, Int32 depth)
    {
        if (depth >= 16 || DistanceToLine(control, p0, p1) <= tolerance)
        {
            AddPoint(points, p1.X, p1.Y);
            return;
        }

        var p01 = Midpoint(p0, control);
        var p11 = Midpoint(control, p1);
        var mid = Midpoint(p01, p11);

        FlattenQuad(points, p0, p01, mid, tolerance, depth + 1);
        FlattenQuad(points, mid, p11, p1, tolerance, depth + 1);
    }

    private static void FlattenCubic(List<ImagePointF> points, ImagePointF p0, ImagePointF control1, ImagePointF control2, ImagePointF p1, Single tolerance, Int32 depth)
    {
        var flatness = Math.Max(DistanceToLine(control1, p0, p1), DistanceToLine(control2, p0, p1));
        if (depth >= 16 || flatness <= tolerance)
        {
            AddPoint(points, p1.X, p1.Y);
            return;
        }

        var p01 = Midpoint(p0, control1);
        var p12 = Midpoint(control1, control2);
        var p23 = Midpoint(control2, p1);
        var p012 = Midpoint(p01, p12);
        var p123 = Midpoint(p12, p23);
        var mid = Midpoint(p012, p123);

        FlattenCubic(points, p0, p01, p012, mid, tolerance, depth + 1);
        FlattenCubic(points, mid, p123, p23, p1, tolerance, depth + 1);
    }

    private static ImagePointF Midpoint(ImagePointF a, ImagePointF b) => new((a.X + b.X) / 2, (a.Y + b.Y) / 2);

    private static Single DistanceToLine(ImagePointF point, ImagePointF start, ImagePointF end)
    {
        var dx = end.X - start.X;
        var dy = end.Y - start.Y;
        var length = (Single)Math.Sqrt(dx * dx + dy * dy);
        if (length <= 1e-6f)
        {
            dx = point.X - start.X;
            dy = point.Y - start.Y;

            return (Single)Math.Sqrt(dx * dx + dy * dy);
        }

        return Math.Abs((point.X - start.X) * dy - (point.Y - start.Y) * dx) / length;
    }
    #endregion

    #region 包围盒
    /// <summary>获取路径包围盒</summary>
    /// <returns>最小 X、最小 Y、宽度与高度；空路径返回全零</returns>
    public (Single X, Single Y, Single Width, Single Height) GetBounds() => GetBounds(ImageMatrix.Identity);

    /// <summary>获取变换后的路径包围盒</summary>
    /// <param name="transform">应用的仿射变换</param>
    /// <returns>最小 X、最小 Y、宽度与高度；空路径返回全零</returns>
    public (Single X, Single Y, Single Width, Single Height) GetBounds(ImageMatrix transform)
    {
        var contours = FlattenContours(transform, 0.5f);
        if (contours.Length == 0) return (0, 0, 0, 0);

        var minX = Single.MaxValue;
        var minY = Single.MaxValue;
        var maxX = Single.MinValue;
        var maxY = Single.MinValue;
        foreach (var contour in contours)
        {
            foreach (var point in contour)
            {
                if (point.X < minX) minX = point.X;
                if (point.Y < minY) minY = point.Y;
                if (point.X > maxX) maxX = point.X;
                if (point.Y > maxY) maxY = point.Y;
            }
        }

        return (minX, minY, maxX - minX, maxY - minY);
    }
    #endregion
}
