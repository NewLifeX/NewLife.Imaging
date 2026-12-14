using System.Buffers;

using NewLife.Imaging.Codecs.Avif;
using NewLife.Imaging.Codecs.Heif;

namespace NewLife.Imaging.Codecs;

/// <summary>AVIF 纯托管编码核心</summary>
/// <remarks>
/// YUV 平面构建 → AV1 帧内瓦片编码 → 序列头/帧头/OBU → AVIF 容器。仅实现 reduced still picture、
/// 单瓦片、无分段/CDEF 的最小合法路径；超出该能力范围（超大图、需要无损）时由调用方回退系统编码线。
/// </remarks>
internal static class AvifEncoderCore
{
    /// <summary>编码为 AVIF</summary>
    /// <param name="frame">源帧</param>
    /// <param name="writer">目标写入器</param>
    /// <param name="quality">质量 0~100</param>
    public static void Encode(ImageFrame frame, IBufferWriter<Byte> writer, Int32 quality)
    {
        if (frame == null) throw new ArgumentNullException(nameof(frame));
        if (writer == null) throw new ArgumentNullException(nameof(writer));

        var bitDepth = frame.Format is PixelFormat.Rgba64 or PixelFormat.Rgb48 or PixelFormat.Gray16 ? 10 : 8;
        var image = RgbaImage.FromFrame(frame, bitDepth);
        var width = image.Width;
        var height = image.Height;
        var qualityClamped = quality < 0 ? 0 : quality > 100 ? 100 : quality;

        // 编码尺寸对齐到 8 的倍数（模式信息按 4×4 网格）
        var codedWidth = (width + 7) & ~7;
        var codedHeight = (height + 7) & ~7;

        var sequence = new Av1SequenceInfo
        {
            SeqProfile = 0,
            BitDepth = bitDepth,
            Monochrome = false,
            SubsamplingX = 1,
            SubsamplingY = 1,
            MaxFrameWidth = codedWidth,
            MaxFrameHeight = codedHeight,
        };

        var frameInfo = BuildFrameInfo(sequence, codedWidth, codedHeight, QIndexFromQuality(qualityClamped));

        var planes = ImagePlanes.Build(image, 1, false, 0, 0, codedWidth, codedHeight);

        // 与解码器一致：平面尺寸按模式信息网格 + 64 像素填充，避免边缘块变换越界
        const Int32 PlanePadding = 64;
        var lumaWidth = codedWidth + PlanePadding;
        var lumaHeight = codedHeight + PlanePadding;
        var planeWidths = new[] { lumaWidth, lumaWidth >> 1, lumaWidth >> 1 };
        var planeHeights = new[] { lumaHeight, lumaHeight >> 1, lumaHeight >> 1 };
        var source = new Int32[3][];
        var rawWidths = new[] { codedWidth, codedWidth >> 1, codedWidth >> 1 };
        var rawHeights = new[] { codedHeight, codedHeight >> 1, codedHeight >> 1 };
        for (var p = 0; p < planes.Length; p++)
        {
            var plane = planes[p];
            var buffer = new Int32[planeWidths[p] * planeHeights[p]];
            var rawW = rawWidths[p];
            var rawH = rawHeights[p];
            var dstW = planeWidths[p];
            for (var y = 0; y < rawH; y++)
            {
                for (var x = 0; x < rawW; x++) buffer[y * dstW + x] = plane[y * rawW + x];
            }

            source[p] = buffer;
        }

        var tileEncoder = new Av1TileEncoder(sequence, frameInfo, source, planeWidths, planeHeights, frameInfo.BaseQIndex);
        var tileData = tileEncoder.EncodeTile();

        var frameHeader = Av1FrameHeaderWriter.Write(sequence, frameInfo.BaseQIndex, disableCdfUpdate: false);

        // 帧 OBU 负载 = 帧头 + 瓦片数据（单瓦片无瓦片组头位）
        var payload = new Byte[frameHeader.Length + tileData.Length];
        Buffer.BlockCopy(frameHeader, 0, payload, 0, frameHeader.Length);
        Buffer.BlockCopy(tileData, 0, payload, frameHeader.Length, tileData.Length);

        var sequenceObu = Av1ObuWriter.WriteSequenceHeader(sequence);
        var frameObu = Av1ObuWriter.Write(Av1ObuType.Frame, payload);

        var av1 = new Byte[sequenceObu.Length + frameObu.Length];
        Buffer.BlockCopy(sequenceObu, 0, av1, 0, sequenceObu.Length);
        Buffer.BlockCopy(frameObu, 0, av1, sequenceObu.Length, frameObu.Length);

        var options = new AvifWriteOptions
        {
            Width = width,
            Height = height,
            BitDepth = bitDepth,
            Monochrome = false,
            SubsamplingX = 1,
            SubsamplingY = 1,
            SeqProfile = 0,
            SeqLevel = 0,
        };

        var file = AvifWriter.Write(av1, options);
        writer.Write(file);
    }

    /// <summary>按质量映射量化索引（0 为无损，255 最差）</summary>
    /// <param name="quality">质量 0~100</param>
    /// <returns>量化索引</returns>
    public static Int32 QIndexFromQuality(Int32 quality)
    {
        var q = quality < 0 ? 0 : quality > 100 ? 100 : quality;
        var index = (Int32)Math.Round((100 - q) * 2.55, MidpointRounding.AwayFromZero);

        return index < 1 ? 1 : index > 255 ? 255 : index;
    }

    private static Av1FrameInfo BuildFrameInfo(Av1SequenceInfo sequence, Int32 width, Int32 height, Int32 baseQIndex)
    {
        var info = new Av1FrameInfo
        {
            FrameWidth = width,
            FrameHeight = height,
            UpscaledWidth = width,
            MiCols = 2 * ((width + 7) >> 3),
            MiRows = 2 * ((height + 7) >> 3),
            BaseQIndex = baseQIndex,
            TxMode = 0,
            TileCols = 1,
            TileRows = 1,
            TileColsLog2 = 0,
            TileRowsLog2 = 0,
            TileSizeBytes = 1,
        };
        info.MiColStarts = [0, info.MiCols];
        info.MiRowStarts = [0, info.MiRows];

        return info;
    }
}
