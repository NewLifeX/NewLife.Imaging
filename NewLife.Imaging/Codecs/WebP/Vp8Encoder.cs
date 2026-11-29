using System.Buffers;

namespace NewLife.Imaging.Codecs.WebP;

/// <summary>VP8 有损编码器（关键帧、16×16 DC 预测、4:2:0）</summary>
/// <remarks>
/// 输出单分区关键帧：无分割、无跳过标记、无环路滤波、无概率更新，仅使用 16×16 DC 预测与 8×8 DC 色度预测。
/// 变换与量化按 VP8 规范与解码器逐位对齐；布尔编码器按 RFC 6386 §7.3 实现。
/// </remarks>
internal static class Vp8Encoder
{
    private const Int32 MbSize = 16;

    // VP8 整数 IDCT 的 1D 矩阵（行 = 频率，列 = 空间），其逆为转置除 4
    private static readonly Double[,] IDct =
    {
        { 1, 1.306562965, 1, 0.541196100 },
        { 1, 0.541196100, -1, -1.306562965 },
        { 1, -0.541196100, -1, 1.306562965 },
        { 1, -1.306562965, 1, -0.541196100 },
    };

    /// <summary>把图像帧编码为 WebP 有损文件</summary>
    /// <param name="frame">图像帧</param>
    /// <param name="quality">质量 1~100，越大质量越高</param>
    /// <returns>完整的 WebP 文件字节</returns>
    public static Byte[] Encode(ImageFrame frame, Int32 quality)
    {
        if (frame == null) throw new ArgumentNullException(nameof(frame));
        if (quality < 1) quality = 1;
        if (quality > 100) quality = 100;

        var vp8 = EncodeFrame(frame, quality);

        // RIFF + WEBP + VP8 块
        var size = 4 + 8 + vp8.Length + (vp8.Length & 1);
        var data = new Byte[8 + size];
        data[0] = (Byte)'R';
        data[1] = (Byte)'I';
        data[2] = (Byte)'F';
        data[3] = (Byte)'F';
        WriteLe32(data, 4, size);
        data[8] = (Byte)'W';
        data[9] = (Byte)'E';
        data[10] = (Byte)'B';
        data[11] = (Byte)'P';
        data[12] = (Byte)'V';
        data[13] = (Byte)'P';
        data[14] = (Byte)'8';
        data[15] = (Byte)' ';
        WriteLe32(data, 16, vp8.Length);
        vp8.CopyTo(data, 20);

        return data;
    }

    internal static Byte[] EncodeFrame(ImageFrame frame, Int32 quality)
    {
        var width = frame.Width;
        var height = frame.Height;
        var mbCols = (width + MbSize - 1) / MbSize;
        var mbRows = (height + MbSize - 1) / MbSize;
        var yWidth = mbCols * MbSize;
        var yHeight = mbRows * MbSize;
        var uvWidth = mbCols * 8;
        var uvHeight = mbRows * 8;

        var y = new Byte[yWidth * yHeight];
        var u = new Byte[uvWidth * uvHeight];
        var v = new Byte[uvWidth * uvHeight];
        ToYuv420(frame, y, u, v, yWidth, uvWidth);
        Pad(y, yWidth, yHeight, width, height);
        Pad(u, uvWidth, uvHeight, (width + 1) / 2, (height + 1) / 2);
        Pad(v, uvWidth, uvHeight, (width + 1) / 2, (height + 1) / 2);

        var q = 128 - (quality * 127 / 100);
        var factors = new Factors(q);

        var modes = new Vp8BoolEncoder();
        var coefficients = new Vp8BoolEncoder();
        WriteHeader(modes, q);

        var aboveNz = new Byte[mbCols * 9];
        var leftNz = new Byte[9];
        var reconY = new Byte[yWidth * yHeight];
        var reconU = new Byte[uvWidth * uvHeight];
        var reconV = new Byte[uvWidth * uvHeight];

        var nzY = new Byte[16];
        var nzU = new Byte[4];
        var nzV = new Byte[4];

        for (var mbY = 0; mbY < mbRows; mbY++)
        {
            Array.Clear(leftNz, 0, leftNz.Length);

            for (var mbX = 0; mbX < mbCols; mbX++)
            {
                // 16×16 DC 预测（IntraDc = 0）：写 Y 模式树与 UV 模式
                modes.WriteBit(1, Vp8Tables.KfYModeProb[0]);
                modes.WriteBit(0, Vp8Tables.KfYModeProb[1]);
                modes.WriteBit(0, Vp8Tables.KfYModeProb[2]);
                modes.WriteBit(0, Vp8Tables.KfUvModeProb[0]);

                var x = mbX * MbSize;
                var py = mbY * MbSize;
                EncodeLuma(mbX, x, py, y, reconY, yWidth, factors, coefficients, aboveNz, leftNz, nzY, out var nzY2);

                var cx = mbX * 8;
                var cy = mbY * 8;
                EncodeChroma(mbX, cx, cy, u, reconU, uvWidth, factors, coefficients, aboveNz, leftNz, 4, nzU);
                EncodeChroma(mbX, cx, cy, v, reconV, uvWidth, factors, coefficients, aboveNz, leftNz, 6, nzV);

                // 更新上下文，与解码器 UpdateContexts 对齐
                for (var i = 0; i < 4; i++)
                {
                    aboveNz[mbX * 9 + i] = nzY[12 + i];
                    leftNz[i] = nzY[i * 4 + 3];
                }
                for (var i = 0; i < 2; i++)
                {
                    aboveNz[mbX * 9 + 4 + i] = nzU[2 + i];
                    leftNz[4 + i] = nzU[i * 2 + 1];
                    aboveNz[mbX * 9 + 6 + i] = nzV[2 + i];
                    leftNz[6 + i] = nzV[i * 2 + 1];
                }
                aboveNz[mbX * 9 + 8] = (Byte)(nzY2 ? 1 : 0);
                leftNz[8] = (Byte)(nzY2 ? 1 : 0);
            }
        }

        var modeBytes = modes.Flush();
        var coeffBytes = coefficients.Flush();

        // 帧标签：key_frame=0，version=0，show_frame=1，first_partition_size
        var tag = (modeBytes.Length << 5) | 0x10;
        var data = new Byte[10 + modeBytes.Length + coeffBytes.Length];
        data[0] = (Byte)tag;
        data[1] = (Byte)(tag >> 8);
        data[2] = (Byte)(tag >> 16);
        data[3] = 0x9d;
        data[4] = 0x01;
        data[5] = 0x2a;
        data[6] = (Byte)width;
        data[7] = (Byte)(width >> 8);
        data[8] = (Byte)height;
        data[9] = (Byte)(height >> 8);
        modeBytes.CopyTo(data, 10);
        coeffBytes.CopyTo(data, 10 + modeBytes.Length);

        return data;
    }

    private static void WriteHeader(Vp8BoolEncoder enc, Int32 q)
    {
        enc.WriteBit(0, 128);   // color_space
        enc.WriteBit(0, 128);   // clamping_type
        enc.WriteBit(0, 128);   // segmentation_enabled
        enc.WriteBit(0, 128);   // filter_type
        enc.WriteLiteral(0, 6); // loop_filter_level
        enc.WriteLiteral(0, 3); // sharpness
        enc.WriteBit(0, 128);   // loop_filter_adj_enable
        enc.WriteLiteral(0, 2); // log2_nbr_of_DCT_partitions
        enc.WriteLiteral(q, 7); // y_ac_qi
        for (var i = 0; i < 5; i++) enc.WriteBit(0, 128); // 量化增量均缺省
        enc.WriteBit(0, 128);   // refresh_entropy_probs

        var updates = Vp8Tables.CoeffUpdateProbs;
        for (var i = 0; i < updates.Length; i++) enc.WriteBit(0, updates[i]);

        enc.WriteBit(0, 128);   // mb_no_coeff_skip
    }

    private static void EncodeLuma(Int32 mbX, Int32 x, Int32 y, Byte[] source, Byte[] recon, Int32 stride, Factors factors, Vp8BoolEncoder enc, Byte[] aboveNz, Byte[] leftNz, Byte[] nzY, out Boolean nzY2)
    {
        var dc = PredictDc(source, recon, stride, x, y, 16);
        for (var row = 0; row < 16; row++)
        {
            for (var col = 0; col < 16; col++) recon[(y + row) * stride + x + col] = (Byte)dc;
        }

        var residual = new Int32[16];
        var block = new Int32[16];
        var blocks = new Int32[16][];
        var y2 = new Int32[16];

        for (var i = 0; i < 16; i++)
        {
            var bx = x + (i & 3) * 4;
            var by = y + (i >> 2) * 4;
            for (var row = 0; row < 4; row++)
            {
                for (var col = 0; col < 4; col++) residual[row * 4 + col] = source[(by + row) * stride + bx + col] - dc;
            }

            var coeff = new Int32[16];
            ForwardDct(residual, coeff);
            y2[i] = coeff[0];
            coeff[0] = 0;
            blocks[i] = coeff;
        }

        // 16 个 DC 走 Y2：前向 WHT 后量化，直流系数单独编码
        var wht = new Int32[16];
        ForwardWht(y2, wht);
        var y2q = Quantize(wht, factors.Y2Dc, factors.Y2Ac);
        nzY2 = EncodeBlock(enc, 1, 0, aboveNz[mbX * 9 + 8], leftNz[8], y2q);

        var whtRecon = new Int32[16];
        Dequantize(whtRecon, y2q, factors.Y2Dc, factors.Y2Ac);
        var y2Recon = new Int32[16];
        InverseWht(whtRecon, y2Recon);

        for (var i = 0; i < 16; i++)
        {
            var q = Quantize(blocks[i], factors.Y1Dc, factors.Y1Ac);
            q[0] = 0;
            nzY[i] = (Byte)(EncodeBlock(enc, 0, 1, RowAbove(aboveNz, mbX, i, nzY), ColLeft(leftNz, i, nzY), q) ? 1 : 0);

            var coeff = new Int32[16];
            Dequantize(coeff, q, factors.Y1Dc, factors.Y1Ac);
            coeff[0] = y2Recon[i];
            IdctAdd(recon, stride, x + (i & 3) * 4, y + (i >> 2) * 4, coeff);
        }
    }

    private static void EncodeChroma(Int32 mbX, Int32 x, Int32 y, Byte[] source, Byte[] recon, Int32 stride, Factors factors, Vp8BoolEncoder enc, Byte[] aboveNz, Byte[] leftNz, Int32 slot, Byte[] nz)
    {
        var dc = PredictDc(source, recon, stride, x, y, 8);
        for (var row = 0; row < 8; row++)
        {
            for (var col = 0; col < 8; col++) recon[(y + row) * stride + x + col] = (Byte)dc;
        }

        for (var i = 0; i < 4; i++)
        {
            var bx = x + (i & 1) * 4;
            var by = y + (i >> 1) * 4;
            var residual = new Int32[16];
            for (var row = 0; row < 4; row++)
            {
                for (var col = 0; col < 4; col++) residual[row * 4 + col] = source[(by + row) * stride + bx + col] - dc;
            }

            var coeff = new Int32[16];
            ForwardDct(residual, coeff);
            var q = Quantize(coeff, factors.UvDc, factors.UvAc);

            var above = (i >> 1) == 0 ? aboveNz[mbX * 9 + slot + (i & 1)] : nz[(i >> 1) * 2 + (i & 1) - 2];
            var left = (i & 1) == 0 ? leftNz[slot + (i >> 1)] : nz[i - 1];
            nz[i] = (Byte)(EncodeBlock(enc, 2, 0, above, left, q) ? 1 : 0);

            Dequantize(coeff, q, factors.UvDc, factors.UvAc);
            IdctAdd(recon, stride, bx, by, coeff);
        }
    }

    private static Int32 RowAbove(Byte[] aboveNz, Int32 mbX, Int32 index, Byte[] nz)
    {
        var row = index >> 2;
        var col = index & 3;

        return row == 0 ? aboveNz[mbX * 9 + col] : nz[(row - 1) * 4 + col];
    }

    private static Int32 ColLeft(Byte[] leftNz, Int32 index, Byte[] nz)
    {
        var row = index >> 2;
        var col = index & 3;

        return col == 0 ? leftNz[row] : nz[row * 4 + col - 1];
    }

    private static Int32 PredictDc(Byte[] source, Byte[] recon, Int32 stride, Int32 x, Int32 y, Int32 size)
    {
        if (x == 0 && y == 0) return 128;

        var sum = 0;
        var shift = size == 16 ? 4 : 3;
        if (y == 0)
        {
            for (var i = 0; i < size; i++) sum += Get(recon, stride, x - 1, y + i);
        }
        else if (x == 0)
        {
            for (var i = 0; i < size; i++) sum += Get(recon, stride, x + i, y - 1);
        }
        else
        {
            for (var i = 0; i < size; i++) sum += Get(recon, stride, x - 1, y + i) + Get(recon, stride, x + i, y - 1);
            shift++;
        }

        return (sum + (1 << (shift - 1))) >> shift;
    }

    private static Int32 Get(Byte[] plane, Int32 stride, Int32 x, Int32 y)
    {
        // 与解码器 Plane.Get 一致：无上边时取 127，无左边时取 129
        if (y < 0) return 127;
        if (x < 0) return 129;

        return plane[y * stride + x];
    }

    private static void ForwardDct(Int32[] residual, Int32[] output)
    {
        // C = (I^T * R * I) / 2，与解码器 IDCT 的 1/8 缩放对齐
        var temp = new Double[16];
        for (var v = 0; v < 4; v++)
        {
            for (var y = 0; y < 4; y++)
            {
                var sum = 0.0;
                for (var x = 0; x < 4; x++) sum += IDct[x, v] * residual[y * 4 + x];
                temp[y * 4 + v] = sum;
            }
        }

        for (var u = 0; u < 4; u++)
        {
            for (var v = 0; v < 4; v++)
            {
                var sum = 0.0;
                for (var y = 0; y < 4; y++) sum += IDct[y, u] * temp[y * 4 + v];
                output[u * 4 + v] = (Int32)Math.Round(sum / 2);
            }
        }
    }

    private static void ForwardWht(Int32[] dc, Int32[] output)
    {
        // 逆变换为 H·D·H / 8，故正向为 H·D·H / 2
        var temp = new Int32[16];
        for (var row = 0; row < 4; row++)
        {
            var o = row * 4;
            var x0 = dc[o];
            var x1 = dc[o + 1];
            var x2 = dc[o + 2];
            var x3 = dc[o + 3];
            temp[o] = x0 + x1 + x2 + x3;
            temp[o + 1] = x0 + x1 - x2 - x3;
            temp[o + 2] = x0 - x1 - x2 + x3;
            temp[o + 3] = x0 - x1 + x2 - x3;
        }

        for (var col = 0; col < 4; col++)
        {
            var x0 = temp[col];
            var x1 = temp[4 + col];
            var x2 = temp[8 + col];
            var x3 = temp[12 + col];
            output[col] = (Int32)Math.Round((x0 + x1 + x2 + x3) / 2.0);
            output[4 + col] = (Int32)Math.Round((x0 + x1 - x2 - x3) / 2.0);
            output[8 + col] = (Int32)Math.Round((x0 - x1 - x2 + x3) / 2.0);
            output[12 + col] = (Int32)Math.Round((x0 - x1 + x2 - x3) / 2.0);
        }
    }

    private static Int32[] Quantize(Int32[] coefficients, Int32 dc, Int32 ac)
    {
        var result = new Int32[16];
        for (var i = 0; i < 16; i++)
        {
            var factor = i == 0 ? dc : ac;
            if (factor < 1) factor = 1;
            var value = (Int32)Math.Round((Double)coefficients[i] / factor);
            if (value > 2047) value = 2047;
            if (value < -2047) value = -2047;
            result[i] = value;
        }

        return result;
    }

    private static void Dequantize(Int32[] output, Int32[] coefficients, Int32 dc, Int32 ac)
    {
        for (var i = 0; i < 16; i++) output[i] = coefficients[i] * (i == 0 ? dc : ac);
    }

    private static Boolean EncodeBlock(Vp8BoolEncoder enc, Int32 type, Int32 first, Int32 above, Int32 left, Int32[] coefficients)
    {
        var ctx = above + left;
        var last = -1;
        for (var c = 15; c >= first; c--)
        {
            if (coefficients[Vp8Tables.Zigzag[c]] != 0)
            {
                last = c;
                break;
            }
        }

        if (last < 0)
        {
            enc.WriteBit(0, Vp8Tables.DefaultCoeffProbs[((type * 8 + Vp8Tables.CoeffBands[first]) * 3 + ctx) * 11]);

            return false;
        }

        var lastZero = false;
        for (var c = first; c <= last; c++)
        {
            var p = ((type * 8 + Vp8Tables.CoeffBands[c]) * 3 + ctx) * 11;
            var value = coefficients[Vp8Tables.Zigzag[c]];
            if (!lastZero) enc.WriteBit(1, Vp8Tables.DefaultCoeffProbs[p]);

            if (value == 0)
            {
                WriteToken(enc, p, 0);
                ctx = 0;
                lastZero = true;
            }
            else
            {
                WriteToken(enc, p, Math.Abs(value));
                enc.WriteBit(value < 0 ? 1 : 0, 128);
                ctx = Math.Abs(value) == 1 ? 1 : 2;
                lastZero = false;
            }
        }

        if (last < 15 && !lastZero)
        {
            var p = ((type * 8 + Vp8Tables.CoeffBands[last + 1]) * 3 + ctx) * 11;
            enc.WriteBit(0, Vp8Tables.DefaultCoeffProbs[p]);
        }

        return true;
    }

    /// <summary>按 VP8 令牌树写系数；value 为绝对幅值，0 表示 DCT_0</summary>
    private static void WriteToken(Vp8BoolEncoder enc, Int32 p, Int32 value)
    {
        var probs = Vp8Tables.DefaultCoeffProbs;
        if (value == 0)
        {
            enc.WriteBit(0, probs[p + 1]);

            return;
        }

        var token = value switch
        {
            1 => 2,
            2 => 3,
            3 => 4,
            4 => 5,
            <= 6 => 6,
            <= 10 => 7,
            <= 18 => 8,
            <= 34 => 9,
            <= 66 => 10,
            _ => 11,
        };

        enc.WriteBit(1, probs[p + 1]);
        if (token == 2)
        {
            enc.WriteBit(0, probs[p + 2]);

            return;
        }

        enc.WriteBit(1, probs[p + 2]);
        if (token <= 5)
        {
            enc.WriteBit(0, probs[p + 3]);
            if (token == 3)
            {
                enc.WriteBit(0, probs[p + 4]);
            }
            else
            {
                enc.WriteBit(1, probs[p + 4]);
                enc.WriteBit(token == 5 ? 1 : 0, probs[p + 5]);
            }

            return;
        }
        else
        {
            enc.WriteBit(1, probs[p + 3]);
            if (token <= 7)
            {
                enc.WriteBit(0, probs[p + 6]);
                enc.WriteBit(token == 7 ? 1 : 0, probs[p + 7]);
            }
            else
            {
                enc.WriteBit(1, probs[p + 6]);
                if (token <= 9)
                {
                    enc.WriteBit(0, probs[p + 8]);
                    enc.WriteBit(token == 9 ? 1 : 0, probs[p + 9]);
                }
                else
                {
                    enc.WriteBit(1, probs[p + 8]);
                    enc.WriteBit(token == 11 ? 1 : 0, probs[p + 10]);
                }
            }
        }

        // 附加位：token 6~11 分别对应 1/2/3/4/5/11 位
        var extra = token switch
        {
            6 => value - 5,
            7 => value - 7,
            8 => value - 11,
            9 => value - 19,
            10 => value - 35,
            _ => value - 67,
        };
        WriteBits(enc, extra, Vp8Tables.CatProbs[token - 6]);
    }

    private static void WriteBits(Vp8BoolEncoder enc, Int32 value, Byte[] probs)
    {
        for (var i = probs.Length - 1; i >= 0; i--) enc.WriteBit((value >> i) & 1, probs[probs.Length - 1 - i]);
    }

    private static void ToYuv420(ImageFrame frame, Byte[] y, Byte[] u, Byte[] v, Int32 yWidth, Int32 uvWidth)
    {
        var width = frame.Width;
        var height = frame.Height;
        var row = new Byte[width * 4];
        for (var rowIndex = 0; rowIndex < height; rowIndex++)
        {
            ImageFrameRgb.ReadRowRgba(frame, rowIndex, row);
            var offset = rowIndex * yWidth;
            for (var x = 0; x < width; x++)
            {
                var i = x * 4;
                // BT.601 有限范围：与解码器的反变换常数配套
                y[offset + x] = (Byte)Clamp(((66 * row[i] + 129 * row[i + 1] + 25 * row[i + 2] + 128) >> 8) + 16);
            }
        }

        var uvHeight = (height + 1) / 2;
        var uvWidthActual = (width + 1) / 2;
        for (var cy = 0; cy < uvHeight; cy++)
        {
            for (var cx = 0; cx < uvWidthActual; cx++)
            {
                var sumR = 0;
                var sumG = 0;
                var sumB = 0;
                var count = 0;
                for (var dy = 0; dy < 2; dy++)
                {
                    var sy = cy * 2 + dy;
                    if (sy >= height) continue;
                    ImageFrameRgb.ReadRowRgba(frame, sy, row);
                    for (var dx = 0; dx < 2; dx++)
                    {
                        var sx = cx * 2 + dx;
                        if (sx >= width) continue;
                        sumR += row[sx * 4];
                        sumG += row[sx * 4 + 1];
                        sumB += row[sx * 4 + 2];
                        count++;
                    }
                }

                var averageR = sumR / count;
                var averageG = sumG / count;
                var averageB = sumB / count;
                u[cy * uvWidth + cx] = (Byte)Clamp(((-38 * averageR - 74 * averageG + 112 * averageB + 128) >> 8) + 128);
                v[cy * uvWidth + cx] = (Byte)Clamp(((112 * averageR - 94 * averageG - 18 * averageB + 128) >> 8) + 128);
            }
        }
    }

    private static void Pad(Byte[] plane, Int32 stride, Int32 rows, Int32 width, Int32 height)
    {
        for (var y = 0; y < height; y++)
        {
            var value = plane[y * stride + width - 1];
            for (var x = width; x < stride; x++) plane[y * stride + x] = value;
        }

        var source = (height - 1) * stride;
        for (var y = height; y < rows; y++) Buffer.BlockCopy(plane, source, plane, y * stride, stride);
    }

    private static Int32 Clamp(Int32 value) => value < 0 ? 0 : value > 255 ? 255 : value;

    private static void WriteLe32(Byte[] data, Int32 offset, Int32 value)
    {
        data[offset] = (Byte)value;
        data[offset + 1] = (Byte)(value >> 8);
        data[offset + 2] = (Byte)(value >> 16);
        data[offset + 3] = (Byte)(value >> 24);
    }

    private struct Factors
    {
        public Int32 Y1Dc;
        public Int32 Y1Ac;
        public Int32 Y2Dc;
        public Int32 Y2Ac;
        public Int32 UvDc;
        public Int32 UvAc;

        public Factors(Int32 q)
        {
            Y1Dc = Dc(q);
            Y1Ac = Ac(q);
            Y2Dc = Dc(q) * 2;
            Y2Ac = Math.Max(8, Ac(q) * 155 / 100);
            UvDc = Math.Min(132, Dc(q));
            UvAc = Ac(q);
        }

        private static Int32 Dc(Int32 q) => Vp8Tables.DcQLookup[q < 0 ? 0 : q > 127 ? 127 : q];

        private static Int32 Ac(Int32 q) => Vp8Tables.AcQLookup[q < 0 ? 0 : q > 127 ? 127 : q];
    }

    /// <summary>与解码器一致的 4×4 反变换并叠加预测</summary>
    private static void IdctAdd(Byte[] plane, Int32 stride, Int32 x, Int32 y, Int32[] input)
    {
        var onlyDc = true;
        for (var i = 1; i < 16; i++)
        {
            if (input[i] != 0)
            {
                onlyDc = false;
                break;
            }
        }

        if (onlyDc)
        {
            var dc = (input[0] + 4) >> 3;
            for (var row = 0; row < 4; row++)
            {
                for (var col = 0; col < 4; col++) plane[(y + row) * stride + x + col] = (Byte)Clamp255(plane[(y + row) * stride + x + col] + dc);
            }

            return;
        }

        Span<Int32> temp = stackalloc Int32[16];
        for (var i = 0; i < 4; i++)
        {
            var a1 = input[i] + input[i + 8];
            var b1 = input[i] - input[i + 8];
            var temp1 = input[i + 4] * 35468 >> 16;
            var temp2 = input[i + 12] + (input[i + 12] * 20091 >> 16);
            var c1 = temp1 - temp2;
            temp1 = input[i + 4] + (input[i + 4] * 20091 >> 16);
            temp2 = input[i + 12] * 35468 >> 16;
            var d1 = temp1 + temp2;

            temp[i] = a1 + d1;
            temp[i + 4] = b1 + c1;
            temp[i + 8] = b1 - c1;
            temp[i + 12] = a1 - d1;
        }

        for (var i = 0; i < 4; i++)
        {
            var o = i * 4;
            var a1 = temp[o] + temp[o + 2];
            var b1 = temp[o] - temp[o + 2];
            var temp1 = temp[o + 1] * 35468 >> 16;
            var temp2 = temp[o + 3] + (temp[o + 3] * 20091 >> 16);
            var c1 = temp1 - temp2;
            temp1 = temp[o + 1] + (temp[o + 1] * 20091 >> 16);
            temp2 = temp[o + 3] * 35468 >> 16;
            var d1 = temp1 + temp2;

            var row = (y + i) * stride + x;
            plane[row] = (Byte)Clamp255(plane[row] + ((a1 + d1 + 4) >> 3));
            plane[row + 1] = (Byte)Clamp255(plane[row + 1] + ((b1 + c1 + 4) >> 3));
            plane[row + 2] = (Byte)Clamp255(plane[row + 2] + ((b1 - c1 + 4) >> 3));
            plane[row + 3] = (Byte)Clamp255(plane[row + 3] + ((a1 - d1 + 4) >> 3));
        }
    }

    private static void InverseWht(Int32[] input, Int32[] output)
    {
        for (var i = 0; i < 4; i++)
        {
            var a1 = input[i] + input[i + 12];
            var b1 = input[i + 4] + input[i + 8];
            var c1 = input[i + 4] - input[i + 8];
            var d1 = input[i] - input[i + 12];

            output[i] = a1 + b1;
            output[i + 4] = c1 + d1;
            output[i + 8] = a1 - b1;
            output[i + 12] = d1 - c1;
        }

        for (var i = 0; i < 4; i++)
        {
            var o = i * 4;
            var a1 = output[o] + output[o + 3];
            var b1 = output[o + 1] + output[o + 2];
            var c1 = output[o + 1] - output[o + 2];
            var d1 = output[o] - output[o + 3];

            output[o] = (a1 + b1 + 3) >> 3;
            output[o + 1] = (c1 + d1 + 3) >> 3;
            output[o + 2] = (a1 - b1 + 3) >> 3;
            output[o + 3] = (d1 - c1 + 3) >> 3;
        }
    }

    private static Int32 Clamp255(Int32 value) => value < 0 ? 0 : value > 255 ? 255 : value;
}

/// <summary>VP8 布尔编码器，按 RFC 6386 §7.3 实现</summary>
internal sealed class Vp8BoolEncoder
{
    private readonly List<Byte> _output = [];
    private UInt32 _range = 255;
    private UInt32 _bottom;
    private Int32 _bitCount = 24;

    /// <summary>写入一个布尔值</summary>
    /// <param name="bit">0 或 1</param>
    /// <param name="probability">取 0 的概率（0~255）</param>
    public void WriteBit(Int32 bit, Int32 probability)
    {
        var split = 1 + (((_range - 1) * (UInt32)probability) >> 8);
        if (bit != 0)
        {
            _bottom += split;
            _range -= split;
        }
        else
        {
            _range = split;
        }

        while (_range < 128)
        {
            _range <<= 1;
            if ((_bottom & 0x80000000u) != 0) AddOne();
            _bottom <<= 1;

            if (--_bitCount == 0)
            {
                _output.Add((Byte)(_bottom >> 24));
                _bottom &= 0xFFFFFF;
                _bitCount = 8;
            }
        }
    }

    /// <summary>写入定长字面量（高位在前）</summary>
    /// <param name="value">数值</param>
    /// <param name="bits">位数</param>
    public void WriteLiteral(Int32 value, Int32 bits)
    {
        for (var i = bits - 1; i >= 0; i--) WriteBit((value >> i) & 1, 128);
    }

    /// <summary>冲刷并返回编码结果</summary>
    /// <returns>分区字节</returns>
    public Byte[] Flush()
    {
        var count = _bitCount;
        var value = _bottom;
        if ((value & (1u << (32 - count))) != 0) AddOne();
        value <<= count & 7;
        count >>= 3;
        while (--count >= 0) value <<= 8;

        count = 4;
        while (--count >= 0)
        {
            _output.Add((Byte)(value >> 24));
            value <<= 8;
        }

        return _output.ToArray();
    }

    private void AddOne()
    {
        var index = _output.Count - 1;
        while (index >= 0 && _output[index] == 255)
        {
            _output[index] = 0;
            index--;
        }
        if (index >= 0) _output[index]++;
    }
}
