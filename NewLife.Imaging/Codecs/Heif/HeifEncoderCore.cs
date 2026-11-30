using System.Buffers;

using NewLife.Imaging.Codecs.Heif.Container;
using NewLife.Imaging.Codecs.Heif.Hevc;

namespace NewLife.Imaging.Codecs.Heif;

/// <summary>HEIC 编码核心</summary>
/// <remarks>把公开选项翻译为平面构建、HEVC 帧内编码与 HEIF 容器写入三步。</remarks>
internal static class HeifEncoderCore
{
    /// <summary>编码为 HEIC</summary>
    /// <param name="frame">源帧</param>
    /// <param name="writer">目标写入器</param>
    /// <param name="options">编码选项</param>
    public static void Encode(ImageFrame frame, IBufferWriter<Byte> writer, HeicEncodeOptions options)
    {
        if (frame == null) throw new ArgumentNullException(nameof(frame));
        if (writer == null) throw new ArgumentNullException(nameof(writer));

        var quality = options?.Quality ?? 90;
        var requested = options?.BitDepth ?? 0;
        var sourceDepth = frame.Format is PixelFormat.Rgba64 or PixelFormat.Rgb48 or PixelFormat.Gray16 ? 10 : 8;
        var bitDepth = requested switch
        {
            0 => sourceDepth,
            8 => 8,
            10 => 10,
            _ => throw new NotSupportedException("The pure managed HEIC encoder supports 8-bit and 10-bit output."),
        };

        var chromaFormat = options?.ChromaFormat ?? HeicChromaFormat.Yuv420;
        if (chromaFormat == HeicChromaFormat.Yuv444) throw new NotSupportedException("HEIC 4:4:4 encoding is not implemented yet.");

        var tileSize = options?.TileSize ?? 0;
        if (tileSize != 0 && (tileSize < 16 || tileSize > 4096 || (tileSize & 7) != 0))
            throw new ArgumentOutOfRangeException(nameof(options), tileSize, "TileSize must be 0 or a multiple of 8 from 16 to 4096.");

        var thumbnailMaximum = options?.ThumbnailMaxDimension ?? 0;
        if (thumbnailMaximum < 0)
            throw new ArgumentOutOfRangeException(nameof(options), thumbnailMaximum, "ThumbnailMaxDimension must not be negative.");

        var image = RgbaImage.FromFrame(frame, bitDepth);
        var qp = QpFromQuality(quality);
        var alphaQp = QpFromQuality(options?.AlphaQuality ?? quality);
        var chromaIdc = chromaFormat == HeicChromaFormat.Monochrome ? 0 : 1;
        var primary = EncodeCodedImage(image, chromaIdc, qp, tileSize, false);
        HeifCodedImage alpha = null;
        if (image.HasAlpha()) alpha = EncodeCodedImage(image, 0, alphaQp, tileSize, true);

        HeifCodedImage thumbnail = null;
        HeifCodedImage thumbnailAlpha = null;
        if (thumbnailMaximum > 0 && (image.Width > thumbnailMaximum || image.Height > thumbnailMaximum))
        {
            var thumb = image.CreateThumbnail(thumbnailMaximum);
            thumbnail = EncodeCodedImage(thumb, chromaIdc, qp, 0, false);
            if (thumb.HasAlpha()) thumbnailAlpha = EncodeCodedImage(thumb, 0, alphaQp, 0, true);
        }

        var metadata = options?.Metadata;
        var preserve = options?.PreserveMetadata ?? true;
        var content = new HeifContent
        {
            Primary = primary,
            Alpha = alpha,
            Thumbnail = thumbnail,
            ThumbnailAlpha = thumbnailAlpha,
            IccProfile = preserve ? metadata?.IccProfile : null,
            Exif = preserve ? metadata?.Exif : null,
            Xmp = preserve ? metadata?.Xmp : null,
        };

        if (options?.GainMap is { Frame: not null } gainMap)
        {
            var gain = RgbaImage.FromFrame(gainMap.Frame, bitDepth);
            content.GainMap = new HeifGainMapContent
            {
                Map = EncodeCodedImage(gain, gain.IsGray() ? 0 : 1, QpFromQuality(options.GainMapQuality), 0, false),
                Metadata = CreateGainMapMetadata(gainMap),
                Width = image.Width,
                Height = image.Height,
            };
        }

        var file = HeifWriter.Write(content);
        writer.Write(file);
    }

    /// <summary>由质量映射 QP</summary>
    /// <param name="quality">质量 0~100</param>
    /// <returns>QP，0~51</returns>
    public static Int32 QpFromQuality(Int32 quality) =>
        (Int32)Math.Round(0.51 * (100 - HevcMath.Clip(quality, 0, 100)), MidpointRounding.AwayFromZero);

    private static HeifCodedImage EncodeCodedImage(RgbaImage image, Int32 chromaFormatIdc, Int32 qp, Int32 tileSize, Boolean alpha)
    {
        var grid = tileSize > 0 && (image.Width > tileSize || image.Height > tileSize);
        var columns = grid ? (image.Width + tileSize - 1) / tileSize : 1;
        var rows = grid ? (image.Height + tileSize - 1) / tileSize : 1;
        var codedWidth = grid ? tileSize : (image.Width + 7) & ~7;
        var codedHeight = grid ? tileSize : (image.Height + 7) & ~7;
        var settings = new HevcPictureSettings
        {
            Width = codedWidth,
            Height = codedHeight,
            ChromaFormatIdc = chromaFormatIdc,
            BitDepth = image.Depth,
            Qp = qp,
        };

        var payloads = new List<Byte[]>(columns * rows);
        Byte[] configuration = null;
        for (var row = 0; row < rows; row++)
        {
            for (var column = 0; column < columns; column++)
            {
                var planes = ImagePlanes.Build(image, chromaFormatIdc, alpha, column * codedWidth, row * codedHeight, codedWidth, codedHeight);
                var nals = HevcPictureEncoder.Encode(settings, planes);
                configuration ??= HevcParameterSets.CreateConfigurationRecord(nals[0], nals[1], nals[2], settings);
                payloads.Add(HevcNal.WithLengthPrefix(nals[3]));
            }
        }

        return new HeifCodedImage
        {
            DisplayWidth = image.Width,
            DisplayHeight = image.Height,
            CodedWidth = codedWidth,
            CodedHeight = codedHeight,
            Columns = columns,
            Rows = rows,
            Configuration = configuration,
            Payloads = payloads,
            Channels = chromaFormatIdc == 0 ? 1 : 3,
            BitDepth = image.Depth,
        };
    }

    private static Byte[] CreateGainMapMetadata(HeicGainMap gainMap)
    {
        if (!(gainMap.Gamma > 0)) throw new ArgumentOutOfRangeException(nameof(gainMap), gainMap.Gamma, "Gain map gamma must be positive.");
        if (gainMap.MinLog2 > gainMap.MaxLog2) throw new ArgumentOutOfRangeException(nameof(gainMap), gainMap.MinLog2, "Gain map minimum must not exceed its maximum.");
        if (Math.Abs(gainMap.MinLog2) > 64 || Math.Abs(gainMap.MaxLog2) > 64) throw new ArgumentOutOfRangeException(nameof(gainMap), gainMap.MaxLog2, "Gain map values are limited to 64 stops.");
        if (gainMap.MaxLog2 <= 0) throw new ArgumentOutOfRangeException(nameof(gainMap), gainMap.MaxLog2, "Gain map maximum must be positive.");
        if (gainMap.OffsetSdr < 0 || gainMap.OffsetHdr < 0) throw new ArgumentOutOfRangeException(nameof(gainMap), gainMap.OffsetSdr, "Gain map offsets must not be negative.");

        // ISO 21496-1：版本 0、公共分母标志 0x48，随后是各字段的分子
        const UInt32 denominator = 1000000;
        var buffer = new ByteBuffer(40);
        buffer.WriteUInt16(0);
        buffer.WriteUInt16(0);
        buffer.WriteByte(0x48);
        buffer.WriteUInt32(denominator);
        buffer.WriteUInt32(0);
        buffer.WriteUInt32((UInt32)Scale(gainMap.MaxLog2, denominator));
        buffer.WriteInt32(Scale(gainMap.MinLog2, denominator));
        buffer.WriteInt32(Scale(gainMap.MaxLog2, denominator));
        buffer.WriteUInt32((UInt32)Scale(gainMap.Gamma, denominator));
        buffer.WriteInt32(Scale(gainMap.OffsetSdr, denominator));
        buffer.WriteInt32(Scale(gainMap.OffsetHdr, denominator));

        return buffer.ToArray();
    }

    private static Int32 Scale(Single value, UInt32 denominator) =>
        (Int32)Math.Round(value * denominator, MidpointRounding.AwayFromZero);
}
