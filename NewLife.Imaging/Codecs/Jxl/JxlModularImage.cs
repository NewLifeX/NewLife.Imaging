namespace NewLife.Imaging.Codecs.Jxl;

/// <summary>JPEG XL 模块化变换参数</summary>
internal sealed class JxlTransform
{
    /// <summary>变换编号：0 = RCT，1 = 调色板，2 = Squeeze</summary>
    public Int32 Id;

    /// <summary>起始通道</summary>
    public Int32 BeginChannel;

    /// <summary>RCT 类型，0~41</summary>
    public Int32 RctType;

    /// <summary>调色板通道数与颜色数</summary>
    public Int32 NumChannels, NumColors, NumDeltas, Predictor;

    /// <summary>Squeeze 参数</summary>
    public List<(Boolean Horizontal, Boolean InPlace, Int32 BeginChannel, Int32 NumChannels)> Squeezes = [];
}

/// <summary>JPEG XL 模块化通道</summary>
internal sealed class JxlChannel
{
    /// <summary>通道宽度</summary>
    public Int32 Width;

    /// <summary>通道高度</summary>
    public Int32 Height;

    /// <summary>水平降采样位移</summary>
    public Int32 HShift;

    /// <summary>垂直降采样位移</summary>
    public Int32 VShift;

    /// <summary>像素数据，行优先</summary>
    public Int32[] Data;

    /// <summary>按尺寸创建通道</summary>
    /// <param name="width">宽度</param>
    /// <param name="height">高度</param>
    /// <param name="hShift">水平位移</param>
    /// <param name="vShift">垂直位移</param>
    /// <returns>通道</returns>
    /// <exception cref="InvalidDataException">尺寸非法或样本数会溢出数组长度</exception>
    public static JxlChannel Create(Int32 width, Int32 height, Int32 hShift = 0, Int32 vShift = 0) => new()
    {
        Width = width,
        Height = height,
        HShift = hShift,
        VShift = vShift,
        Data = new Int32[ImageDecodeLimits.EnsureSamples(width, height, 1, "JPEG XL")],
    };
}

/// <summary>JPEG XL 模块化图像（含变换声明与逆变换）</summary>
/// <remarks>
/// 变换的读法与 libjxl <c>Transform::VisitFields</c> 一致；Squeeze 按 <c>MetaSqueeze</c> 展开通道结构，
/// 逆变换按 <c>InvRCT</c> / <c>InvSqueeze</c>（含 <c>SmoothTendency</c> 预测）/ <c>InvPalette</c> 实现。
/// </remarks>
internal sealed class JxlModularImage
{
    /// <summary>通道列表，前 <see cref="MetaChannels"/> 个为元通道</summary>
    public List<JxlChannel> Channels { get; } = [];

    /// <summary>元通道数量</summary>
    public Int32 MetaChannels;

    /// <summary>变换列表（按应用顺序）</summary>
    public List<JxlTransform> Transforms { get; } = [];

    /// <summary>样本位深，调色板隐式颜色按它缩放</summary>
    public Int32 BitDepth = 8;

    /// <summary>按尺寸创建初始图像</summary>
    /// <param name="width">宽度</param>
    /// <param name="height">高度</param>
    /// <param name="count">通道数</param>
    /// <returns>模块化图像</returns>
    public static JxlModularImage Create(Int32 width, Int32 height, Int32 count)
    {
        var image = new JxlModularImage();
        for (var i = 0; i < count; i++) image.Channels.Add(JxlChannel.Create(width, height));

        return image;
    }

    /// <summary>读取变换列表</summary>
    /// <param name="reader">位读取器</param>
    /// <param name="numTransforms">声明的变换数量</param>
    /// <returns>变换列表</returns>
    public static List<JxlTransform> ReadTransforms(JxlBitReader reader, Int32 numTransforms)
    {
        var list = new List<JxlTransform>();
        for (var i = 0; i < numTransforms; i++) list.Add(ReadTransform(reader));

        return list;
    }

    /// <summary>读取变换数量</summary>
    /// <param name="reader">位读取器</param>
    /// <returns>变换数量</returns>
    public static Int32 ReadTransformCount(JxlBitReader reader) => (Int32)reader.ReadBits(2) switch
    {
        0 => 0,
        1 => 1,
        2 => (Int32)reader.ReadBits(4) + 2,
        _ => (Int32)reader.ReadBits(8) + 18,
    };

    private static JxlTransform ReadTransform(JxlBitReader reader)
    {
        var transform = new JxlTransform { Id = (Int32)reader.ReadBits(2) };
        if (transform.Id is not (0 or 1 or 2)) throw new InvalidDataException("JPEG XL 变换编号非法。");

        if (transform.Id is 0 or 1) transform.BeginChannel = ReadBeginChannel(reader);

        if (transform.Id == 0)
        {
            transform.RctType = (Int32)reader.ReadBits(2) switch
            {
                0 => 6,
                1 => (Int32)reader.ReadBits(2),
                2 => (Int32)reader.ReadBits(4) + 2,
                _ => (Int32)reader.ReadBits(6) + 10,
            };
            if (transform.RctType >= 42) throw new InvalidDataException("JPEG XL RCT 类型越界。");
        }
        else if (transform.Id == 1)
        {
            transform.NumChannels = (Int32)reader.ReadBits(2) switch
            {
                0 => 1,
                1 => 3,
                2 => 4,
                _ => (Int32)reader.ReadBits(13) + 1,
            };
            transform.NumColors = (Int32)reader.ReadBits(2) switch
            {
                0 => (Int32)reader.ReadBits(8),
                1 => (Int32)reader.ReadBits(10) + 256,
                2 => (Int32)reader.ReadBits(12) + 1280,
                _ => (Int32)reader.ReadBits(16) + 5376,
            };
            transform.NumDeltas = (Int32)reader.ReadBits(2) switch
            {
                0 => 0,
                1 => (Int32)reader.ReadBits(8) + 1,
                2 => (Int32)reader.ReadBits(10) + 257,
                _ => (Int32)reader.ReadBits(16) + 1281,
            };
            transform.Predictor = (Int32)reader.ReadBits(4);
        }
        else
        {
            var count = (Int32)reader.ReadBits(2) switch
            {
                0 => 0,
                1 => (Int32)reader.ReadBits(4) + 1,
                2 => (Int32)reader.ReadBits(6) + 9,
                _ => (Int32)reader.ReadBits(8) + 41,
            };
            for (var i = 0; i < count; i++)
            {
                var horizontal = reader.ReadBit();
                var inPlace = reader.ReadBit();
                var beginChannel = ReadBeginChannel(reader);
                var numChannels = (Int32)reader.ReadBits(2) switch
                {
                    0 => 1,
                    1 => 2,
                    2 => 3,
                    _ => (Int32)reader.ReadBits(4) + 4,
                };
                transform.Squeezes.Add((horizontal, inPlace, beginChannel, numChannels));
            }
        }

        return transform;
    }

    private static Int32 ReadBeginChannel(JxlBitReader reader) => (Int32)reader.ReadBits(2) switch
    {
        0 => (Int32)reader.ReadBits(3),
        1 => (Int32)reader.ReadBits(6) + 8,
        2 => (Int32)reader.ReadBits(10) + 72,
        _ => (Int32)reader.ReadBits(13) + 1096,
    };

    /// <summary>把变换应用到通道结构（解码前调用）</summary>
    /// <param name="transforms">变换列表</param>
    public void ApplyMeta(List<JxlTransform> transforms)
    {
        foreach (var transform in transforms)
        {
            Transforms.Add(transform);
            switch (transform.Id)
            {
                case 0:
                    ApplyRctMeta(transform);
                    break;
                case 1:
                    ApplyPaletteMeta(transform);
                    break;
                default:
                    ApplySqueezeMeta(transform);
                    break;
            }
        }
    }

    private void ApplyPaletteMeta(JxlTransform transform)
    {
        var begin = transform.BeginChannel;
        var end = begin + transform.NumChannels - 1;
        if (end >= Channels.Count) throw new InvalidDataException("JPEG XL 调色板通道越界。");

        var first = Channels[begin];
        for (var i = begin + 1; i <= end; i++)
        {
            var other = Channels[i];
            if (other.Width != first.Width || other.Height != first.Height || other.HShift != first.HShift || other.VShift != first.VShift)
                throw new InvalidDataException("JPEG XL 调色板通道尺寸不一致。");
        }

        // 元通道：每个颜色通道一行，列数为 nb_colors + nb_deltas
        if (begin >= MetaChannels) MetaChannels++;
        else MetaChannels += 2 - transform.NumChannels;

        Channels.RemoveRange(begin + 1, transform.NumChannels - 1);

        var palette = JxlChannel.Create(transform.NumColors + transform.NumDeltas, transform.NumChannels, -1, -1);
        Channels.Insert(0, palette);
    }

    private void ApplyRctMeta(JxlTransform transform)
    {
        var begin = transform.BeginChannel;
        if (begin + 2 >= Channels.Count) throw new InvalidDataException("JPEG XL RCT 通道越界。");

        var first = Channels[begin];
        for (var i = 1; i < 3; i++)
        {
            var other = Channels[begin + i];
            if (other.Width != first.Width || other.Height != first.Height)
                throw new InvalidDataException("JPEG XL RCT 通道尺寸不一致。");
        }
    }

    private void ApplySqueezeMeta(JxlTransform transform)
    {
        if (transform.Squeezes.Count == 0) throw new NotSupportedException("JPEG XL 缺省 Squeeze 参数尚未支持。");

        foreach (var (horizontal, inPlace, beginChannel, numChannels) in transform.Squeezes)
        {
            var end = beginChannel + numChannels - 1;
            if (end >= Channels.Count) throw new InvalidDataException("JPEG XL Squeeze 通道越界。");

            var offset = inPlace ? end + 1 : Channels.Count;
            if (beginChannel < MetaChannels) MetaChannels += numChannels;

            for (var c = beginChannel; c <= end; c++)
            {
                var channel = Channels[c];
                if (channel.Width == 0 || channel.Height == 0) throw new InvalidDataException("JPEG XL Squeeze 空通道。");

                Int32 w, h;
                if (horizontal)
                {
                    w = (channel.Width + 1) / 2;
                    if (channel.HShift >= 0) channel.HShift++;
                    h = channel.Height;
                    var residualWidth = channel.Width - w;
                    channel.Width = w;
                    channel.Data = new Int32[ImageDecodeLimits.EnsureSamples(w, h, 1, "JPEG XL")];

                    var residual = JxlChannel.Create(residualWidth, h, channel.HShift, channel.VShift);
                    Channels.Insert(offset + (c - beginChannel), residual);
                }
                else
                {
                    h = (channel.Height + 1) / 2;
                    if (channel.VShift >= 0) channel.VShift++;
                    w = channel.Width;
                    var residualHeight = channel.Height - h;
                    channel.Height = h;
                    channel.Data = new Int32[ImageDecodeLimits.EnsureSamples(w, h, 1, "JPEG XL")];

                    var residual = JxlChannel.Create(w, residualHeight, channel.HShift, channel.VShift);
                    Channels.Insert(offset + (c - beginChannel), residual);
                }
            }
        }
    }

    /// <summary>解码完成后按逆序还原变换</summary>
    /// <param name="wpHeader">加权预测器头，供调色板的加权预测使用</param>
    public void UndoTransforms(JxlWeightedPredictorHeader wpHeader = null)
    {
        for (var i = Transforms.Count - 1; i >= 0; i--)
        {
            var transform = Transforms[i];
            switch (transform.Id)
            {
                case 0:
                    UndoRct(transform);
                    break;
                case 1:
                    UndoPalette(transform, wpHeader);
                    break;
                default:
                    UndoSqueeze(transform);
                    break;
            }
        }
        Transforms.Clear();
        MetaChannels = 0;
    }

    private void UndoPalette(JxlTransform transform, JxlWeightedPredictorHeader wpHeader)
    {
        if (MetaChannels < 1) throw new InvalidDataException("JPEG XL 调色板变换缺少调色板通道。");

        var nb = Channels[0].Height;
        var c0 = transform.BeginChannel + 1;
        if (c0 >= Channels.Count || nb < 1) throw new InvalidDataException("JPEG XL 调色板通道越界。");

        var first = Channels[c0];
        var width = first.Width;
        var height = first.Height;

        // 除索引通道外的其余颜色通道按同样尺寸补齐
        for (var i = 1; i < nb; i++)
            Channels.Insert(c0 + i, JxlChannel.Create(width, height, first.HShift, first.VShift));

        var palette = Channels[0];
        var bitDepth = Math.Min(BitDepth, 24);
        var paletteSize = palette.Width;
        var nbDeltas = transform.NumDeltas;
        var predictor = transform.Predictor;

        // 索引通道随后会被覆盖成颜色通道，先留一份索引副本
        var indexData = (Int32[])Channels[c0].Data.Clone();

        for (var c = 0; c < nb; c++)
        {
            var channel = Channels[c0 + c];
            JxlWeightedPredictorState state = predictor == 6 ? new JxlWeightedPredictorState(wpHeader ?? new JxlWeightedPredictorHeader(), width) : null;
            var data = channel.Data;

            for (var y = 0; y < height; y++)
            {
                var row = y * width;
                for (var x = 0; x < width; x++)
                {
                    var index = indexData[row + x];
                    var entry = GetPaletteValue(palette.Data, index, c, paletteSize, bitDepth);

                    Int64 value;
                    if (index < nbDeltas)
                    {
                        var left = x > 0 ? data[row + x - 1] : (y > 0 ? data[row - width + x] : 0);
                        var top = y > 0 ? data[row - width + x] : left;
                        var topLeft = x > 0 && y > 0 ? data[row - width + x - 1] : left;
                        var topRight = x + 1 < width && y > 0 ? data[row - width + x + 1] : top;
                        var leftLeft = x > 1 ? data[row + x - 2] : left;
                        var topTop = y > 1 ? data[row - 2 * width + x] : top;
                        var topRightRight = x + 2 < width && y > 0 ? data[row - width + x + 2] : topRight;

                        var wpPrediction = state?.Predict(x, y, top, left, topRight, topLeft, topTop, out _) ?? 0;
                        value = JxlModularPredictor.Predict(predictor, left, top, topTop, topLeft, topRight, leftLeft, topRightRight, wpPrediction) + entry;
                        state?.UpdateErrors(unchecked((Int32)value), x, y);
                    }
                    else
                    {
                        value = entry;
                    }

                    data[row + x] = unchecked((Int32)value);
                }
            }
        }

        if (c0 >= MetaChannels) MetaChannels--;
        else MetaChannels -= 2 - nb;

        Channels.RemoveAt(0);
    }

    /// <summary>取调色板颜色（含隐式调色板与负索引增量）</summary>
    /// <param name="palette">调色板数据，按行存放各颜色通道</param>
    /// <param name="index">调色板索引</param>
    /// <param name="channel">颜色通道序号</param>
    /// <param name="paletteSize">每行的条目数</param>
    /// <param name="bitDepth">位深</param>
    /// <returns>颜色分量</returns>
    public static Int32 GetPaletteValue(Int32[] palette, Int32 index, Int32 channel, Int32 paletteSize, Int32 bitDepth)
    {
        if (index < 0)
        {
            if (channel >= 3) return 0;

            index = -(index + 1);
            index %= 1 + 2 * (_deltaPalette.Length - 1);
            var multiplier = (index & 1) != 0 ? 1 : -1;
            var result = _deltaPalette[(index + 1) >> 1][channel] * multiplier;
            if (bitDepth > 8) result *= 1 << (bitDepth - 8);

            return result;
        }

        const Int32 smallCube = 4;
        const Int32 smallCubeBits = 2;
        const Int32 largeCube = 5;
        const Int32 largeCubeOffset = smallCube * smallCube * smallCube;
        if (paletteSize <= index && index < paletteSize + largeCubeOffset)
        {
            if (channel >= 3) return 0;

            index -= paletteSize;
            index >>= channel * smallCubeBits;

            return Scale(index % smallCube, bitDepth) + (1 << Math.Max(0, bitDepth - 3));
        }

        if (paletteSize + largeCubeOffset <= index)
        {
            if (channel >= 3) return 0;

            index -= paletteSize + largeCubeOffset;
            for (var c = 0; c < channel; c++) index /= largeCube;

            return Scale(index % largeCube, bitDepth);
        }

        return palette[channel * paletteSize + index];
    }

    private static Int32 Scale(Int32 value, Int32 bitDepth) => (Int32)((Int64)value * (((Int64)1 << bitDepth) - 1) >> 2);

    private static readonly Int32[][] _deltaPalette =
    [
        [0, 0, 0], [4, 4, 4], [11, 0, 0], [0, 0, -13], [0, -12, 0], [-10, -10, -10],
        [-18, -18, -18], [-27, -27, -27], [-18, -18, 0], [0, 0, -32], [-32, 0, 0], [-37, -37, -37],
        [0, -32, -32], [24, 24, 45], [50, 50, 50], [-45, -24, -24], [-24, -45, -45], [0, -24, -24],
        [-34, -34, 0], [-24, 0, -24], [-45, -45, -24], [64, 64, 64], [-32, 0, -32], [0, -32, 0],
        [-32, 0, 32], [-24, -45, -24], [45, 24, 45], [24, -24, -45], [-45, -24, 24], [80, 80, 80],
        [64, 0, 0], [0, 0, -64], [0, -64, -64], [-24, -24, 45], [96, 96, 96], [64, 64, 0],
        [45, -24, -24], [34, -34, 0], [112, 112, 112], [24, -45, -45], [45, 45, -24], [0, -32, 32],
        [24, -24, 45], [0, 96, 96], [45, -24, 24], [24, -45, -24], [-24, -45, 24], [0, -64, 0],
        [96, 0, 0], [128, 128, 128], [64, 0, 64], [144, 144, 144], [96, 96, 0], [-36, -36, 36],
        [45, -24, -45], [45, -45, -24], [0, 0, -96], [0, 128, 128], [0, 96, 0], [45, 24, -45],
        [-128, 0, 0], [24, -45, 24], [-45, 24, -45], [64, 0, -64], [64, -64, -64], [96, 0, 96],
        [45, -45, 24], [24, 45, -45], [64, 64, -64], [128, 128, 0], [0, 0, -128], [-24, 45, -45],
    ];

    private void UndoRct(JxlTransform transform)
    {
        var m = transform.BeginChannel;
        if (transform.RctType == 0) return;

        var permutation = transform.RctType / 7;
        var custom = transform.RctType % 7;

        var first = Channels[m];
        var second = Channels[m + 1];
        var third = Channels[m + 2];

        if (custom == 0)
        {
            var moved = new[] { first, second, third };
            Channels[m + permutation % 3] = moved[0];
            Channels[m + (permutation + 1 + permutation / 3) % 3] = moved[1];
            Channels[m + (permutation + 2 - permutation / 3) % 3] = moved[2];

            return;
        }

        var width = first.Width;
        var height = first.Height;
        var index0 = m + permutation % 3;
        var index1 = m + (permutation + 1 + permutation / 3) % 3;
        var index2 = m + (permutation + 2 - permutation / 3) % 3;

        for (var y = 0; y < height; y++)
        {
            var row = y * width;
            for (var x = 0; x < width; x++)
            {
                var i = row + x;
                var a = first.Data[i];
                var b = second.Data[i];
                var c = third.Data[i];

                if (custom == 6)
                {
                    // YCoCg：Y 在首通道，Co 在次通道，Cg 在末通道
                    var yValue = a;
                    var co = b;
                    var cg = c;
                    var tmp = JxlTransformMath.Add(yValue, -(cg >> 1));
                    var green = JxlTransformMath.Add(cg, tmp);
                    var blue = JxlTransformMath.Add(tmp, -(co >> 1));
                    var red = JxlTransformMath.Add(blue, co);

                    Channels[index0].Data[i] = red;
                    Channels[index1].Data[i] = green;
                    Channels[index2].Data[i] = blue;
                }
                else
                {
                    var secondType = custom >> 1;
                    var thirdType = custom & 1;

                    if (thirdType != 0) c = JxlTransformMath.Add(c, a);
                    if (secondType == 1) b = JxlTransformMath.Add(b, a);
                    else if (secondType == 2) b = JxlTransformMath.Add(b, JxlTransformMath.Add(a, c) >> 1);

                    Channels[index0].Data[i] = a;
                    Channels[index1].Data[i] = b;
                    Channels[index2].Data[i] = c;
                }
            }
        }
    }

    private void UndoSqueeze(JxlTransform transform)
    {
        for (var i = transform.Squeezes.Count - 1; i >= 0; i--)
        {
            var (horizontal, inPlace, beginChannel, numChannels) = transform.Squeezes[i];
            var end = beginChannel + numChannels - 1;
            var offset = inPlace ? end + 1 : Channels.Count + beginChannel - end - 1;

            if (beginChannel < MetaChannels) MetaChannels -= numChannels;

            for (var c = beginChannel; c <= end; c++)
            {
                var rc = offset + c - beginChannel;
                if (rc >= Channels.Count) throw new InvalidDataException("JPEG XL Squeeze 残差通道越界。");

                if (horizontal) UndoHorizontal(c, rc);
                else UndoVertical(c, rc);
            }

            Channels.RemoveRange(offset, numChannels);
        }
    }

    private void UndoHorizontal(Int32 c, Int32 rc)
    {
        var average = Channels[c];
        var residual = Channels[rc];
        var output = JxlChannel.Create(average.Width + residual.Width, average.Height, Math.Max(0, average.HShift - 1), average.VShift);

        if (residual.Width == 0)
        {
            average.HShift = Math.Max(0, average.HShift - 1);
            Channels[c] = average;

            return;
        }

        for (var y = 0; y < average.Height; y++)
        {
            var rowAverage = y * average.Width;
            var rowResidual = y * residual.Width;
            var rowOutput = y * output.Width;
            for (var x = 0; x < residual.Width; x++)
            {
                var diffMinusTendency = residual.Data[rowResidual + x];
                var avg = average.Data[rowAverage + x];
                var nextAverage = x + 1 < average.Width ? average.Data[rowAverage + x + 1] : avg;
                var left = x > 0 ? output.Data[rowOutput + (x << 1) - 1] : avg;

                var diff = diffMinusTendency + SmoothTendency(left, avg, nextAverage);
                var a = avg + (diff / 2);
                output.Data[rowOutput + (x << 1)] = a;
                output.Data[rowOutput + (x << 1) + 1] = a - diff;
            }

            if ((output.Width & 1) != 0) output.Data[rowOutput + output.Width - 1] = average.Data[rowAverage + average.Width - 1];
        }

        Channels[c] = output;
    }

    private void UndoVertical(Int32 c, Int32 rc)
    {
        var average = Channels[c];
        var residual = Channels[rc];
        var output = JxlChannel.Create(average.Width, average.Height + residual.Height, average.HShift, Math.Max(0, average.VShift - 1));

        if (residual.Width == 0)
        {
            average.VShift = Math.Max(0, average.VShift - 1);
            Channels[c] = average;

            return;
        }

        for (var y = 0; y < residual.Height; y++)
        {
            var rowAverage = y * average.Width;
            var rowNext = (y + 1 < average.Height ? y + 1 : y) * average.Width;
            var rowResidual = y * residual.Width;
            var rowTop = y > 0 ? ((y << 1) - 1) * output.Width : rowAverage;
            var rowOutput = (y << 1) * output.Width;
            var rowNextOutput = rowOutput + output.Width;

            for (var x = 0; x < residual.Width; x++)
            {
                var avg = average.Data[rowAverage + x];
                var nextAverage = average.Data[rowNext + x];
                var top = y > 0 ? output.Data[rowTop + x] : avg;

                var diff = residual.Data[rowResidual + x] + SmoothTendency(top, avg, nextAverage);
                var value = avg + (diff / 2);
                output.Data[rowOutput + x] = value;
                output.Data[rowNextOutput + x] = value - diff;
            }
        }

        if ((output.Height & 1) != 0)
        {
            var rowAverage = (average.Height - 1) * average.Width;
            var rowOutput = (output.Height - 1) * output.Width;
            for (var x = 0; x < average.Width; x++) output.Data[rowOutput + x] = average.Data[rowAverage + x];
        }

        Channels[c] = output;
    }

    private static Int32 SmoothTendency(Int32 b, Int32 a, Int32 n)
    {
        var diff = 0;
        if (b >= a && a >= n)
        {
            diff = (4 * b - 3 * n - a + 6) / 12;
            if (diff - (diff & 1) > 2 * (b - a)) diff = 2 * (b - a) + 1;
            if (diff + (diff & 1) > 2 * (a - n)) diff = 2 * (a - n);
        }
        else if (b <= a && a <= n)
        {
            diff = (4 * b - 3 * n - a - 6) / 12;
            if (diff + (diff & 1) < 2 * (b - a)) diff = 2 * (b - a) - 1;
            if (diff - (diff & 1) < 2 * (a - n)) diff = 2 * (a - n);
        }

        return diff;
    }
}

/// <summary>JPEG XL 变换用的像素加法（按无符号回绕，与 libjxl <c>PixelAdd</c> 一致）</summary>
internal static class JxlTransformMath
{
    /// <summary>两像素相加并按 32 位无符号回绕</summary>
    /// <param name="a">左操作数</param>
    /// <param name="b">右操作数</param>
    /// <returns>回绕后的结果</returns>
    public static Int32 Add(Int32 a, Int32 b) => unchecked((Int32)((UInt32)a + (UInt32)b));
}
