using NewLife.Imaging.Codecs.Heif;

namespace NewLife.Imaging.Codecs.Avif;

/// <summary>AVIF 纯托管解码入口</summary>
/// <remarks>容器解析 → AV1 帧内瓦片解码 → 环路滤波 → 色彩转换；Alpha 辅助项作为独立单色码流解码。</remarks>
internal static class AvifImageDecoder
{
    /// <summary>尝试解码 AVIF 数据</summary>
    /// <param name="data">文件数据</param>
    /// <param name="image">解码得到的 RGBA 图像</param>
    /// <param name="bitDepth">主图位深</param>
    /// <returns>解码成功时返回 true</returns>
    public static Boolean TryDecode(ReadOnlySpan<Byte> data, out RgbaImage image, out Int32 bitDepth)
    {
        image = null;
        bitDepth = 8;

        var info = AvifReader.Read(data);
        if (info.PrimaryPayload == null) return false;

        var decoder = DecodePayload(info.PrimaryPayload, out var sequence, out var frame);
        if (decoder == null) return false;

        var width = info.Width > 0 ? info.Width : frame.UpscaledWidth;
        var height = info.Height > 0 ? info.Height : frame.FrameHeight;
        if (width <= 0 || height <= 0) return false;
        if (width > decoder.GetPlaneWidth(0) || height > decoder.GetPlaneHeight(0)) return false;

        Int32[] alpha = null;
        var alphaBitDepth = 8;
        if (info.HasAlpha && info.AlphaPayload != null)
        {
            var alphaDecoder = DecodePayload(info.AlphaPayload, out var alphaSequence, out var alphaFrame);
            if (alphaDecoder != null && alphaFrame.FrameWidth > 0 && alphaFrame.FrameHeight > 0)
            {
                alpha = new Int32[width * height];
                alphaBitDepth = alphaSequence.BitDepth;
                var mask = alphaDecoder.GetPlane(0);
                var stride = alphaDecoder.GetPlaneWidth(0);
                for (var y = 0; y < height; y++)
                {
                    for (var x = 0; x < width; x++)
                    {
                        var px = Math.Min(x, alphaFrame.FrameWidth - 1);
                        var py = Math.Min(y, alphaFrame.FrameHeight - 1);
                        alpha[y * width + x] = mask[py * stride + px];
                    }
                }
            }
        }

        bitDepth = sequence.BitDepth;
        var color = CreateColorInfo(info);
        var chromaWidth = Math.Max(1, ((frame.MiCols * 4) + (1 << info.SubsamplingX) - 1) >> info.SubsamplingX);
        var chromaHeight = Math.Max(1, ((frame.MiRows * 4) + (1 << info.SubsamplingY) - 1) >> info.SubsamplingY);
        image = AvifColorConverter.ToRgba(decoder, width, height, bitDepth, info.Monochrome,
            info.SubsamplingX, info.SubsamplingY, chromaWidth, chromaHeight, color, alpha, alphaBitDepth);

        return true;
    }

    private static HeifColorInfo CreateColorInfo(AvifInfo info)
    {
        var color = HeifColorInfo.Default;
        if (info.MatrixCoefficients >= 0) color.Matrix = (Byte)info.MatrixCoefficients;
        if (info.ColorPrimaries >= 0) color.Primaries = (Byte)info.ColorPrimaries;
        if (info.TransferCharacteristics >= 0) color.Transfer = (Byte)info.TransferCharacteristics;
        color.FullRange = info.ColorRange;

        return color;
    }

    private static Av1TileDecoder DecodePayload(Byte[] payload, out Av1SequenceInfo sequence, out Av1FrameInfo frame)
    {
        sequence = null;
        frame = null;

        Av1Obu? frameObu = null;
        foreach (var obu in AvifReader.EnumerateObus(payload, 0, payload.Length))
        {
            if (obu.Type == Av1ObuType.SequenceHeader) sequence = Av1FrameParser.ParseSequence(payload, obu);
            else if (obu.Type == Av1ObuType.Frame) frameObu = obu;
        }

        if (sequence == null || frameObu == null) return null;
        frame = Av1FrameParser.ParseFrame(payload, sequence, frameObu.Value);

        var decoder = new Av1TileDecoder(payload, sequence, frame);
        for (var tile = 0; tile < frame.Tiles.Count; tile++) decoder.DecodeTile(tile);
        decoder.ApplyLoopFilter();
        decoder.ApplyCdef();

        return decoder;
    }
}
