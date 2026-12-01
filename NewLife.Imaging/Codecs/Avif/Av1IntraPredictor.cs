namespace NewLife.Imaging.Codecs.Avif;

/// <summary>AV1 帧内预测（对应规范 7.11.2）</summary>
/// <remarks>
/// 边缘样本用带偏移的数组存放：索引 i 对应 AboveRow[i-1] / LeftCol[i-1]，偏移量为 4，
/// 以容纳方向预测上采样时写到的 -2 位置。所有取整与钳位按规范 7.11.2 执行。
/// </remarks>
internal static class Av1IntraPredictor
{
    #region 常量
    private const Int32 EdgeOffset = 4;
    private const Int32 IntraEdgeTaps = 5;
    private const Int32 AngleStep = 3;

    /// <summary>方向模式对应的基准角度</summary>
    private static readonly Int32[] _modeToAngle = [0, 90, 180, 45, 135, 113, 157, 203, 67, 0, 0, 0, 0];

    /// <summary>方向模式对应的角度（带角度增量）</summary>
    /// <param name="mode">模式</param>
    /// <param name="angleDelta">角度增量</param>
    /// <returns>角度</returns>
    public static Int32 ModeToAngle(Int32 mode, Int32 angleDelta) => _modeToAngle[mode] + angleDelta * AngleStep;

    /// <summary>平滑预测的权重</summary>
    private static readonly Int32[][] _smoothWeights =
    [
        [255, 149, 85, 64],
        [255, 197, 146, 105, 73, 50, 37, 32],
        [
            255, 225, 196, 170, 145, 123, 102, 84, 68, 54, 43, 33, 26, 20, 17, 16,
        ],
        [
            255, 240, 225, 210, 196, 182, 169, 157, 145, 133, 122, 111, 101, 92, 83, 74,
            66, 59, 52, 45, 39, 34, 29, 25, 21, 17, 14, 12, 10, 9, 8, 8,
        ],
        [
            255, 248, 240, 233, 225, 218, 210, 203, 196, 189, 182, 176, 169, 163, 156, 150,
            144, 138, 133, 127, 121, 116, 111, 106, 101, 96, 91, 86, 82, 77, 73, 69,
            65, 61, 57, 54, 50, 47, 44, 41, 38, 35, 32, 29, 27, 25, 22, 20,
            18, 16, 15, 13, 12, 10, 9, 8, 7, 6, 6, 5, 5, 4, 4, 4,
        ],
    ];

    /// <summary>边缘滤波核</summary>
    private static readonly Int32[] _intraEdgeKernel =
    [
        0, 4, 8, 4, 0,
        0, 5, 6, 5, 0,
        2, 4, 4, 4, 2,
    ];
    #endregion

    #region 预测入口
    /// <summary>对一个变换块做帧内预测，结果直接写入平面缓冲</summary>
    /// <param name="plane">平面缓冲，紧密排列</param>
    /// <param name="width">平面宽</param>
    /// <param name="height">平面高</param>
    /// <param name="x">变换块左上角列</param>
    /// <param name="y">变换块左上角行</param>
    /// <param name="haveLeft">左侧有可用样本</param>
    /// <param name="haveAbove">上方有可用样本</param>
    /// <param name="haveAboveRight">右上方有可用样本</param>
    /// <param name="haveBelowLeft">左下方有可用样本</param>
    /// <param name="mode">帧内模式</param>
    /// <param name="txW">变换块宽</param>
    /// <param name="txH">变换块高</param>
    /// <param name="bitDepth">位深</param>
    /// <param name="angleDelta">角度增量</param>
    /// <param name="enableEdgeFilter">序列头是否启用帧内边缘滤波</param>
    /// <param name="filterType">边缘滤波强度类型（相邻是否平滑）</param>
    /// <param name="useFilterIntra">是否使用滤波帧内</param>
    /// <param name="filterIntraMode">滤波帧内模式</param>
    public static void Predict(Int32[] plane, Int32 width, Int32 height, Int32 x, Int32 y,
        Boolean haveLeft, Boolean haveAbove, Boolean haveAboveRight, Boolean haveBelowLeft,
        Int32 mode, Int32 txW, Int32 txH, Int32 bitDepth, Int32 angleDelta,
        Boolean enableEdgeFilter, Boolean filterType, Boolean useFilterIntra, Int32 filterIntraMode)
    {
        var maxX = width - 1;
        var maxY = height - 1;
        var w = txW;
        var h = txH;
        var above = new Int32[2 * (w + h) + 8];
        var left = new Int32[2 * (w + h) + 8];

        BuildEdges(plane, width, x, y, w, h, haveLeft, haveAbove, haveAboveRight, haveBelowLeft, maxX, maxY, bitDepth, above, left);

        if (useFilterIntra)
        {
            PredictFilterIntra(plane, width, x, y, above, left, filterIntraMode, w, h, bitDepth);
        }
        else if (Av1IntraMode.IsDirectional(mode))
        {
            PredictDirectional(plane, width, above, left, x, y, haveLeft, haveAbove, mode, angleDelta,
                w, h, maxX, maxY, bitDepth, enableEdgeFilter, filterType);
        }
        else if (mode is Av1IntraMode.SmoothPred or Av1IntraMode.SmoothVPred or Av1IntraMode.SmoothHPred)
        {
            PredictSmooth(plane, width, x, y, above, left, mode, w, h);
        }
        else if (mode == Av1IntraMode.DcPred)
        {
            PredictDc(plane, width, x, y, above, left, haveLeft, haveAbove, w, h, bitDepth);
        }
        else
        {
            PredictPaeth(plane, width, x, y, above, left, w, h);
        }
    }

    private static void BuildEdges(Int32[] plane, Int32 width, Int32 x, Int32 y, Int32 w, Int32 h,
        Boolean haveLeft, Boolean haveAbove, Boolean haveAboveRight, Boolean haveBelowLeft,
        Int32 maxX, Int32 maxY, Int32 bitDepth, Int32[] above, Int32[] left)
    {
        for (var i = 0; i < w + h; i++)
        {
            if (!haveAbove && haveLeft)
                above[EdgeOffset + i] = plane[y * width + x - 1];
            else if (!haveAbove)
                above[EdgeOffset + i] = (1 << (bitDepth - 1)) - 1;
            else
            {
                var limit = Math.Min(maxX, x + (haveAboveRight ? 2 * w : w) - 1);
                var px = Math.Min(limit, x + i);
                above[EdgeOffset + i] = plane[(y - 1) * width + px];
            }

            if (!haveLeft && haveAbove)
                left[EdgeOffset + i] = plane[(y - 1) * width + x];
            else if (!haveLeft)
                left[EdgeOffset + i] = (1 << (bitDepth - 1)) + 1;
            else
            {
                var limit = Math.Min(maxY, y + (haveBelowLeft ? 2 * h : h) - 1);
                var py = Math.Min(limit, y + i);
                left[EdgeOffset + i] = plane[py * width + x - 1];
            }
        }

        Int32 corner;
        if (haveAbove && haveLeft)
            corner = plane[(y - 1) * width + x - 1];
        else if (haveAbove)
            corner = plane[(y - 1) * width + x];
        else if (haveLeft)
            corner = plane[y * width + x - 1];
        else
            corner = 1 << (bitDepth - 1);

        above[EdgeOffset - 1] = corner;
        left[EdgeOffset - 1] = corner;
    }
    #endregion

    #region 各预测方式
    private static void PredictPaeth(Int32[] plane, Int32 width, Int32 x, Int32 y, Int32[] above, Int32[] left, Int32 w, Int32 h)
    {
        var topLeft = above[EdgeOffset - 1];
        for (var i = 0; i < h; i++)
        {
            var leftValue = left[EdgeOffset + i];
            for (var j = 0; j < w; j++)
            {
                var top = above[EdgeOffset + j];
                var baseValue = top + leftValue - topLeft;
                var pLeft = Math.Abs(baseValue - leftValue);
                var pTop = Math.Abs(baseValue - top);
                var pTopLeft = Math.Abs(baseValue - topLeft);

                plane[(y + i) * width + x + j] = pLeft <= pTop && pLeft <= pTopLeft ? leftValue : pTop <= pTopLeft ? top : topLeft;
            }
        }
    }

    private static void PredictDc(Int32[] plane, Int32 width, Int32 x, Int32 y, Int32[] above, Int32[] left,
        Boolean haveLeft, Boolean haveAbove, Int32 w, Int32 h, Int32 bitDepth)
    {
        Int32 value;
        if (haveLeft && haveAbove)
        {
            var sum = 0;
            for (var k = 0; k < h; k++) sum += left[EdgeOffset + k];
            for (var k = 0; k < w; k++) sum += above[EdgeOffset + k];
            sum += (w + h) >> 1;
            value = sum / (w + h);
        }
        else if (haveLeft)
        {
            var sum = 0;
            for (var k = 0; k < h; k++) sum += left[EdgeOffset + k];
            value = Clip1((sum + (h >> 1)) >> FloorLog2(h), bitDepth);
        }
        else if (haveAbove)
        {
            var sum = 0;
            for (var k = 0; k < w; k++) sum += above[EdgeOffset + k];
            value = Clip1((sum + (w >> 1)) >> FloorLog2(w), bitDepth);
        }
        else
        {
            value = 1 << (bitDepth - 1);
        }

        for (var i = 0; i < h; i++)
        {
            for (var j = 0; j < w; j++) plane[(y + i) * width + x + j] = value;
        }
    }

    private static void PredictSmooth(Int32[] plane, Int32 width, Int32 x, Int32 y, Int32[] above, Int32[] left, Int32 mode, Int32 w, Int32 h)
    {
        if (mode == Av1IntraMode.SmoothPred)
        {
            var weightsX = _smoothWeights[FloorLog2(w) - 2];
            var weightsY = _smoothWeights[FloorLog2(h) - 2];
            for (var i = 0; i < h; i++)
            {
                for (var j = 0; j < w; j++)
                {
                    var smooth = weightsY[i] * above[EdgeOffset + j]
                        + (256 - weightsY[i]) * left[EdgeOffset + h - 1]
                        + weightsX[j] * left[EdgeOffset + i]
                        + (256 - weightsX[j]) * above[EdgeOffset + w - 1];
                    plane[(y + i) * width + x + j] = Av1Transforms.Round2(smooth, 9);
                }
            }
        }
        else if (mode == Av1IntraMode.SmoothVPred)
        {
            var weights = _smoothWeights[FloorLog2(h) - 2];
            for (var i = 0; i < h; i++)
            {
                for (var j = 0; j < w; j++)
                {
                    var smooth = weights[i] * above[EdgeOffset + j] + (256 - weights[i]) * left[EdgeOffset + h - 1];
                    plane[(y + i) * width + x + j] = Av1Transforms.Round2(smooth, 8);
                }
            }
        }
        else
        {
            var weights = _smoothWeights[FloorLog2(w) - 2];
            for (var i = 0; i < h; i++)
            {
                for (var j = 0; j < w; j++)
                {
                    var smooth = weights[j] * left[EdgeOffset + i] + (256 - weights[j]) * above[EdgeOffset + w - 1];
                    plane[(y + i) * width + x + j] = Av1Transforms.Round2(smooth, 8);
                }
            }
        }
    }

    private static void PredictFilterIntra(Int32[] plane, Int32 width, Int32 x, Int32 y, Int32[] above, Int32[] left, Int32 filterMode, Int32 w, Int32 h, Int32 bitDepth)
    {
        var w4 = w >> 2;
        var h2 = h >> 1;
        var p = new Int32[7];
        var pred = new Int32[w * h];

        for (var i2 = 0; i2 < h2; i2++)
        {
            for (var j4 = 0; j4 < w4; j4++)
            {
                for (var i = 0; i < 7; i++)
                {
                    if (i < 5)
                    {
                        if (i2 == 0)
                            p[i] = above[EdgeOffset + (j4 << 2) + i - 1];
                        else if (j4 == 0 && i == 0)
                            p[i] = left[EdgeOffset + (i2 << 1) - 1];
                        else
                            p[i] = pred[((i2 << 1) - 1) * w + (j4 << 2) + i - 1];
                    }
                    else if (j4 == 0)
                        p[i] = left[EdgeOffset + (i2 << 1) + i - 5];
                    else
                        p[i] = pred[((i2 << 1) + i - 5) * w + (j4 << 2) - 1];
                }

                for (var i1 = 0; i1 < 2; i1++)
                {
                    for (var j1 = 0; j1 < 4; j1++)
                    {
                        var pr = 0;
                        for (var i = 0; i < 7; i++) pr += Av1BlockGeometry.IntraFilterTap(filterMode, (i1 << 2) + j1, i) * p[i];
                        pred[((i2 << 1) + i1) * w + (j4 << 2) + j1] = Clip1(Av1Transforms.Round2(pr, 4), bitDepth);
                    }
                }
            }
        }

        for (var i = 0; i < h; i++)
        {
            for (var j = 0; j < w; j++) plane[(y + i) * width + x + j] = pred[i * w + j];
        }
    }

    private static void PredictDirectional(Int32[] plane, Int32 width, Int32[] above, Int32[] left, Int32 x, Int32 y,
        Boolean haveLeft, Boolean haveAbove, Int32 mode, Int32 angleDelta,
        Int32 w, Int32 h, Int32 maxX, Int32 maxY, Int32 bitDepth, Boolean enableEdgeFilter, Boolean filterType)
    {
        var pAngle = ModeToAngle(mode, angleDelta);
        var upsampleAbove = false;
        var upsampleLeft = false;

        if (enableEdgeFilter && pAngle != 90 && pAngle != 180)
        {
            if (pAngle > 90 && pAngle < 180 && w + h >= 24)
            {
                var s = left[EdgeOffset + 0] * 5 + above[EdgeOffset - 1] * 6 + above[EdgeOffset + 0] * 5;
                var corner = Av1Transforms.Round2(s, 4);
                left[EdgeOffset - 1] = corner;
                above[EdgeOffset - 1] = corner;
            }

            if (haveAbove)
            {
                var strength = EdgeStrength(w, h, filterType, pAngle - 90);
                var numPx = Math.Min(w, maxX - x + 1) + (pAngle < 90 ? h : 0) + 1;
                FilterEdge(above, numPx, strength);
            }

            if (haveLeft)
            {
                var strength = EdgeStrength(w, h, filterType, pAngle - 180);
                var numPx = Math.Min(h, maxY - y + 1) + (pAngle > 180 ? w : 0) + 1;
                FilterEdge(left, numPx, strength);
            }

            upsampleAbove = ShouldUpsample(w, h, filterType, pAngle - 90);
            if (upsampleAbove) UpsampleEdge(above, w + (pAngle < 90 ? h : 0), bitDepth);

            upsampleLeft = ShouldUpsample(w, h, filterType, pAngle - 180);
            if (upsampleLeft) UpsampleEdge(left, h + (pAngle > 180 ? w : 0), bitDepth);
        }

        if (pAngle < 90)
        {
            var dx = Av1BlockGeometry.DrIntraDerivative(pAngle);
            var maxBaseX = (w + h - 1) << (upsampleAbove ? 1 : 0);
            for (var i = 0; i < h; i++)
            {
                for (var j = 0; j < w; j++)
                {
                    var idx = (i + 1) * dx;
                    var baseIndex = (idx >> (6 - (upsampleAbove ? 1 : 0))) + (j << (upsampleAbove ? 1 : 0));
                    var shift = ((idx << (upsampleAbove ? 1 : 0)) >> 1) & 0x1F;
                    plane[(y + i) * width + x + j] = baseIndex < maxBaseX
                        ? Av1Transforms.Round2(above[EdgeOffset + baseIndex] * (32 - shift) + above[EdgeOffset + baseIndex + 1] * shift, 5)
                        : above[EdgeOffset + maxBaseX];
                }
            }
        }
        else if (pAngle > 90 && pAngle < 180)
        {
            var dx = Av1BlockGeometry.DrIntraDerivative(180 - pAngle);
            var dy = Av1BlockGeometry.DrIntraDerivative(pAngle - 90);
            var up = upsampleAbove ? 1 : 0;
            var upLeft = upsampleLeft ? 1 : 0;
            for (var i = 0; i < h; i++)
            {
                for (var j = 0; j < w; j++)
                {
                    var idx = (j << 6) - (i + 1) * dx;
                    var baseIndex = idx >> (6 - up);
                    if (baseIndex >= -(1 << up))
                    {
                        var shift = ((idx << up) >> 1) & 0x1F;
                        plane[(y + i) * width + x + j] = Av1Transforms.Round2(above[EdgeOffset + baseIndex] * (32 - shift) + above[EdgeOffset + baseIndex + 1] * shift, 5);
                    }
                    else
                    {
                        var idx2 = (i << 6) - (j + 1) * dy;
                        var base2 = idx2 >> (6 - upLeft);
                        var shift2 = ((idx2 << upLeft) >> 1) & 0x1F;
                        plane[(y + i) * width + x + j] = Av1Transforms.Round2(left[EdgeOffset + base2] * (32 - shift2) + left[EdgeOffset + base2 + 1] * shift2, 5);
                    }
                }
            }
        }
        else if (pAngle > 180)
        {
            var dy = Av1BlockGeometry.DrIntraDerivative(270 - pAngle);
            var up = upsampleLeft ? 1 : 0;
            for (var i = 0; i < h; i++)
            {
                for (var j = 0; j < w; j++)
                {
                    var idx = (j + 1) * dy;
                    var baseIndex = (idx >> (6 - up)) + (i << up);
                    var shift = ((idx << up) >> 1) & 0x1F;
                    plane[(y + i) * width + x + j] = Av1Transforms.Round2(left[EdgeOffset + baseIndex] * (32 - shift) + left[EdgeOffset + baseIndex + 1] * shift, 5);
                }
            }
        }
        else if (pAngle == 90)
        {
            for (var i = 0; i < h; i++)
            {
                for (var j = 0; j < w; j++) plane[(y + i) * width + x + j] = above[EdgeOffset + j];
            }
        }
        else
        {
            for (var i = 0; i < h; i++)
            {
                for (var j = 0; j < w; j++) plane[(y + i) * width + x + j] = left[EdgeOffset + i];
            }
        }
    }
    #endregion

    #region 边缘滤波与上采样
    private static Int32 EdgeStrength(Int32 w, Int32 h, Boolean filterType, Int32 delta)
    {
        var d = Math.Abs(delta);
        var blkWh = w + h;
        var strength = 0;
        if (!filterType)
        {
            if (blkWh <= 8)
            {
                if (d >= 56) strength = 1;
            }
            else if (blkWh <= 12)
            {
                if (d >= 40) strength = 1;
            }
            else if (blkWh <= 16)
            {
                if (d >= 40) strength = 1;
            }
            else if (blkWh <= 24)
            {
                if (d >= 8) strength = 1;
                if (d >= 16) strength = 2;
                if (d >= 32) strength = 3;
            }
            else if (blkWh <= 32)
            {
                strength = 1;
                if (d >= 4) strength = 2;
                if (d >= 32) strength = 3;
            }
            else
            {
                strength = 3;
            }
        }
        else
        {
            if (blkWh <= 8)
            {
                if (d >= 40) strength = 1;
                if (d >= 64) strength = 2;
            }
            else if (blkWh <= 16)
            {
                if (d >= 20) strength = 1;
                if (d >= 48) strength = 2;
            }
            else if (blkWh <= 24)
            {
                if (d >= 4) strength = 3;
            }
            else
            {
                strength = 3;
            }
        }

        return strength;
    }

    private static Boolean ShouldUpsample(Int32 w, Int32 h, Boolean filterType, Int32 delta)
    {
        var d = Math.Abs(delta);
        if (d <= 0 || d >= 40) return false;

        return filterType ? w + h <= 8 : w + h <= 16;
    }

    private static void FilterEdge(Int32[] edge, Int32 size, Int32 strength)
    {
        if (strength == 0) return;

        var copy = new Int32[size];
        for (var i = 0; i < size; i++) copy[i] = edge[EdgeOffset + i - 1];

        for (var i = 1; i < size; i++)
        {
            var s = 0;
            for (var j = 0; j < IntraEdgeTaps; j++)
            {
                var k = i - 2 + j;
                if (k < 0) k = 0;
                else if (k > size - 1) k = size - 1;
                s += _intraEdgeKernel[(strength - 1) * IntraEdgeTaps + j] * copy[k];
            }

            edge[EdgeOffset + i - 1] = (s + 8) >> 4;
        }

    }

    private static void UpsampleEdge(Int32[] buf, Int32 numPx, Int32 bitDepth)
    {
        var dup = new Int32[numPx + 3];
        dup[0] = buf[EdgeOffset - 1];
        for (var i = -1; i < numPx; i++) dup[i + 2] = buf[EdgeOffset + i];
        dup[numPx + 2] = buf[EdgeOffset + numPx - 1];

        buf[EdgeOffset - 2] = dup[0];
        for (var i = 0; i < numPx; i++)
        {
            var s = -dup[i] + 9 * dup[i + 1] + 9 * dup[i + 2] - dup[i + 3];
            s = Clip1(Av1Transforms.Round2(s, 4), bitDepth);
            buf[EdgeOffset + 2 * i - 1] = s;
            buf[EdgeOffset + 2 * i] = dup[i + 2];
        }
    }
    #endregion

    /// <summary>CFL 诊断（临时）</summary>

    #region CFL
    /// <summary>色度从亮度预测（规范 7.11.5）</summary>
    /// <param name="chroma">色度平面缓冲</param>
    /// <param name="stride">色度平面跨度</param>
    /// <param name="luma">亮度平面缓冲</param>
    /// <param name="lumaStride">亮度平面跨度</param>
    /// <param name="x">起始列</param>
    /// <param name="y">起始行</param>
    /// <param name="maxLumaW">亮度块右边界（不含）</param>
    /// <param name="maxLumaH">亮度块下边界（不含）</param>
    /// <param name="subX">水平子采样</param>
    /// <param name="subY">垂直子采样</param>
    /// <param name="txW">变换块宽</param>
    /// <param name="txH">变换块高</param>
    /// <param name="alpha">缩放系数</param>
    /// <param name="bitDepth">位深</param>
    public static void PredictCfl(Int32[] chroma, Int32 stride, Int32[] luma, Int32 lumaStride, Int32 x, Int32 y,
        Int32 maxLumaW, Int32 maxLumaH, Int32 subX, Int32 subY, Int32 txW, Int32 txH, Int32 alpha, Int32 bitDepth)
    {
        var l = new Int32[txW * txH];
        var lumaAvg = 0;
        var lumaXMin = 0;
        var lumaYMin = 0;
        for (var i = 0; i < txH; i++)
        {
            var lumaY = (y + i) << subY;
            lumaY = Math.Min(lumaY, maxLumaH - (1 << subY));
            if (lumaY < lumaYMin) lumaY = lumaYMin;
            for (var j = 0; j < txW; j++)
            {
                var lumaX = (x + j) << subX;
                lumaX = Math.Min(lumaX, maxLumaW - (1 << subX));
                if (lumaX < lumaXMin) lumaX = lumaXMin;

                var t = 0;
                for (var dy = 0; dy <= subY; dy++)
                {
                    for (var dx = 0; dx <= subX; dx++) t += luma[(lumaY + dy) * lumaStride + lumaX + dx];
                }

                var v = t << (3 - subX - subY);
                l[i * txW + j] = v;
                lumaAvg += v;
            }
        }

        lumaAvg = Av1Transforms.Round2(lumaAvg, FloorLog2(txW) + FloorLog2(txH));

        for (var i = 0; i < txH; i++)
        {
            for (var j = 0; j < txW; j++)
            {
                var dc = chroma[(y + i) * stride + x + j];
                var scaledLuma = Round2Signed(alpha * (l[i * txW + j] - lumaAvg), 6);
                chroma[(y + i) * stride + x + j] = Clip1(dc + scaledLuma, bitDepth);
            }
        }
    }

    private static Int32 Round2Signed(Int32 value, Int32 bits) => value >= 0 ? Av1Transforms.Round2(value, bits) : -Av1Transforms.Round2(-value, bits);
    #endregion

    #region 辅助
    /// <summary>按位深钳位到 [0, 2^bitDepth-1]</summary>
    /// <param name="value">输入值</param>
    /// <param name="bitDepth">位深</param>
    /// <returns>钳位结果</returns>
    public static Int32 Clip1(Int32 value, Int32 bitDepth)
    {
        var max = (1 << bitDepth) - 1;

        return value < 0 ? 0 : value > max ? max : value;
    }

    private static Int32 FloorLog2(Int32 value)
    {
        var result = 0;
        while (value >= 2)
        {
            value >>= 1;
            result++;
        }

        return result;
    }
    #endregion
}





