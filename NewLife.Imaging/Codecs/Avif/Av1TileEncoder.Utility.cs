using System;

namespace NewLife.Imaging.Codecs.Avif;

/// <summary>AV1 瓦片编码器符号写出与 CDF 辅助</summary>
internal sealed partial class Av1TileEncoder
{
    #region 符号写出
    private void Write(CdfId id, Int32 row, Int32 symbol)
    {
        var offset = row * _widths[(Int32)id];
        if (offset < 0 || offset + _widths[(Int32)id] > _cdf[(Int32)id].Length)
            throw new ArgumentOutOfRangeException(nameof(row), $"CDF {id} row {row} 越界（offset={offset}, len={_cdf[(Int32)id].Length}, width={_widths[(Int32)id]}）。");
        if (symbol < 0 || symbol >= _widths[(Int32)id] - 1)
            throw new ArgumentOutOfRangeException(nameof(symbol), $"CDF {id} 符号 {symbol} 超出字母表 {_widths[(Int32)id] - 1}。");
        _symbols.Add((_cdf[(Int32)id], offset, _widths[(Int32)id], symbol, true));
    }

    private void WriteLiteral(Int32 value, Int32 bits)
    {
        // 等概率位按解码器 read_bool 的实现：CDF 为 [1<<14, 1<<15, 0]，按位自高位起
        for (var i = bits - 1; i >= 0; i--)
        {
            var bit = (value >> i) & 1;
            _symbols.Add((EquiprobableCdf, 0, 3, bit, false));
        }
    }

    private static readonly UInt16[] EquiprobableCdf = [1 << 14, 1 << 15, 0];

    private void WritePartition(CdfId id, Int32 ctx, Int32 symbol) => Write(id, ctx, symbol);

    private void WriteSplitOrPartition(Av1BlockSize bSize, Int32 r, Int32 c, Boolean availU, Boolean availL, Boolean horizontal, Boolean split)
    {
        // 解码端由分区 CDF 推导二值 split_or_horz / split_or_vert；等概率近似不可行，
        // 这里直接用推导出的二值 CDF 编码。为简化，这里仍走对应的分区表。
        var bsl = Av1BlockGeometry.MiWidthLog2(bSize);
        var miCols = _frame.MiCols;
        var above = availU && Av1BlockGeometry.MiWidthLog2((Av1BlockSize)_miSizes[(r - 1) * miCols + c]) < bsl;
        var left = availL && Av1BlockGeometry.MiHeightLog2((Av1BlockSize)_miSizes[r * miCols + c - 1]) < bsl;
        var ctx = (left ? 2 : 0) + (above ? 1 : 0);

        var id = bsl switch
        {
            2 => CdfId.PartitionW16,
            3 => CdfId.PartitionW32,
            4 => CdfId.PartitionW64,
            _ => CdfId.PartitionW128,
        };

        var width = _widths[(Int32)id];
        var offset = ctx * width;
        var table = _cdf[(Int32)id];

        Int32 Delta(Int32 index) => table[offset + index] - (index == 0 ? 0 : table[offset + index - 1]);

        var psum = 0;
        if (horizontal)
        {
            psum += Delta((Int32)Av1PartitionType.Vert)
                + Delta((Int32)Av1PartitionType.Split)
                + Delta((Int32)Av1PartitionType.HorzA)
                + Delta((Int32)Av1PartitionType.VertA)
                + Delta((Int32)Av1PartitionType.VertB);
            if (bSize != Av1BlockSize.Block128x128) psum += Delta((Int32)Av1PartitionType.Vert4);
        }
        else
        {
            psum += Delta((Int32)Av1PartitionType.Horz)
                + Delta((Int32)Av1PartitionType.Split)
                + Delta((Int32)Av1PartitionType.HorzA)
                + Delta((Int32)Av1PartitionType.HorzB)
                + Delta((Int32)Av1PartitionType.VertA);
            if (bSize != Av1BlockSize.Block128x128) psum += Delta((Int32)Av1PartitionType.Horz4);
        }

        // 构造临时 CDF 并写入共享符号表
        var temp = new UInt16[] { (UInt16)(32768 - psum), 32768, 0 };
        _symbols.Add((temp, 0, 3, split ? 1 : 0, true));
    }
    #endregion

    #region 上下文与辅助
    private Boolean IsInside(Int32 candidateRow, Int32 candidateCol) =>
        candidateCol >= _miColStart && candidateCol < _miColEnd && candidateRow >= _miRowStart && candidateRow < _miRowEnd;

    private void ClearLeftContext()
    {
        for (var i = 0; i < _frame.MiRows; i++)
        {
            for (var plane = 0; plane < PlaneCount; plane++)
            {
                _leftLevel[plane][i] = 0;
                _leftDc[plane][i] = 0;
            }
        }
    }
    #endregion

    #region CDF 初始化
    private static Int32 QContext(Int32 baseQIndex) => baseQIndex <= 20 ? 0 : baseQIndex <= 60 ? 1 : baseQIndex <= 120 ? 2 : 3;

    private static UInt16[][] BuildDefaults()
    {
        var list = new UInt16[CdfCount][];
        list[(Int32)CdfId.PartitionW8] = Av1DefaultCdf.PartitionW8;
        list[(Int32)CdfId.PartitionW16] = Av1DefaultCdf.PartitionW16;
        list[(Int32)CdfId.PartitionW32] = Av1DefaultCdf.PartitionW32;
        list[(Int32)CdfId.PartitionW64] = Av1DefaultCdf.PartitionW64;
        list[(Int32)CdfId.PartitionW128] = Av1DefaultCdf.PartitionW128;
        list[(Int32)CdfId.Skip] = Av1DefaultCdf.Skip;
        list[(Int32)CdfId.IntraYMode] = Av1DefaultCdf.IntraFrameYMode;
        list[(Int32)CdfId.UvModeCflAllowed] = Av1DefaultCdf.UvModeCflAllowed;
        list[(Int32)CdfId.UvModeCflNotAllowed] = Av1DefaultCdf.UvModeCflNotAllowed;
        list[(Int32)CdfId.AngleDelta] = Av1DefaultCdf.AngleDelta;
        list[(Int32)CdfId.CflSign] = Av1DefaultCdf.CflSign;
        list[(Int32)CdfId.CflAlpha] = Av1DefaultCdf.CflAlpha;
        list[(Int32)CdfId.FilterIntra] = Av1DefaultCdf.FilterIntra;
        list[(Int32)CdfId.FilterIntraMode] = Av1DefaultCdf.FilterIntraMode;
        list[(Int32)CdfId.TxfmSplit] = Av1DefaultCdf.TxfmSplit;
        list[(Int32)CdfId.Tx8x8] = Av1DefaultCdf.Tx8x8;
        list[(Int32)CdfId.Tx16x16] = Av1DefaultCdf.Tx16x16;
        list[(Int32)CdfId.Tx32x32] = Av1DefaultCdf.Tx32x32;
        list[(Int32)CdfId.Tx64x64] = Av1DefaultCdf.Tx64x64;
        list[(Int32)CdfId.IntraTxTypeSet1] = Av1DefaultCdf.IntraTxTypeSet1;
        list[(Int32)CdfId.IntraTxTypeSet2] = Av1DefaultCdf.IntraTxTypeSet2;
        list[(Int32)CdfId.DeltaQ] = Av1DefaultCdf.DeltaQ;
        list[(Int32)CdfId.DeltaLf] = Av1DefaultCdf.DeltaLf;
        list[(Int32)CdfId.SegmentId] = Av1DefaultCdf.SegmentId;
        list[(Int32)CdfId.UseWiener] = Av1DefaultCdf.UseWiener;
        list[(Int32)CdfId.UseSgrproj] = Av1DefaultCdf.UseSgrproj;
        list[(Int32)CdfId.RestorationType] = Av1DefaultCdf.RestorationType;
        list[(Int32)CdfId.TxbSkip] = Av1DefaultCdf.TxbSkip;
        list[(Int32)CdfId.EobPt16] = Av1DefaultCdf.EobPt16;
        list[(Int32)CdfId.EobPt32] = Av1DefaultCdf.EobPt32;
        list[(Int32)CdfId.EobPt64] = Av1DefaultCdf.EobPt64;
        list[(Int32)CdfId.EobPt128] = Av1DefaultCdf.EobPt128;
        list[(Int32)CdfId.EobPt256] = Av1DefaultCdf.EobPt256;
        list[(Int32)CdfId.EobPt512] = Av1DefaultCdf.EobPt512;
        list[(Int32)CdfId.EobPt1024] = Av1DefaultCdf.EobPt1024;
        list[(Int32)CdfId.EobExtra] = Av1DefaultCdf.EobExtra;
        list[(Int32)CdfId.DcSign] = Av1DefaultCdf.DcSign;
        list[(Int32)CdfId.CoeffBase] = Av1DefaultCdf.CoeffBase;
        list[(Int32)CdfId.CoeffBaseEob] = Av1DefaultCdf.CoeffBaseEob;
        list[(Int32)CdfId.CoeffBr] = Av1DefaultCdf.CoeffBr;

        return list;
    }

    private static UInt16[][] BuildCdfs(Int32 qContext)
    {
        var result = new UInt16[CdfCount][];
        for (var i = 0; i < CdfCount; i++)
        {
            var source = _defaults[i];
            var perQ = _rowsPerQContext[i];
            if (perQ == 0)
            {
                result[i] = (UInt16[])source.Clone();
            }
            else
            {
                var width = _widths[i];
                var slice = new UInt16[perQ * width];
                Array.Copy(source, qContext * perQ * width, slice, 0, slice.Length);
                result[i] = slice;
            }
        }

        return result;
    }
    #endregion
}
