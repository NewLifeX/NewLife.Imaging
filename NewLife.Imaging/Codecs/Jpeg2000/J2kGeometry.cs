namespace NewLife.Imaging.Codecs.Jpeg2000;

/// <summary>JPEG 2000 主头编码样式</summary>
internal sealed class J2kCodingStyle
{
    /// <summary>进程顺序：0 LRCP、1 RLCP、2 RPCL、3 PCRL、4 CPRL</summary>
    public Int32 Progression;

    /// <summary>层数</summary>
    public Int32 Layers = 1;

    /// <summary>多分量变换：0 无、1 可逆、2 不可逆</summary>
    public Int32 MultipleComponentTransform;

    /// <summary>小波分解层数</summary>
    public Int32 DecompositionLevels;

    /// <summary>码块宽度指数（宽度 = 2^指数）</summary>
    public Int32 CodeBlockWidthExp = 6;

    /// <summary>码块高度指数</summary>
    public Int32 CodeBlockHeightExp = 6;

    /// <summary>码块样式</summary>
    public Int32 CodeBlockStyle;

    /// <summary>小波变换：0 不可逆 9/7、1 可逆 5/3</summary>
    public Int32 Transform = 1;

    /// <summary>是否启用 precinct 分区</summary>
    public Boolean PrecinctPartition;

    /// <summary>是否使用 SOP 起始标记</summary>
    public Boolean StartOfPacketMarker;

    /// <summary>是否使用 EPH 包头结束标记</summary>
    public Boolean EndOfPacketHeaderMarker;

    /// <summary>各分辨率 precinct 宽度指数</summary>
    public Int32[] PrecinctWidthExp = [];

    /// <summary>各分辨率 precinct 高度指数</summary>
    public Int32[] PrecinctHeightExp = [];

    /// <summary>克隆</summary>
    public J2kCodingStyle Clone() => (J2kCodingStyle)MemberwiseClone();

    /// <summary>分辨率数量</summary>
    public Int32 ResolutionCount => DecompositionLevels + 1;
}

/// <summary>JPEG 2000 量化参数</summary>
internal sealed class J2kQuantization
{
    /// <summary>保护位</summary>
    public Int32 GuardBits = 2;

    /// <summary>量化样式：0 无量化、1 派生、2 显式</summary>
    public Int32 Style;

    /// <summary>各子带指数</summary>
    public Int32[] Exponent = [];

    /// <summary>各子带尾数</summary>
    public Int32[] Mantissa = [];

    /// <summary>克隆</summary>
    public J2kQuantization Clone() => new() { GuardBits = GuardBits, Style = Style, Exponent = [.. Exponent], Mantissa = [.. Mantissa] };
}

/// <summary>JPEG 2000 分量信息</summary>
internal sealed class J2kComponentInfo
{
    /// <summary>位深</summary>
    public Int32 Precision;

    /// <summary>是否有符号</summary>
    public Boolean Signed;

    /// <summary>水平采样步长</summary>
    public Int32 XStep = 1;

    /// <summary>垂直采样步长</summary>
    public Int32 YStep = 1;
}

/// <summary>JPEG 2000 图像头信息</summary>
internal sealed class J2kImageInfo
{
    /// <summary>参考网格宽度</summary>
    public Int32 Xsiz;

    /// <summary>参考网格高度</summary>
    public Int32 Ysiz;

    /// <summary>图像区域左上角 X</summary>
    public Int32 XOsiz;

    /// <summary>图像区域左上角 Y</summary>
    public Int32 YOsiz;

    /// <summary>瓦片宽度</summary>
    public Int32 XTsiz;

    /// <summary>瓦片高度</summary>
    public Int32 YTsiz;

    /// <summary>瓦片网格原点 X</summary>
    public Int32 XTOsiz;

    /// <summary>瓦片网格原点 Y</summary>
    public Int32 YTOsiz;

    /// <summary>分量列表</summary>
    public J2kComponentInfo[] Components = [];

    /// <summary>JP2 色彩空间枚举：16 RGB、17 YCbCr、18 YCC、0 未知</summary>
    public Int32 ColorSpace;

    /// <summary>注释文本</summary>
    public String Comment;

    /// <summary>瓦片列数</summary>
    public Int32 TileCountX => (Xsiz - XTOsiz + XTsiz - 1) / XTsiz;

    /// <summary>瓦片行数</summary>
    public Int32 TileCountY => (Ysiz - YTOsiz + YTsiz - 1) / YTsiz;
}

/// <summary>JPEG 2000 子带</summary>
internal sealed class J2kBand
{
    /// <summary>子带编号：0 LL、1 HL、2 LH、3 HH</summary>
    public Int32 BandNo;

    /// <summary>左边界</summary>
    public Int32 X0;

    /// <summary>上边界</summary>
    public Int32 Y0;

    /// <summary>右边界</summary>
    public Int32 X1;

    /// <summary>下边界</summary>
    public Int32 Y1;

    /// <summary>每分量位平面数（用于零位平面计数）</summary>
    public Int32 NumBps;

    /// <summary>量化步长</summary>
    public Double StepSize = 1;

    /// <summary>precinct 列表</summary>
    public J2kPrecinct[] Precincts = [];

    /// <summary>是否为空</summary>
    public Boolean IsEmpty => X1 <= X0 || Y1 <= Y0;
}

/// <summary>JPEG 2000 precinct</summary>
internal sealed class J2kPrecinct
{
    /// <summary>左边界</summary>
    public Int32 X0;

    /// <summary>上边界</summary>
    public Int32 Y0;

    /// <summary>右边界</summary>
    public Int32 X1;

    /// <summary>下边界</summary>
    public Int32 Y1;

    /// <summary>码块列数</summary>
    public Int32 CodeBlockCountX;

    /// <summary>码块行数</summary>
    public Int32 CodeBlockCountY;

    /// <summary>码块列表（行优先）</summary>
    public J2kCodeBlock[] CodeBlocks = [];

    /// <summary>包含标签树</summary>
    public J2kTagTree InclusionTree;

    /// <summary>零位平面标签树</summary>
    public J2kTagTree ZeroBitplaneTree;

    /// <summary>是否为空</summary>
    public Boolean IsEmpty => X1 <= X0 || Y1 <= Y0;
}

/// <summary>JPEG 2000 码块</summary>
internal sealed class J2kCodeBlock
{
    /// <summary>左边界</summary>
    public Int32 X0;

    /// <summary>上边界</summary>
    public Int32 Y0;

    /// <summary>右边界</summary>
    public Int32 X1;

    /// <summary>下边界</summary>
    public Int32 Y1;

    /// <summary>有效位平面数；0 表示尚未确定</summary>
    public Int32 NumBps;

    /// <summary>长度字段位宽</summary>
    public Int32 Lblock = 3;

    /// <summary>已解析数据段</summary>
    public List<J2kSegment> Segments = [];

    /// <summary>本次包头新增的编码通道数与长度</summary>
    public List<(Int32 Segment, Int32 Passes, Int32 Length)> Pending = [];

    /// <summary>本次包头新增的编码通道总数</summary>
    public Int32 NewPasses;

    /// <summary>已解码系数的位平面统计（由 tier-1 填写）</summary>
    public Int32[] Coefficients;

    /// <summary>宽度</summary>
    public Int32 Width => X1 - X0;

    /// <summary>高度</summary>
    public Int32 Height => Y1 - Y0;
}

/// <summary>JPEG 2000 码块数据段</summary>
internal sealed class J2kSegment
{
    /// <summary>数据片列表，元素为瓦片数据中的偏移与长度</summary>
    public List<(Int32 Offset, Int32 Length)> Pieces = [];

    /// <summary>已包含的编码通道数</summary>
    public Int32 Passes;

    /// <summary>本段最大编码通道数</summary>
    public Int32 MaxPasses;

    /// <summary>数据总长度</summary>
    public Int32 Length;
}

/// <summary>JPEG 2000 分辨率</summary>
internal sealed class J2kResolution
{
    /// <summary>左边界</summary>
    public Int32 X0;

    /// <summary>上边界</summary>
    public Int32 Y0;

    /// <summary>右边界</summary>
    public Int32 X1;

    /// <summary>下边界</summary>
    public Int32 Y1;

    /// <summary>precinct 列数</summary>
    public Int32 PrecinctCountX;

    /// <summary>precinct 行数</summary>
    public Int32 PrecinctCountY;

    /// <summary>子带列表</summary>
    public J2kBand[] Bands = [];

    /// <summary>宽度</summary>
    public Int32 Width => X1 - X0;

    /// <summary>高度</summary>
    public Int32 Height => Y1 - Y0;
}

/// <summary>JPEG 2000 瓦片分量</summary>
internal sealed class J2kTileComponent
{
    /// <summary>分量序号</summary>
    public Int32 Index;

    /// <summary>左边界</summary>
    public Int32 X0;

    /// <summary>上边界</summary>
    public Int32 Y0;

    /// <summary>右边界</summary>
    public Int32 X1;

    /// <summary>下边界</summary>
    public Int32 Y1;

    /// <summary>编码样式</summary>
    public J2kCodingStyle Style;

    /// <summary>量化参数</summary>
    public J2kQuantization Quantization;

    /// <summary>分辨率列表</summary>
    public J2kResolution[] Resolutions = [];

    /// <summary>宽度</summary>
    public Int32 Width => X1 - X0;

    /// <summary>高度</summary>
    public Int32 Height => Y1 - Y0;
}

/// <summary>JPEG 2000 几何构建</summary>
/// <remarks>公式与 OpenJPEG 的 tcd 初始化保持一致，确保包头遍历顺序与码块边界完全对齐。</remarks>
internal static class J2kGeometry
{
    /// <summary>按 OpenJPEG 规则构建瓦片几何</summary>
    /// <param name="info">图像信息</param>
    /// <param name="tileX0">瓦片左边界</param>
    /// <param name="tileY0">瓦片上边界</param>
    /// <param name="tileX1">瓦片右边界</param>
    /// <param name="tileY1">瓦片下边界</param>
    /// <param name="compIndex">分量序号</param>
    /// <param name="style">编码样式</param>
    /// <param name="quant">量化参数</param>
    /// <param name="forEncode">是否为编码端构建</param>
    public static J2kTileComponent BuildTileComponent(J2kImageInfo info, Int32 tileX0, Int32 tileY0, Int32 tileX1, Int32 tileY1, Int32 compIndex, J2kCodingStyle style, J2kQuantization quant, Boolean forEncode = false)
    {
        var comp = info.Components[compIndex];
        var tile = new J2kTileComponent
        {
            Index = compIndex,
            X0 = CeilDiv(tileX0, comp.XStep),
            Y0 = CeilDiv(tileY0, comp.YStep),
            X1 = CeilDiv(tileX1, comp.XStep),
            Y1 = CeilDiv(tileY1, comp.YStep),
            Style = style,
            Quantization = quant,
        };

        var resCount = style.ResolutionCount;
        var tilec = tile;
        var resolutions = new J2kResolution[resCount];
        tile.Resolutions = resolutions;

        for (var resno = 0; resno < resCount; resno++)
        {
            var levelno = resCount - 1 - resno;
            var res = new J2kResolution
            {
                X0 = CeilDivPow2(tilec.X0, levelno),
                Y0 = CeilDivPow2(tilec.Y0, levelno),
                X1 = CeilDivPow2(tilec.X1, levelno),
                Y1 = CeilDivPow2(tilec.Y1, levelno),
            };

            var pdx = style.PrecinctPartition ? style.PrecinctWidthExp[resno] : 15;
            var pdy = style.PrecinctPartition ? style.PrecinctHeightExp[resno] : 15;

            var tlprcxstart = FloorDivPow2(res.X0, pdx) << pdx;
            var tlprcystart = FloorDivPow2(res.Y0, pdy) << pdy;
            var brprcxend = CeilDivPow2(res.X1, pdx) << pdx;
            var brprcyend = CeilDivPow2(res.Y1, pdy) << pdy;

            res.PrecinctCountX = res.X0 == res.X1 ? 0 : (brprcxend - tlprcxstart) >> pdx;
            res.PrecinctCountY = res.Y0 == res.Y1 ? 0 : (brprcyend - tlprcystart) >> pdy;

            Int32 tlcbgxstart, tlcbgystart, cbgwidthexpn, cbgheightexpn;
            if (resno == 0)
            {
                tlcbgxstart = tlprcxstart;
                tlcbgystart = tlprcystart;
                cbgwidthexpn = pdx;
                cbgheightexpn = pdy;
            }
            else
            {
                tlcbgxstart = CeilDivPow2(tlprcxstart, 1);
                tlcbgystart = CeilDivPow2(tlprcystart, 1);
                cbgwidthexpn = pdx - 1;
                cbgheightexpn = pdy - 1;
            }

            var cblkwidthexpn = Math.Min(style.CodeBlockWidthExp, cbgwidthexpn);
            var cblkheightexpn = Math.Min(style.CodeBlockHeightExp, cbgheightexpn);
            var numbands = resno == 0 ? 1 : 3;
            var bands = new J2kBand[numbands];
            res.Bands = bands;

            for (var bandno = 0; bandno < numbands; bandno++)
            {
                var band = new J2kBand { BandNo = resno == 0 ? 0 : bandno + 1 };
                bands[bandno] = band;

                var x0b = band.BandNo is 1 or 3 ? 1 : 0;
                var y0b = band.BandNo is 2 or 3 ? 1 : 0;

                if (band.BandNo == 0)
                {
                    band.X0 = CeilDivPow2(tilec.X0, levelno);
                    band.Y0 = CeilDivPow2(tilec.Y0, levelno);
                    band.X1 = CeilDivPow2(tilec.X1, levelno);
                    band.Y1 = CeilDivPow2(tilec.Y1, levelno);
                }
                else
                {
                    band.X0 = CeilDivPow2(tilec.X0 - (1 << levelno) * x0b, levelno + 1);
                    band.Y0 = CeilDivPow2(tilec.Y0 - (1 << levelno) * y0b, levelno + 1);
                    band.X1 = CeilDivPow2(tilec.X1 - (1 << levelno) * x0b, levelno + 1);
                    band.Y1 = CeilDivPow2(tilec.Y1 - (1 << levelno) * y0b, levelno + 1);
                }

                var stepIndex = resno == 0 ? 0 : 3 * (resno - 1) + bandno + 1;
                var expn = stepIndex < quant.Exponent.Length ? quant.Exponent[stepIndex] : 0;
                var mant = stepIndex < quant.Mantissa.Length ? quant.Mantissa[stepIndex] : 0;
                band.NumBps = expn + quant.GuardBits - 1;

                var gain = band.BandNo == 0 ? 0 : band.BandNo == 3 ? 2 : 1;
                // 不可逆解码端按 T.800 E-3 取 Rb=prec（高通增益由 2*invK 定标吸收）
                var numbps = comp.Precision + (forEncode || style.Transform == 1 ? gain : 0);
                band.StepSize = (1.0 + mant / 2048.0) * Math.Pow(2.0, numbps - expn);

                var precincts = new J2kPrecinct[res.PrecinctCountX * res.PrecinctCountY];
                band.Precincts = precincts;

                for (var precno = 0; precno < precincts.Length; precno++)
                {
                    var cbgxstart = tlcbgxstart + (precno % res.PrecinctCountX) * (1 << cbgwidthexpn);
                    var cbgystart = tlcbgystart + (precno / res.PrecinctCountX) * (1 << cbgheightexpn);
                    var cbgxend = cbgxstart + (1 << cbgwidthexpn);
                    var cbgyend = cbgystart + (1 << cbgheightexpn);

                    var prc = new J2kPrecinct
                    {
                        X0 = Math.Max(cbgxstart, band.X0),
                        Y0 = Math.Max(cbgystart, band.Y0),
                        X1 = Math.Min(cbgxend, band.X1),
                        Y1 = Math.Min(cbgyend, band.Y1),
                    };
                    precincts[precno] = prc;

                    var tlcblkxstart = FloorDivPow2(prc.X0, cblkwidthexpn) << cblkwidthexpn;
                    var tlcblkystart = FloorDivPow2(prc.Y0, cblkheightexpn) << cblkheightexpn;
                    var brcblkxend = CeilDivPow2(prc.X1, cblkwidthexpn) << cblkwidthexpn;
                    var brcblkyend = CeilDivPow2(prc.Y1, cblkheightexpn) << cblkheightexpn;

                    prc.CodeBlockCountX = prc.IsEmpty ? 0 : (brcblkxend - tlcblkxstart) >> cblkwidthexpn;
                    prc.CodeBlockCountY = prc.IsEmpty ? 0 : (brcblkyend - tlcblkystart) >> cblkheightexpn;

                    var cblks = new J2kCodeBlock[prc.CodeBlockCountX * prc.CodeBlockCountY];
                    prc.CodeBlocks = cblks;
                    prc.InclusionTree = new J2kTagTree(Math.Max(1, prc.CodeBlockCountX), Math.Max(1, prc.CodeBlockCountY));
                    prc.ZeroBitplaneTree = new J2kTagTree(Math.Max(1, prc.CodeBlockCountX), Math.Max(1, prc.CodeBlockCountY));

                    for (var cblkno = 0; cblkno < cblks.Length; cblkno++)
                    {
                        var cblkxstart = tlcblkxstart + (cblkno % prc.CodeBlockCountX) * (1 << cblkwidthexpn);
                        var cblkystart = tlcblkystart + (cblkno / prc.CodeBlockCountX) * (1 << cblkheightexpn);
                        var cblkxend = cblkxstart + (1 << cblkwidthexpn);
                        var cblkyend = cblkystart + (1 << cblkheightexpn);

                        cblks[cblkno] = new J2kCodeBlock
                        {
                            X0 = Math.Max(cblkxstart, prc.X0),
                            Y0 = Math.Max(cblkystart, prc.Y0),
                            X1 = Math.Min(cblkxend, prc.X1),
                            Y1 = Math.Min(cblkyend, prc.Y1),
                        };
                    }
                }
            }

            resolutions[resno] = res;
        }

        return tile;
    }

    /// <summary>向上取整除法</summary>
    public static Int32 CeilDiv(Int32 value, Int32 divisor) => (value + divisor - 1) / divisor;

    /// <summary>除以 2 的幂并向上取整</summary>
    public static Int32 CeilDivPow2(Int32 value, Int32 shift) => (value + (1 << shift) - 1) >> shift;

    /// <summary>除以 2 的幂并向下取整</summary>
    public static Int32 FloorDivPow2(Int32 value, Int32 shift) => value >> shift;
}
