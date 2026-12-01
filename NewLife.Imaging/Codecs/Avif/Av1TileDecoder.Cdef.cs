namespace NewLife.Imaging.Codecs.Avif;

/// <summary>AV1 CDEF 去振铃滤波</summary>
internal sealed partial class Av1TileDecoder
{
    #region 常量
    private static readonly Int32[] _cdefDivTable = [0, 840, 420, 280, 210, 168, 140, 120, 105];
    private static readonly Int32[,,] _cdefDirections = new Int32[8, 2, 2]
    {
        { { -1, 1 }, { -2, 2 } },
        { { 0, 1 }, { -1, 2 } },
        { { 0, 1 }, { 0, 2 } },
        { { 0, 1 }, { 1, 2 } },
        { { 1, 1 }, { 2, 2 } },
        { { 1, 0 }, { 2, 1 } },
        { { 1, 0 }, { 2, 0 } },
        { { 1, 0 }, { 2, -1 } },
    };
    private static readonly Int32[,,] _cdefUvDir = new Int32[2, 2, 8]
    {
        { { 0, 1, 2, 3, 4, 5, 6, 7 }, { 1, 2, 2, 2, 3, 4, 6, 0 } },
        { { 7, 0, 2, 4, 5, 6, 6, 6 }, { 0, 1, 2, 3, 4, 5, 6, 7 } },
    };
    private static readonly Int32[,] _cdefPriTaps = new Int32[2, 2] { { 4, 2 }, { 3, 3 } };
    private static readonly Int32[,] _cdefSecTaps = new Int32[2, 2] { { 2, 1 }, { 2, 1 } };

    private const Int32 CdefBlockSize4 = 16;
    #endregion

    #region 入口
    /// <summary>对整个帧应用 CDEF 滤波</summary>
    public void ApplyCdef()
    {
        if (!_sequence.EnableCdef || _frame.CodedLossless) return;

        var numPlanes = _sequence.Monochrome ? 1 : PlaneCount;
        var cdefFrame = new Int32[PlaneCount][];
        for (var plane = 0; plane < numPlanes; plane++)
        {
            cdefFrame[plane] = new Int32[_planeWidths[plane] * _planeHeights[plane]];
            Array.Copy(_planes[plane], cdefFrame[plane], cdefFrame[plane].Length);
        }

        for (var r = 0; r < _frame.MiRows; r += 2)
        {
            for (var c = 0; c < _frame.MiCols; c += 2)
            {
                var baseR = r & ~(CdefBlockSize4 - 1);
                var baseC = c & ~(CdefBlockSize4 - 1);
                var idx = _cdefIndices[baseR * _frame.MiCols + baseC];
                if (idx < 0) continue;

                var skip = _skips[r * _frame.MiCols + c]
                    && _skips[Math.Min(r + 1, _frame.MiRows - 1) * _frame.MiCols + c]
                    && _skips[r * _frame.MiCols + Math.Min(c + 1, _frame.MiCols - 1)]
                    && _skips[Math.Min(r + 1, _frame.MiRows - 1) * _frame.MiCols + Math.Min(c + 1, _frame.MiCols - 1)];
                if (skip) continue;

                var (yDir, variance) = CdefDirection(r, c);
                var coeffShift = _sequence.BitDepth - 8;

                var priStr = GetCdefValue(_frame.CdefYPri, idx) << coeffShift;
                var secStr = GetCdefValue(_frame.CdefYSec, idx) << coeffShift;
                var dir = priStr == 0 ? 0 : yDir;
                var varShift = variance >> 6;
                var varStr = varShift != 0 ? Math.Min(FloorLog2(varShift), 12) : 0;
                if (variance != 0) priStr = (priStr * (4 + varStr) + 8) >> 4;
                else priStr = 0;

                CdefFilter(0, r, c, priStr, secStr, _frame.CdefDamping + coeffShift, dir, cdefFrame);

                if (numPlanes == 1) continue;

                priStr = GetCdefValue(_frame.CdefUvPri, idx) << coeffShift;
                secStr = GetCdefValue(_frame.CdefUvSec, idx) << coeffShift;
                dir = priStr == 0 ? 0 : _cdefUvDir[_sequence.SubsamplingX, _sequence.SubsamplingY, yDir];
                var damping = _frame.CdefDamping + coeffShift - 1;
                CdefFilter(1, r, c, priStr, secStr, damping, dir, cdefFrame);
                CdefFilter(2, r, c, priStr, secStr, damping, dir, cdefFrame);
            }
        }

        for (var plane = 0; plane < numPlanes; plane++) Array.Copy(cdefFrame[plane], _planes[plane], cdefFrame[plane].Length);
    }

    private static Int32 GetCdefValue(Int32[] values, Int32 index) =>
        values == null || values.Length == 0 ? 0 : values[Math.Min(index, values.Length - 1)];
    #endregion

    #region 方向检测
    private (Int32 Dir, Int32 Var) CdefDirection(Int32 r, Int32 c)
    {
        var partial = new Int32[8, 15];
        var x0 = c * MiSizeSamples;
        var y0 = r * MiSizeSamples;
        var bitDepth = _sequence.BitDepth;
        var width = _planeWidths[0];
        var height = _planeHeights[0];

        for (var i = 0; i < 8; i++)
        {
            for (var j = 0; j < 8; j++)
            {
                var py = Math.Min(y0 + i, height - 1);
                var px = Math.Min(x0 + j, width - 1);
                var x = (_planes[0][py * width + px] >> (bitDepth - 8)) - 128;
                partial[0, i + j] += x;
                partial[1, i + j / 2] += x;
                partial[2, i] += x;
                partial[3, 3 + i - j / 2] += x;
                partial[4, 7 + i - j] += x;
                partial[5, 3 - i / 2 + j] += x;
                partial[6, j] += x;
                partial[7, i / 2 + j] += x;
            }
        }

        var cost = new Int32[8];
        var div = _cdefDivTable;
        for (var i = 0; i < 8; i++)
        {
            cost[2] += partial[2, i] * partial[2, i];
            cost[6] += partial[6, i] * partial[6, i];
        }
        cost[2] *= div[8];
        cost[6] *= div[8];

        for (var i = 0; i < 7; i++)
        {
            cost[0] += (partial[0, i] * partial[0, i] + partial[0, 14 - i] * partial[0, 14 - i]) * div[i + 1];
            cost[4] += (partial[4, i] * partial[4, i] + partial[4, 14 - i] * partial[4, 14 - i]) * div[i + 1];
        }
        cost[0] += partial[0, 7] * partial[0, 7] * div[8];
        cost[4] += partial[4, 7] * partial[4, 7] * div[8];

        for (var i = 1; i < 8; i += 2)
        {
            for (var j = 0; j < 5; j++) cost[i] += partial[i, 3 + j] * partial[i, 3 + j];
            cost[i] *= div[8];
            for (var j = 0; j < 3; j++)
            {
                cost[i] += (partial[i, j] * partial[i, j] + partial[i, 10 - j] * partial[i, 10 - j]) * div[2 * j + 2];
            }
        }

        var bestCost = 0;
        var yDir = 0;
        for (var i = 0; i < 8; i++)
        {
            if (cost[i] > bestCost)
            {
                bestCost = cost[i];
                yDir = i;
            }
        }

        var variance = (bestCost - cost[(yDir + 4) & 7]) >> 10;
        return (yDir, variance);
    }
    #endregion

    #region 滤波
    private void CdefFilter(Int32 plane, Int32 r, Int32 c, Int32 priStr, Int32 secStr, Int32 damping, Int32 dir, Int32[][] cdefFrame)
    {
        var subX = plane > 0 ? _sequence.SubsamplingX : 0;
        var subY = plane > 0 ? _sequence.SubsamplingY : 0;
        var coeffShift = _sequence.BitDepth - 8;

        var x0 = (c * MiSizeSamples) >> subX;
        var y0 = (r * MiSizeSamples) >> subY;
        var w = 8 >> subX;
        var h = 8 >> subY;
        var width = _planeWidths[plane];
        var height = _planeHeights[plane];
        var source = _planes[plane];
        var target = cdefFrame[plane];
        var tapIndex = (priStr >> coeffShift) & 1;

        for (var i = 0; i < h; i++)
        {
            for (var j = 0; j < w; j++)
            {
                var x = source[(y0 + i) * width + x0 + j];
                var max = x;
                var min = x;
                var sum = 0;

                for (var k = 0; k < 2; k++)
                {
                    for (var sign = -1; sign <= 1; sign += 2)
                    {
                        var p = CdefGetAt(plane, x0, y0, i, j, dir, k, sign, subX, subY, width, height, out var available);
                        if (available)
                        {
                            sum += _cdefPriTaps[tapIndex, k] * Constrain(p - x, priStr, damping);
                            if (p > max) max = p;
                            if (p < min) min = p;
                        }

                        for (var dirOff = -2; dirOff <= 2; dirOff += 4)
                        {
                            var s = CdefGetAt(plane, x0, y0, i, j, (dir + dirOff) & 7, k, sign, subX, subY, width, height, out var available2);
                            if (available2)
                            {
                                sum += _cdefSecTaps[tapIndex, k] * Constrain(s - x, secStr, damping);
                                if (s > max) max = s;
                                if (s < min) min = s;
                            }
                        }
                    }
                }

                var value = x + ((8 + sum - (sum < 0 ? 1 : 0)) >> 4);
                target[(y0 + i) * width + x0 + j] = Clip3(min, max, value);
            }
        }
    }

    private Int32 CdefGetAt(Int32 plane, Int32 x0, Int32 y0, Int32 i, Int32 j, Int32 dir, Int32 k, Int32 sign,
        Int32 subX, Int32 subY, Int32 width, Int32 height, out Boolean available)
    {
        var y = y0 + i + sign * _cdefDirections[dir, k, 0];
        var x = x0 + j + sign * _cdefDirections[dir, k, 1];

        var candidateR = (y << subY) >> 2;
        var candidateC = (x << subX) >> 2;
        if (candidateC < 0 || candidateC >= _frame.MiCols || candidateR < 0 || candidateR >= _frame.MiRows)
        {
            available = false;
            return 0;
        }

        available = true;
        return y >= 0 && y < height && x >= 0 && x < width ? _planes[plane][y * width + x] : 0;
    }

    private static Int32 Constrain(Int32 diff, Int32 threshold, Int32 damping)
    {
        if (threshold == 0) return 0;

        var dampingAdj = Math.Max(0, damping - FloorLog2(threshold));
        var sign = diff < 0 ? -1 : 1;
        return sign * Clip3(0, Math.Abs(diff), threshold - (Math.Abs(diff) >> dampingAdj));
    }

    private static Int32 FloorLog2(Int32 x)
    {
        var result = 0;
        while (x > 1)
        {
            x >>= 1;
            result++;
        }

        return result;
    }
    #endregion
}
