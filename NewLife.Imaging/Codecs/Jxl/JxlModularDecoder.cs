namespace NewLife.Imaging.Codecs.Jxl;

/// <summary>JPEG XL 模块化解码器</summary>
/// <remarks>
/// 对齐 libjxl <c>ModularFrameDecoder</c> + <c>ModularDecode</c>：全局段读取 MA 树、熵配置与组头，
/// 解码尺寸不超过组边长的通道；其余通道按组解码并回填到整图；最后逆变换还原。
/// 预测器、属性表、加权预测器与 LZ77 均按 libjxl 语义实现。
/// </remarks>
internal sealed class JxlModularDecoder
{
    private const Int32 NumNonrefProperties = 16;

    private readonly JxlModularImage _image;
    private readonly JxlModularTree _tree;
    private readonly JxlEntropyDecoder _code;
    private readonly JxlWeightedPredictorHeader _wpHeader;
    private readonly Int32 _groupDim;
    private readonly Int32 _numProps;
    private readonly Boolean _useWeighted;
    private Int32 _firstBig;

    private JxlModularDecoder(JxlModularImage image, JxlModularTree tree, JxlEntropyDecoder code, JxlWeightedPredictorHeader wpHeader, Int32 groupDim)
    {
        _image = image;
        _tree = tree;
        _code = code;
        _wpHeader = wpHeader;
        _groupDim = groupDim;

        var maxProperty = 0;
        var weighted = false;
        if (tree != null)
        {
            foreach (var node in tree.Nodes)
            {
                if (node.IsLeaf)
                {
                    if (node.Predictor == 6) weighted = true;
                    continue;
                }

                if (node.Property + 1 > maxProperty) maxProperty = node.Property + 1;
                if (node.Property == 15) weighted = true;
            }
        }

        var props = Math.Max(NumNonrefProperties, maxProperty);
        _numProps = NumNonrefProperties + (props - NumNonrefProperties + 3) / 4 * 4;
        _useWeighted = weighted;
    }

    /// <summary>解码全局段并返回整图</summary>
    /// <param name="reader">全局段位读取器</param>
    /// <param name="width">图像宽度</param>
    /// <param name="height">图像高度</param>
    /// <param name="bitDepth">样本位深</param>
    /// <param name="groupDim">组边长</param>
    /// <param name="channels">颜色与 Alpha 通道总数</param>
    /// <returns>解码器实例，可用于继续解码各分组</returns>
    public static JxlModularDecoder DecodeGlobal(JxlBitReader reader, Int32 width, Int32 height, Int32 bitDepth, Int32 groupDim, Int32 channels)
    {
        if (reader == null) throw new ArgumentNullException(nameof(reader));

        var image = JxlModularImage.Create(width, height, channels);
        image.BitDepth = bitDepth;

        // 全局段开头是 DC 量化矩阵（模块化帧同样存在），只支持全默认
        if (!reader.ReadBit()) throw new NotSupportedException("JPEG XL 自定义 DC 量化尚未支持。");

        JxlModularTree tree = null;
        JxlEntropyDecoder code = null;
        if (reader.ReadBit())
        {
            tree = JxlModularTree.Read(JxlEntropyDecoder.Read(reader, 6).CreateTokenReader(reader));
            code = JxlEntropyDecoder.Read(reader, (tree.NodeCount + 1) / 2);
        }

        var useGlobalTree = reader.ReadBit();
        var wpHeader = JxlWeightedPredictorHeader.Read(reader);
        var count = JxlModularImage.ReadTransformCount(reader);
        var transforms = JxlModularImage.ReadTransforms(reader, count);

        if (useGlobalTree && tree == null) throw new InvalidDataException("JPEG XL 全局段缺少全局 MA 树。");

        image.ApplyMeta(transforms);

        var firstBig = FindFirstBig(image, groupDim);
        var decodeCount = CountChannels(image, groupDim, out _);

        // 不使用全局树时，局部树紧跟在组头之后（没有可解通道时不存在局部树）
        if (!useGlobalTree && decodeCount > 0)
        {
            tree = JxlModularTree.Read(JxlEntropyDecoder.Read(reader, 6).CreateTokenReader(reader));
            code = JxlEntropyDecoder.Read(reader, (tree.NodeCount + 1) / 2);
        }

        var decoder = new JxlModularDecoder(image, tree, code, wpHeader, groupDim) { _firstBig = firstBig };
        if (decodeCount > 0) decoder.DecodeSection(reader, groupDim, 0);

        return decoder;
    }

    private static Int32 FindFirstBig(JxlModularImage image, Int32 groupDim)
    {
        for (var i = image.MetaChannels; i < image.Channels.Count; i++)
        {
            var channel = image.Channels[i];
            if (channel.Width > groupDim || channel.Height > groupDim) return i;
        }

        return image.Channels.Count;
    }

    private static Int32 CountChannels(JxlModularImage image, Int32 maxSize, out Int32 distanceMultiplier)
    {
        var count = 0;
        distanceMultiplier = 0;
        for (var i = 0; i < image.Channels.Count; i++)
        {
            var channel = image.Channels[i];
            if (i >= image.MetaChannels && (channel.Width > maxSize || channel.Height > maxSize)) break;
            if (channel.Width == 0 || channel.Height == 0) continue;

            if (channel.Width > distanceMultiplier) distanceMultiplier = channel.Width;
            count++;
        }

        return count;
    }

    /// <summary>解码一个分组并回填整图</summary>
    /// <param name="reader">分组段位读取器</param>
    /// <param name="x0">分组左上角 X</param>
    /// <param name="y0">分组左上角 Y</param>
    /// <param name="width">分组宽度</param>
    /// <param name="height">分组高度</param>
    /// <param name="groupId">分组编号，用于属性表</param>
    public void DecodeGroup(JxlBitReader reader, Int32 x0, Int32 y0, Int32 width, Int32 height, Int32 groupId)
    {
        if (reader == null) throw new ArgumentNullException(nameof(reader));

        var sub = new JxlModularImage { BitDepth = _image.BitDepth };
        var rects = new List<(JxlChannel Full, Int32 X, Int32 Y, Int32 Width, Int32 Height)>();

        for (var i = _firstBig; i < _image.Channels.Count; i++)
        {
            var full = _image.Channels[i];
            var (x, y, w, h) = GroupRect(full, x0, y0, width, height);
            if (w == 0 || h == 0) continue;

            sub.Channels.Add(JxlChannel.Create(w, h, Math.Max(0, full.HShift), Math.Max(0, full.VShift)));
            rects.Add((full, x, y, w, h));
        }

        if (sub.Channels.Count == 0) return;

        var useGlobal = reader.ReadBit();
        var wp = JxlWeightedPredictorHeader.Read(reader);
        var count = JxlModularImage.ReadTransformCount(reader);
        var transforms = JxlModularImage.ReadTransforms(reader, count);

        JxlModularTree tree;
        JxlEntropyDecoder code;
        if (useGlobal)
        {
            tree = _tree;
            code = _code;
        }
        else
        {
            tree = JxlModularTree.Read(JxlEntropyDecoder.Read(reader, 6).CreateTokenReader(reader));
            code = JxlEntropyDecoder.Read(reader, (tree.NodeCount + 1) / 2);
        }

        if (transforms.Count > 0) sub.ApplyMeta(transforms);

        var section = new JxlModularDecoder(sub, tree, code, wp, _groupDim);
        section.DecodeSectionFull(reader, groupId);
        if (transforms.Count > 0) sub.UndoTransforms(wp);

        CopyBack(sub, rects);
    }

    /// <summary>整图逆变换</summary>
    public void Finish()
    {

        _image.UndoTransforms(_wpHeader);
    }

    /// <summary>整图通道</summary>
    public JxlModularImage Image => _image;

    private static void CopyBack(JxlModularImage sub, List<(JxlChannel Full, Int32 X, Int32 Y, Int32 Width, Int32 Height)> rects)
    {
        for (var i = 0; i < rects.Count && i < sub.Channels.Count; i++)
        {
            var (full, x, y, w, h) = rects[i];
            var source = sub.Channels[i];
            for (var row = 0; row < Math.Min(h, source.Height); row++)
            {
                var target = (y + row) * full.Width + x;
                Array.Copy(source.Data, row * source.Width, full.Data, target, Math.Min(w, source.Width));
            }
        }
    }

    private static (Int32 X, Int32 Y, Int32 Width, Int32 Height) GroupRect(JxlChannel channel, Int32 x0, Int32 y0, Int32 width, Int32 height)
    {
        var hShift = Math.Max(0, channel.HShift);
        var vShift = Math.Max(0, channel.VShift);

        var x = x0 >> hShift;
        var y = y0 >> vShift;
        var w = width >> hShift;
        var h = height >> vShift;

        if (x >= channel.Width || y >= channel.Height) return (0, 0, 0, 0);

        w = Math.Min(w, channel.Width - x);
        h = Math.Min(h, channel.Height - y);

        return (x, y, Math.Max(0, w), Math.Max(0, h));
    }

    private void DecodeSection(JxlBitReader reader, Int32 maxSize, Int32 groupId) => DecodeChannels(reader, _image, _tree, _code, _wpHeader, groupId, maxSize);

    private void DecodeSectionFull(JxlBitReader reader, Int32 groupId) => DecodeChannels(reader, _image, _tree, _code, _wpHeader, groupId, Int32.MaxValue);

    private void DecodeChannels(JxlBitReader reader, JxlModularImage image, JxlModularTree tree, JxlEntropyDecoder code, JxlWeightedPredictorHeader wpHeader, Int32 groupId, Int32 maxSize)
    {
        var channels = image.Channels;
        var count = CountChannels(image, maxSize, out var distanceMultiplier);
        if (count == 0) return;

        var tokens = code.CreateTokenReader(reader, distanceMultiplier);
        var section = new JxlModularDecoder(image, tree, code, wpHeader, _groupDim);

        for (var i = 0; i < channels.Count; i++)
        {
            var channel = channels[i];
            if (i >= image.MetaChannels && (channel.Width > maxSize || channel.Height > maxSize)) break;
            if (channel.Width == 0 || channel.Height == 0) continue;

            section.DecodeChannel(channel, i, groupId, tree, tokens);
        }
    }

    private void DecodeChannel(JxlChannel channel, Int32 channelIndex, Int32 groupId, JxlModularTree tree, JxlTokenReader tokens)
    {
        var width = channel.Width;
        var height = channel.Height;
        var data = channel.Data;

        // 参考属性：更早的、尺寸与位移完全一致的通道
        var references = new List<JxlChannel>();
        var refCount = (_numProps - NumNonrefProperties) / 4;
        if (refCount > 0)
        {
            for (var j = channelIndex - 1; j >= 0 && references.Count < refCount; j--)
            {
                var other = _image.Channels[j];
                if (other.Width != width || other.Height != height || other.HShift != channel.HShift || other.VShift != channel.VShift) continue;

                references.Add(other);
            }
        }

        var props = new Int32[_numProps];
        var refRow = refCount > 0 && references.Count > 0 ? new Int32[width * references.Count * 4] : null;
        var wpState = _useWeighted ? new JxlWeightedPredictorState(_wpHeader, width) : null;

        for (var y = 0; y < height; y++)
        {
            var row = y * width;
            props[0] = channelIndex;
            props[1] = groupId;
            props[2] = y;
            props[9] = 0;
            if (refRow != null) BuildReferences(references, data, refRow, width, y);

            for (var x = 0; x < width; x++)
            {
                var index = row + x;
                var left = x > 0 ? data[index - 1] : (y > 0 ? data[index - width] : 0);
                var top = y > 0 ? data[index - width] : left;
                var topLeft = x > 0 && y > 0 ? data[index - width - 1] : left;
                var topRight = x + 1 < width && y > 0 ? data[index - width + 1] : top;
                var leftLeft = x > 1 ? data[index - 2] : left;
                var topTop = y > 1 ? data[index - 2 * width] : top;
                var topRightRight = x + 2 < width && y > 0 ? data[index - width + 2] : topRight;

                props[3] = x;
                props[4] = unchecked(top > 0 ? top : -top);
                props[5] = unchecked(left > 0 ? left : -left);
                props[6] = top;
                props[7] = left;
                props[8] = unchecked(left - props[9]);
                props[9] = unchecked(left + top - topLeft);
                props[10] = unchecked(left - topLeft);
                props[11] = unchecked(topLeft - top);
                props[12] = unchecked(top - topRight);
                props[13] = unchecked(top - topTop);
                props[14] = unchecked(left - leftLeft);

                Int64 wpPrediction = 0;
                if (wpState != null)
                {
                    wpPrediction = wpState.Predict(x, y, top, left, topRight, topLeft, topTop, out var wpProperty);
                    props[15] = unchecked((Int32)wpProperty);
                }
                else
                {
                    props[15] = 0;
                }

                if (refRow != null) Array.Copy(refRow, x * references.Count * 4, props, NumNonrefProperties, references.Count * 4);

                var context = tree.Lookup(props, out var leaf);
                var residual = JxlMath.UnpackSigned(tokens.Read(context));
                var multiplier = (leaf.MultiplierBits + 1) << leaf.MultiplierLog;
                var guess = leaf.Offset + JxlModularPredictor.Predict(leaf.Predictor, left, top, topTop, topLeft, topRight, leftLeft, topRightRight, wpPrediction);

                var value = unchecked((Int32)(residual * (Int64)multiplier + guess));
                data[index] = value;
                wpState?.UpdateErrors(value, x, y);
            }
        }
    }

    private static void BuildReferences(List<JxlChannel> references, Int32[] data, Int32[] buffer, Int32 width, Int32 y)
    {
        var stride = references.Count * 4;
        for (var r = 0; r < references.Count; r++)
        {
            var source = references[r].Data;
            for (var x = 0; x < width; x++)
            {
                var index = y * width + x;
                var value = source[index];
                var left = x > 0 ? source[index - 1] : 0;
                var top = y > 0 ? source[index - width] : left;
                var topLeft = x > 0 && y > 0 ? source[index - width - 1] : left;
                var predicted = JxlModularPredictor.ClampedGradient(top, left, topLeft);

                var offset = x * stride + r * 4;
                buffer[offset] = unchecked(value > 0 ? value : -value);
                buffer[offset + 1] = value;
                buffer[offset + 2] = unchecked(Math.Abs(value - predicted));
                buffer[offset + 3] = unchecked(value - predicted);
            }
        }
    }
}

/// <summary>JPEG XL 模块化预测器</summary>
internal static class JxlModularPredictor
{
    /// <summary>按预测器编号计算预测值</summary>
    /// <param name="predictor">预测器编号，0~13</param>
    /// <param name="left">左侧像素</param>
    /// <param name="top">上方像素</param>
    /// <param name="topTop">上上方像素</param>
    /// <param name="topLeft">左上像素</param>
    /// <param name="topRight">右上像素</param>
    /// <param name="leftLeft">左左像素</param>
    /// <param name="topRightRight">右上右像素</param>
    /// <param name="weighted">加权预测值</param>
    /// <returns>预测值</returns>
    public static Int64 Predict(Int32 predictor, Int64 left, Int64 top, Int64 topTop, Int64 topLeft, Int64 topRight, Int64 leftLeft, Int64 topRightRight, Int64 weighted) => predictor switch
    {
        0 => 0,
        1 => left,
        2 => top,
        3 => (left + top) / 2,
        4 => Select(left, top, topLeft),
        5 => ClampedGradient(unchecked((Int32)top), unchecked((Int32)left), unchecked((Int32)topLeft)),
        6 => weighted,
        7 => topRight,
        8 => topLeft,
        9 => leftLeft,
        10 => (left + topLeft) / 2,
        11 => (topLeft + top) / 2,
        12 => (top + topRight) / 2,
        13 => (6 * top - 2 * topTop + 7 * left + leftLeft + topRightRight + 3 * topRight + 8) / 16,
        _ => throw new NotSupportedException($"JPEG XL 预测器 {predictor} 尚未支持。"),
    };

    /// <summary>MED 预测（梯度夹取）</summary>
    /// <param name="top">上方像素</param>
    /// <param name="left">左侧像素</param>
    /// <param name="topLeft">左上像素</param>
    /// <returns>预测值</returns>
    public static Int32 ClampedGradient(Int32 top, Int32 left, Int32 topLeft)
    {
        var min = Math.Min(top, left);
        var max = Math.Max(top, left);
        var gradient = unchecked(top + left - topLeft);
        if (topLeft < min) return max;
        if (topLeft > max) return min;

        return gradient;
    }

    private static Int64 Select(Int64 a, Int64 b, Int64 c)
    {
        var p = a + b - c;
        var pa = Math.Abs(p - a);
        var pb = Math.Abs(p - b);

        return pa < pb ? a : b;
    }
}
