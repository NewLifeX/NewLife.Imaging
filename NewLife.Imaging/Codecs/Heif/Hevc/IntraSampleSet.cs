namespace NewLife.Imaging.Codecs.Heif.Hevc;

/// <summary>编码顺序可用性判断</summary>
/// <remarks>对应 H.265 6.4.1：邻块必须位于图像内，且解码顺序不晚于当前块。</remarks>
internal interface IBlockAvailability
{
    /// <summary>判断邻块是否已在当前块之前编码</summary>
    /// <param name="xCurrent">当前块亮度 X</param>
    /// <param name="yCurrent">当前块亮度 Y</param>
    /// <param name="xNeighbour">邻块亮度 X</param>
    /// <param name="yNeighbour">邻块亮度 Y</param>
    /// <returns>可用返回 true</returns>
    Boolean IsCoded(Int32 xCurrent, Int32 yCurrent, Int32 xNeighbour, Int32 yNeighbour);
}

/// <summary>帧内预测的参考样本集</summary>
/// <remarks>
/// 实现 H.265 8.4.4.2.2 的参考样本收集与替换：以 4 个亮度样本为一组判断可用性，
/// 不可用样本按解码顺序用最近的可用样本填充；全部不可用时取位深中值。
/// 平滑后的参考样本按 8.4.4.2.3 单独保存，供 8×8 以上的亮度块按需使用。
/// </remarks>
internal sealed class IntraSampleSet
{
    /// <summary>支持的最大块边长</summary>
    public const Int32 MaxSize = 32;

    /// <summary>上侧参考样本，[0] 为左上角，[1+i] 为 p[i][-1]</summary>
    public readonly Int32[] Top = new Int32[(MaxSize * 2) + 1];

    /// <summary>左侧参考样本，[0] 为左上角，[1+i] 为 p[-1][i]</summary>
    public readonly Int32[] Left = new Int32[(MaxSize * 2) + 1];

    /// <summary>平滑后的上侧参考样本</summary>
    public readonly Int32[] SmoothTop = new Int32[(MaxSize * 2) + 1];

    /// <summary>平滑后的左侧参考样本</summary>
    public readonly Int32[] SmoothLeft = new Int32[(MaxSize * 2) + 1];

    /// <summary>是否已生成平滑样本</summary>
    public Boolean IsSmoothed { get; private set; }

    /// <summary>收集一个块的参考样本</summary>
    /// <param name="plane">当前分量的重建平面</param>
    /// <param name="stride">平面行跨度</param>
    /// <param name="x">块在当前平面中的 X（样本）</param>
    /// <param name="y">块在当前平面中的 Y（样本）</param>
    /// <param name="size">块边长</param>
    /// <param name="luma">是否亮度分量</param>
    /// <param name="bitDepth">位深</param>
    /// <param name="lumaX">块的亮度 X</param>
    /// <param name="lumaY">块的亮度 Y</param>
    /// <param name="availability">可用性判断</param>
    public void Load(UInt16[] plane, Int32 stride, Int32 x, Int32 y, Int32 size, Boolean luma, Int32 bitDepth, Int32 lumaX, Int32 lumaY, IBlockAvailability availability) =>
        Load(plane, stride, x, y, size, luma, bitDepth, lumaX, lumaY, 2, 2, availability);

    /// <summary>收集一个块的参考样本，指定色度抽样因子</summary>
    /// <param name="plane">当前分量的重建平面</param>
    /// <param name="stride">平面行跨度</param>
    /// <param name="x">块在当前平面中的 X（样本）</param>
    /// <param name="y">块在当前平面中的 Y（样本）</param>
    /// <param name="size">块边长</param>
    /// <param name="luma">是否亮度分量</param>
    /// <param name="bitDepth">位深</param>
    /// <param name="lumaX">块的亮度 X</param>
    /// <param name="lumaY">块的亮度 Y</param>
    /// <param name="subWidthC">色度水平抽样因子</param>
    /// <param name="subHeightC">色度垂直抽样因子</param>
    /// <param name="availability">可用性判断</param>
    public void Load(UInt16[] plane, Int32 stride, Int32 x, Int32 y, Int32 size, Boolean luma, Int32 bitDepth, Int32 lumaX, Int32 lumaY, Int32 subWidthC, Int32 subHeightC, IBlockAvailability availability)
    {
        IsSmoothed = false;
        var count = size << 1;
        var shiftW = luma || subWidthC <= 1 ? 0 : 1;
        var shiftH = luma || subHeightC <= 1 ? 0 : 1;
        var unitW = 4 >> shiftW;
        var unitH = 4 >> shiftH;
        var corner = availability.IsCoded(lumaX, lumaY, lumaX - 1, lumaY - 1);
        var any = corner;

        Span<Boolean> leftOk = stackalloc Boolean[MaxSize * 2];
        Span<Boolean> topOk = stackalloc Boolean[MaxSize * 2];
        for (var i = 0; i < count; i += unitH)
        {
            var leftAvailable = availability.IsCoded(lumaX, lumaY, lumaX - 1, lumaY + (i << shiftH));
            if (leftAvailable) any = true;

            var end = Math.Min(i + unitH, count);
            for (var k = i; k < end; k++) leftOk[k] = leftAvailable;
        }

        for (var i = 0; i < count; i += unitW)
        {
            var topAvailable = availability.IsCoded(lumaX, lumaY, lumaX + (i << shiftW), lumaY - 1);
            if (topAvailable) any = true;

            var end = Math.Min(i + unitW, count);
            for (var k = i; k < end; k++) topOk[k] = topAvailable;
        }

        if (!any)
        {
            var middle = 1 << (bitDepth - 1);
            for (var i = 0; i <= count; i++)
            {
                Top[i] = middle;
                Left[i] = middle;
            }

            return;
        }

        // 按解码顺序排成 p[-1][2N-1] → p[-1][-1] → p[2N-1][-1]，从一端起用最近可用样本回填
        Span<Int32> samples = stackalloc Int32[(MaxSize * 4) + 1];
        Span<Boolean> present = stackalloc Boolean[(MaxSize * 4) + 1];
        var total = (count * 2) + 1;
        for (var i = 0; i < count; i++)
        {
            var k = count - 1 - i;
            present[k] = leftOk[i];
            if (leftOk[i]) samples[k] = plane[((y + i) * stride) + x - 1];

            present[count + 1 + i] = topOk[i];
            if (topOk[i]) samples[count + 1 + i] = plane[((y - 1) * stride) + x + i];
        }

        present[count] = corner;
        if (corner) samples[count] = plane[((y - 1) * stride) + x - 1];

        if (!present[0])
        {
            var first = 1;
            while (first < total && !present[first]) first++;
            samples[0] = samples[first];
        }

        for (var k = 1; k < total; k++)
        {
            if (!present[k]) samples[k] = samples[k - 1];
        }

        Top[0] = samples[count];
        Left[0] = samples[count];
        for (var i = 0; i < count; i++)
        {
            Left[1 + i] = samples[count - 1 - i];
            Top[1 + i] = samples[count + 1 + i];
        }
    }

    /// <summary>按 8.4.4.2.3 生成平滑参考样本</summary>
    /// <param name="size">块边长</param>
    /// <param name="log2Size">块边长的 log2</param>
    /// <param name="bitDepth">位深</param>
    /// <param name="strongEnabled">SPS 是否打开强平滑</param>
    public void BuildSmoothed(Int32 size, Int32 log2Size, Int32 bitDepth, Boolean strongEnabled)
    {
        var count = size << 1;
        if (IsSmoothed) return;

        var corner = Top[0];
        var strong = strongEnabled && size == MaxSize
            && Math.Abs(Left[0] + Left[count] - (2 * Left[size])) < (1 << (bitDepth - 5))
            && Math.Abs(Top[0] + Top[count] - (2 * Top[size])) < (1 << (bitDepth - 5));
        if (strong)
        {
            SmoothTop[0] = corner;
            SmoothLeft[0] = corner;
            for (var i = 1; i < count; i++)
            {
                SmoothLeft[i] = (((count - i) * corner) + (i * Left[count]) + (count >> 1)) >> (log2Size + 1);
                SmoothTop[i] = (((count - i) * corner) + (i * Top[count]) + (count >> 1)) >> (log2Size + 1);
            }
        }
        else
        {
            SmoothTop[0] = (Left[1] + (2 * corner) + Top[1] + 2) >> 2;
            SmoothLeft[0] = SmoothTop[0];
            for (var i = 1; i < count; i++)
            {
                SmoothLeft[i] = (Left[i - 1] + (2 * Left[i]) + Left[i + 1] + 2) >> 2;
                SmoothTop[i] = (Top[i - 1] + (2 * Top[i]) + Top[i + 1] + 2) >> 2;
            }
        }

        SmoothLeft[count] = Left[count];
        SmoothTop[count] = Top[count];
        IsSmoothed = true;
    }
}
