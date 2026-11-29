using System.Buffers;
using System.Runtime.CompilerServices;
#if NET8_0_OR_GREATER
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;
#endif
using System.Runtime.InteropServices;
using System.Text;

namespace NewLife.Imaging.Codecs.Jpeg;

/// <summary>JPEG 解码器</summary>
/// <remarks>
/// 支持 baseline 顺序、渐进式与无损 SOF3 JPEG：灰度/YCbCr、4:4:4/4:2:2/4:2:0、标准/自定义 Huffman 表、重启间隔与 1/2~1/8 DCT 域缩放。
/// 扩展顺序暂不支持；CMYK/YCCK 已支持。
/// </remarks>
internal static class JpegDecoder
{
    private static readonly Byte[] _exifPrefix = [0x45, 0x78, 0x69, 0x66, 0, 0];
    private static readonly Byte[] _xmpPrefix = Encoding.ASCII.GetBytes("http://ns.adobe.com/xap/1.0/\0");
    private static readonly Byte[] _photoshopPrefix = Encoding.ASCII.GetBytes("Photoshop 3.0\0");

    /// <summary>解码 JPEG 数据</summary>
    public static ImageFrame Decode(ReadOnlyMemory<Byte> data, IProgress<ImageProgress> progress = null) => Decode(data.Span, progress, null, false, 1);

    /// <summary>解码 JPEG 数据，可指定目标像素格式</summary>
    public static ImageFrame Decode(ReadOnlyMemory<Byte> data, PixelFormat? target, IProgress<ImageProgress> progress = null) => Decode(data.Span, progress, target, false, 1);

    internal static ImageFrame Decode(ReadOnlyMemory<Byte> data, PixelFormat? target, IProgress<ImageProgress> progress, Boolean useGpu, Int32 scale = 1) => Decode(data.Span, progress, target, useGpu, scale);

    private static ImageFrame Decode(ReadOnlySpan<Byte> data, IProgress<ImageProgress> progress, PixelFormat? target, Boolean useGpu, Int32 scale)
    {
        if (data.Length < 2 || data[0] != 0xFF || data[1] != 0xD8) throw new InvalidDataException("Not a JPEG file.");

#if NET8_0_OR_GREATER
        if (useGpu && scale == 1 && NvJpegDecoder.TryDecode(data, target ?? PixelFormat.Rgba32, out var gpuFrame)) return gpuFrame;
#endif

        var state = new JpegState { Scale = scale is 1 or 2 or 4 or 8 ? scale : 1 };
        try
        {
            return DecodeCore(state, data, progress, target);
        }
        finally
        {
            ReleasePlanes(state);
        }
    }

    /// <summary>把池化的分量平面归还数组池</summary>
    /// <param name="state">解码状态</param>
    private static void ReleasePlanes(JpegState state)
    {
        foreach (var component in state.Components)
        {
            if (!component.PlanePooled || component.Plane == null) continue;

            ArrayPool<Byte>.Shared.Return(component.Plane);
            component.Plane = null;
            component.PlanePooled = false;
        }
    }

    private static ImageFrame DecodeCore(JpegState state, ReadOnlySpan<Byte> data, IProgress<ImageProgress> progress, PixelFormat? target)
    {
        var position = 2;

        while (position < data.Length)
        {
            var marker = ReadMarker(data, ref position);
            if (marker == 0xD9) break;
            if (marker == 0x00 || marker == 0x01 || marker is >= 0xD0 and <= 0xD7) continue;

            if (position + 2 > data.Length) throw new InvalidDataException("The JPEG marker is truncated.");
            var length = ReadU16(data, position);
            if (length < 2 || position + length > data.Length) throw new InvalidDataException("The JPEG segment length is invalid.");

            var payload = data.Slice(position + 2, length - 2);
            switch (marker)
            {
                case 0xDB:
                    ParseDqt(state, payload);
                    break;

                case 0xC0:
                    ParseSof(state, payload, false);
                    break;

                case 0xC1:
                    ParseSof(state, payload, false);
                    throw new NotSupportedException("Extended sequential JPEG is not supported yet.");

                case 0xC2:
                    ParseSof(state, payload, true);
                    break;

                case 0xC3:
                    state.Lossless = true;
                    state.Scale = 1;
                    ParseSof(state, payload, false);
                    break;

                case 0xC4:
                    ParseDht(state, payload);
                    break;

                case 0xDD:
                    if (payload.Length >= 2) state.RestartInterval = ReadU16(payload, 0);
                    break;

                case 0xEE:
                    if (payload.Length >= 12 && payload[0] == 'A' && payload[1] == 'd' && payload[2] == 'o' && payload[3] == 'b' && payload[4] == 'e')
                    {
                        state.Adobe = true;
                        state.AdobeTransform = payload[11];
                    }
                    break;

                case 0xDA:
                {
                    var scan = ParseSos(state, payload);
                    var entropyStart = position + length;
                    var entropyEnd = FindNextMarker(data, entropyStart);
                    if (state.Lossless)
                        DecodeLosslessScan(state, data, entropyStart, entropyEnd, scan);
                    else if (state.Progressive)
                        DecodeProgressiveScan(state, data, entropyStart, entropyEnd, scan, progress);
                    else
                        DecodeScan(state, data, entropyStart, entropyEnd, scan, progress);
                    position = entropyEnd;
                    continue;
                }
            }

            position += length;
        }

        if (state.Width <= 0 || state.Height <= 0 || state.Components.Count == 0)
            throw new InvalidDataException("The JPEG frame header is missing.");

        if (state.Progressive) FinalizeProgressive(state);

        return CreateFrame(state, target);
    }

    /// <summary>读取 JPEG 文件头信息</summary>
    public static Boolean TryReadInfo(ReadOnlySpan<Byte> span, out ImageFileInfo info)
    {
        info = null;
        if (span.Length < 2 || span[0] != 0xFF || span[1] != 0xD8) return false;

        var data = span;
        var position = 2;
        var width = 0;
        var height = 0;
        var precision = 8;
        var orientation = 1;
        var dpiX = 0d;
        var dpiY = 0d;

        while (position < data.Length)
        {
            var marker = ReadMarker(data, ref position);
            if (marker == 0xD9 || marker == 0xDA) break;

            if (position + 2 > data.Length) break;
            var length = ReadU16(data, position);
            if (length < 2 || position + length > data.Length) break;

            var payload = data.Slice(position + 2, length - 2);
            if (marker is 0xC0 or 0xC1 or 0xC2 or 0xC3)
            {
                if (payload.Length < 6) break;

                precision = payload[0];
                height = ReadU16(payload, 1);
                width = ReadU16(payload, 3);
            }
            else if (marker == 0xE1)
            {
                ParseExif(payload, ref orientation, ref dpiX, ref dpiY);
            }
            else if (marker == 0xE0)
            {
                ParseJfif(payload, ref dpiX, ref dpiY);
            }

            position += length;
        }

        if (width <= 0 || height <= 0) return false;

        info = new ImageFileInfo(width, height, "JPEG", 1, precision, orientation, dpiX, dpiY);
        return true;
    }

    /// <summary>读取 JPEG 元数据</summary>
    public static Boolean TryReadMetadata(ReadOnlySpan<Byte> span, out ImageMetadata metadata)
    {
        metadata = null;
        if (span.Length < 2 || span[0] != 0xFF || span[1] != 0xD8) return false;

        var data = span;
        var result = new ImageMetadata();
        var orientation = 1;
        var dpiX = 0d;
        var dpiY = 0d;
        var icc = new SortedDictionary<Int32, Byte[]>();
        var position = 2;

        while (position < data.Length)
        {
            var marker = ReadMarker(data, ref position);
            if (marker == 0xD9 || marker == 0xDA) break;

            if (position + 2 > data.Length) break;
            var length = ReadU16(data, position);
            if (length < 2 || position + length > data.Length) break;

            var payload = data.Slice(position + 2, length - 2);
            switch (marker)
            {
                case 0xE0:
                    ParseJfif(payload, ref dpiX, ref dpiY);
                    break;
                case 0xE1:
                    if (StartsWith(payload, _exifPrefix))
                    {
                        result.Exif = payload.Slice(_exifPrefix.Length).ToArray();
                        ParseExif(payload, ref orientation, ref dpiX, ref dpiY);
                    }
                    else if (StartsWith(payload, _xmpPrefix))
                    {
                        result.Xmp = payload.Slice(_xmpPrefix.Length).ToArray();
                    }
                    break;
                case 0xE2:
                    ParseIcc(payload, icc);
                    break;
                case 0xED:
                    if (StartsWith(payload, _photoshopPrefix)) result.Iptc = payload.Slice(_photoshopPrefix.Length).ToArray();
                    break;
                case 0xFE:
                    result.Comment = Encoding.UTF8.GetString(payload.ToArray());
                    break;
            }

            position += length;
        }

        result.Orientation = orientation;
        result.DpiX = dpiX;
        result.DpiY = dpiY;
        if (icc.Count > 0)
        {
            using var profile = new MemoryStream();
            foreach (var chunk in icc.Values) profile.Write(chunk, 0, chunk.Length);
            result.IccProfile = profile.ToArray();
        }

        metadata = result;
        return true;
    }

    private static Boolean StartsWith(ReadOnlySpan<Byte> data, ReadOnlySpan<Byte> prefix)
    {
        if (data.Length < prefix.Length) return false;

        for (var i = 0; i < prefix.Length; i++)
        {
            if (data[i] != prefix[i]) return false;
        }

        return true;
    }

    private static void ParseIcc(ReadOnlySpan<Byte> payload, SortedDictionary<Int32, Byte[]> chunks)
    {
        if (payload.Length < 14) return;
        if (payload[0] != 'I' || payload[1] != 'C' || payload[2] != 'C' || payload[3] != '_' ||
            payload[4] != 'P' || payload[5] != 'R' || payload[6] != 'O' || payload[7] != 'F' ||
            payload[8] != 'I' || payload[9] != 'L' || payload[10] != 'E' || payload[11] != 0) return;

        var sequence = payload[12];
        var data = new Byte[payload.Length - 14];
        payload.Slice(14).CopyTo(data);

        if (!chunks.ContainsKey(sequence)) chunks[sequence] = data;
    }

    private static void ParseJfif(ReadOnlySpan<Byte> payload, ref Double dpiX, ref Double dpiY)
    {
        if (payload.Length < 12 || payload[0] != 'J' || payload[1] != 'F' || payload[2] != 'I' || payload[3] != 'F' || payload[4] != 0) return;

        var units = payload[7];
        var x = ReadU16(payload, 8);
        var y = ReadU16(payload, 10);
        if (x <= 0 || y <= 0) return;

        if (units == 1)
        {
            dpiX = x;
            dpiY = y;
        }
        else if (units == 2)
        {
            dpiX = x * 2.54;
            dpiY = y * 2.54;
        }
    }

    private static void ParseExif(ReadOnlySpan<Byte> payload, ref Int32 orientation, ref Double dpiX, ref Double dpiY)
    {
        if (payload.Length < 14 || payload[0] != 'E' || payload[1] != 'x' || payload[2] != 'i' || payload[3] != 'f' || payload[4] != 0 || payload[5] != 0) return;

        var tiff = payload.Slice(6);
        var little = tiff[0] == 'I' && tiff[1] == 'I';
        var big = tiff[0] == 'M' && tiff[1] == 'M';
        if (!little && !big) return;
        if (ReadU16(tiff, 2, little) != 42) return;

        var ifdOffset = (Int32)ReadU32(tiff, 4, little);
        if (ifdOffset < 0 || ifdOffset + 2 > tiff.Length) return;

        var count = ReadU16(tiff, ifdOffset, little);
        var position = ifdOffset + 2;
        Double? xResolution = null;
        Double? yResolution = null;
        var unit = 2;

        for (var i = 0; i < count && position + 12 <= tiff.Length; i++)
        {
            var tag = ReadU16(tiff, position, little);
            var value = ReadU32(tiff, position + 8, little);

            switch (tag)
            {
                case 0x0112:
                    orientation = ReadU16(tiff, position + 8, little);
                    break;

                case 0x011A:
                    xResolution = ReadRational(tiff, (Int32)value, little);
                    break;

                case 0x011B:
                    yResolution = ReadRational(tiff, (Int32)value, little);
                    break;

                case 0x0128:
                    unit = ReadU16(tiff, position + 8, little);
                    break;
            }

            position += 12;
        }

        if (xResolution.HasValue && yResolution.HasValue && xResolution.Value > 0 && yResolution.Value > 0)
        {
            dpiX = xResolution.Value;
            dpiY = yResolution.Value;
            if (unit == 3)
            {
                dpiX *= 2.54;
                dpiY *= 2.54;
            }
        }
    }

    private static Double ReadRational(ReadOnlySpan<Byte> data, Int32 offset, Boolean little)
    {
        if (offset < 0 || offset + 8 > data.Length) return 0;

        var numerator = ReadU32(data, offset, little);
        var denominator = ReadU32(data, offset + 4, little);
        if (denominator == 0) return 0;

        return (Double)numerator / denominator;
    }

    private static Int32 ReadU16(ReadOnlySpan<Byte> data, Int32 offset, Boolean little) =>
        little ? data[offset] | data[offset + 1] << 8 : data[offset] << 8 | data[offset + 1];

    private static UInt32 ReadU32(ReadOnlySpan<Byte> data, Int32 offset, Boolean little) =>
        little
            ? (UInt32)(data[offset] | data[offset + 1] << 8 | data[offset + 2] << 16 | data[offset + 3] << 24)
            : (UInt32)(data[offset] << 24 | data[offset + 1] << 16 | data[offset + 2] << 8 | data[offset + 3]);

    private static Int32 ReadMarker(ReadOnlySpan<Byte> data, ref Int32 position)
    {
        while (position < data.Length)
        {
            if (data[position] != 0xFF)
            {
                position++;
                continue;
            }

            while (position < data.Length && data[position] == 0xFF) position++;
            if (position >= data.Length) return 0xD9;

            var marker = data[position++];
            if (marker == 0x00) continue;

            return marker;
        }

        return 0xD9;
    }

    private static Int32 ReadU16(ReadOnlySpan<Byte> data, Int32 offset) => (data[offset] << 8) | data[offset + 1];

    private static void ParseDqt(JpegState state, ReadOnlySpan<Byte> payload)
    {
        var position = 0;
        while (position < payload.Length)
        {
            var tableInfo = payload[position++];
            var precision = tableInfo >> 4;
            var tableId = tableInfo & 15;
            if (tableId > 3 || precision > 1) throw new InvalidDataException("Invalid JPEG quantization table.");

            var table = new Int32[64];
            for (var i = 0; i < 64; i++)
            {
                Int32 value;
                if (precision == 0)
                {
                    if (position >= payload.Length) throw new InvalidDataException("The JPEG quantization table is truncated.");
                    value = payload[position++];
                }
                else
                {
                    if (position + 1 >= payload.Length) throw new InvalidDataException("The JPEG quantization table is truncated.");
                    value = (payload[position] << 8) | payload[position + 1];
                    position += 2;
                }

                table[JpegShared.ZigZag[i]] = value;
            }

            state.QuantTables[tableId] = table;
        }
    }

    private static void ParseSof(JpegState state, ReadOnlySpan<Byte> payload, Boolean progressive)
    {
        if (payload.Length < 6) throw new InvalidDataException("The JPEG frame header is truncated.");

        var precision = payload[0];
        var height = ReadU16(payload, 1);
        var width = ReadU16(payload, 3);
        var count = payload[5];
        if (state.Lossless)
        {
            if (precision is < 2 or > 16) throw new NotSupportedException($"Lossless JPEG precision {precision} is not supported.");
        }
        else if (precision != 8) throw new NotSupportedException($"JPEG precision {precision} is not supported.");
        if (width <= 0 || height <= 0) throw new InvalidDataException("The JPEG dimensions are invalid.");
        if (count is not (1 or 3 or 4)) throw new NotSupportedException($"JPEG with {count} components is not supported.");

        state.Width = width;
        state.Height = height;
        state.Precision = precision;
        state.Progressive = progressive;
        state.Components.Clear();

        var maxH = 1;
        var maxV = 1;
        var position = 6;
        for (var i = 0; i < count; i++)
        {
            if (position + 3 > payload.Length) throw new InvalidDataException("The JPEG component list is truncated.");

            var id = payload[position++];
            var sampling = payload[position++];
            var quantId = payload[position++];
            var h = sampling >> 4;
            var v = sampling & 15;
            if (h is < 1 or > 4 || v is < 1 or > 4) throw new InvalidDataException("Invalid JPEG sampling factors.");
            if (quantId > 3) throw new InvalidDataException("Invalid JPEG quantization table id.");

            state.Components.Add(new JpegComponent
            {
                Id = id,
                H = h,
                V = v,
                QuantTableId = quantId,
            });

            if (h > maxH) maxH = h;
            if (v > maxV) maxV = v;
        }

        state.MaxH = maxH;
        state.MaxV = maxV;

        foreach (var component in state.Components)
        {
            var fullWidth = (width * component.H + maxH - 1) / maxH;
            var fullHeight = (height * component.V + maxV - 1) / maxV;
            component.PlaneWidth = (fullWidth + state.Scale - 1) / state.Scale;
            component.PlaneHeight = (fullHeight + state.Scale - 1) / state.Scale;
            component.BlocksWide = (fullWidth + 7) / 8;
            component.BlocksHigh = (fullHeight + 7) / 8;
            var planeSize = component.PlaneWidth * component.PlaneHeight;
            component.Plane = ArrayPool<Byte>.Shared.Rent(planeSize);
            component.PlanePooled = true;
            // 池化数组可能含旧数据，清零以保持与原非池化版本一致
            component.Plane.AsSpan(0, planeSize).Clear();
            if (progressive)
            {
                var mcusX = (width + maxH * 8 - 1) / (maxH * 8);
                var mcusY = (height + maxV * 8 - 1) / (maxV * 8);
                component.CoefficientsWide = mcusX * component.H;
                component.CoefficientsHigh = mcusY * component.V;
                component.Coefficients = new Int32[component.CoefficientsWide * component.CoefficientsHigh * 64];
            }
        }
    }

    private static void ParseDht(JpegState state, ReadOnlySpan<Byte> payload)
    {
        var position = 0;
        while (position < payload.Length)
        {
            if (position + 17 > payload.Length) throw new InvalidDataException("The JPEG Huffman table is truncated.");

            var tableInfo = payload[position++];
            var tableClass = tableInfo >> 4;
            var tableId = tableInfo & 15;
            if (tableClass > 1 || tableId > 3) throw new InvalidDataException("Invalid JPEG Huffman table id.");

            var bits = new Byte[16];
            var total = 0;
            for (var i = 0; i < 16; i++)
            {
                bits[i] = payload[position++];
                total += bits[i];
            }

            if (position + total > payload.Length) throw new InvalidDataException("The JPEG Huffman table is truncated.");

            var values = new Byte[total];
            for (var i = 0; i < total; i++) values[i] = payload[position++];

            var table = new JpegHuffmanTable(bits, values);
            if (tableClass == 0) state.DcTables[tableId] = table;
            else state.AcTables[tableId] = table;
        }
    }

    private static JpegScanComponent[] ParseSos(JpegState state, ReadOnlySpan<Byte> payload)
    {
        if (payload.Length < 4) throw new InvalidDataException("The JPEG scan header is truncated.");

        var count = payload[0];
        if (count < 1 || payload.Length < 4 + count * 2) throw new InvalidDataException("The JPEG scan header is invalid.");

        var scan = new JpegScanComponent[count];
        var position = 1;
        for (var i = 0; i < count; i++)
        {
            var id = payload[position++];
            var tables = payload[position++];
            var component = state.Components.Find(e => e.Id == id) ?? throw new InvalidDataException($"JPEG component {id} is missing.");
            scan[i] = new JpegScanComponent
            {
                Component = component,
                DcTableId = tables >> 4,
                AcTableId = tables & 15,
            };
        }

        var ss = payload[position++];
        var se = payload[position++];
        var ahAl = payload[position++];
        if (state.Lossless)
        {
            if (se != 0 || (ahAl >> 4) != 0 || ss is < 1 or > 7 || (ahAl & 15) > 15) throw new InvalidDataException("Invalid lossless JPEG scan parameters.");
        }
        else if (!state.Progressive && (ss != 0 || se != 63 || ahAl != 0)) throw new InvalidDataException("Invalid sequential JPEG scan parameters.");
        else if (state.Progressive && (ss > se || se > 63 || (ahAl >> 4) > 13 || (ahAl & 15) > 13)) throw new InvalidDataException("Invalid progressive JPEG scan parameters.");

        state.ScanSs = ss;
        state.ScanSe = se;
        state.ScanAh = ahAl >> 4;
        state.ScanAl = ahAl & 15;

        return scan;
    }

    private static Int32 FindNextMarker(ReadOnlySpan<Byte> data, Int32 start)
    {
        for (var i = start; i + 1 < data.Length; i++)
        {
            if (data[i] != 0xFF) continue;

            var next = data[i + 1];
            if (next == 0x00)
            {
                i++;
                continue;
            }
            if (next == 0xFF) continue;
            if (next is >= 0xD0 and <= 0xD7)
            {
                i++;
                continue;
            }

            return i;
        }

        return data.Length;
    }

    private static void DecodeLosslessScan(JpegState state, ReadOnlySpan<Byte> data, Int32 start, Int32 end, JpegScanComponent[] scan)
    {
        if (scan.Length != 1) throw new NotSupportedException("Interleaved lossless JPEG scans are not supported.");

        var item = scan[0];
        var component = item.Component;
        var table = state.DcTables[item.DcTableId] ?? throw new InvalidDataException("The lossless JPEG scan references a missing DC table.");
        var width = component.PlaneWidth;
        var height = component.PlaneHeight;
        var samples = new Int32[width * height];
        var precision = state.Precision;
        var max = (1 << precision) - 1;
        var predictor = state.ScanSs;
        var pointTransform = state.ScanAl;
        var initial = 1 << (precision - pointTransform - 1);

        var reader = new JpegBitReader(data, start, end);
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                var category = table.Decode(ref reader);
                if (category > 16) throw new InvalidDataException("The lossless JPEG difference category is invalid.");

                var prediction = x == 0 && y == 0
                    ? initial
                    : PredictLossless(samples, width, x, y, predictor, 0);
                var value = (prediction + reader.ReceiveExtend(category)) & max;
                samples[y * width + x] = value;
            }
        }

        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                var value = samples[y * width + x];
                component.Plane[y * component.PlaneWidth + x] = (Byte)((value << pointTransform) * 255 / max);
            }
        }
    }

    private static Int32 PredictLossless(Int32[] samples, Int32 stride, Int32 x, Int32 y, Int32 predictor, Int32 fallback)
    {
        var ra = x > 0 ? samples[y * stride + x - 1] : fallback;
        var rb = y > 0 ? samples[(y - 1) * stride + x] : fallback;
        var rc = x > 0 && y > 0 ? samples[(y - 1) * stride + x - 1] : fallback;
        return predictor switch
        {
            1 => ra,
            2 => rb,
            3 => rc,
            4 => ra + rb - rc,
            5 => ra + ((rb - rc) >> 1),
            6 => rb + ((ra - rc) >> 1),
            7 => (ra + rb) >> 1,
            _ => throw new InvalidDataException($"The lossless JPEG predictor {predictor} is invalid."),
        };
    }

    private static void DecodeScan(JpegState state, ReadOnlySpan<Byte> data, Int32 start, Int32 end, JpegScanComponent[] scan, IProgress<ImageProgress> progress)
    {
        foreach (var component in state.Components) component.DcPrediction = 0;

        var reader = new JpegBitReader(data, start, end);
        var restartCounter = 0;

        if (scan.Length == 1)
        {
            var component = scan[0].Component;
            for (var blockY = 0; blockY < component.BlocksHigh; blockY++)
            {
                for (var blockX = 0; blockX < component.BlocksWide; blockX++)
                {
                    DecodeBlock(state, ref reader, scan[0], blockX, blockY);

                    if (state.RestartInterval > 0 && ++restartCounter == state.RestartInterval)
                    {
                        reader.TrySkipRestart();
                        ResetPredictions(state);
                        restartCounter = 0;
                    }
                }
                progress?.Report(new ImageProgress(blockY + 1, component.BlocksHigh, "decode"));
            }
        }
        else
        {
            var mcuWidth = state.MaxH * 8;
            var mcuHeight = state.MaxV * 8;
            var mcusX = (state.Width + mcuWidth - 1) / mcuWidth;
            var mcusY = (state.Height + mcuHeight - 1) / mcuHeight;

            for (var mcuY = 0; mcuY < mcusY; mcuY++)
            {
                for (var mcuX = 0; mcuX < mcusX; mcuX++)
                {
                    foreach (var item in scan)
                    {
                        var component = item.Component;
                        for (var v = 0; v < component.V; v++)
                        {
                            for (var h = 0; h < component.H; h++)
                            {
                                DecodeBlock(state, ref reader, item, mcuX * component.H + h, mcuY * component.V + v);
                            }
                        }
                    }

                    if (state.RestartInterval > 0 && ++restartCounter == state.RestartInterval)
                    {
                        reader.TrySkipRestart();
                        ResetPredictions(state);
                        restartCounter = 0;
                    }
                }
                progress?.Report(new ImageProgress(mcuY + 1, mcusY, "decode"));
            }
        }
    }

    private static void ResetPredictions(JpegState state)
    {
        foreach (var component in state.Components) component.DcPrediction = 0;
    }

    private static void DecodeProgressiveScan(JpegState state, ReadOnlySpan<Byte> data, Int32 start, Int32 end, JpegScanComponent[] scan, IProgress<ImageProgress> progress)
    {
        foreach (var component in state.Components) component.DcPrediction = 0;

        var reader = new JpegBitReader(data, start, end);
        var restartCounter = 0;
        var eobRun = 0;

        if (scan.Length == 1)
        {
            var component = scan[0].Component;
            for (var blockY = 0; blockY < component.BlocksHigh; blockY++)
            {
                for (var blockX = 0; blockX < component.BlocksWide; blockX++)
                {
                    DecodeProgressiveBlock(state, ref reader, scan[0], blockX, blockY, ref eobRun);

                    if (state.RestartInterval > 0 && ++restartCounter == state.RestartInterval)
                    {
                        reader.TrySkipRestart();
                        ResetPredictions(state);
                        eobRun = 0;
                        restartCounter = 0;
                    }
                }
                progress?.Report(new ImageProgress(blockY + 1, component.BlocksHigh, "decode"));
            }
        }
        else
        {
            var mcuWidth = state.MaxH * 8;
            var mcuHeight = state.MaxV * 8;
            var mcusX = (state.Width + mcuWidth - 1) / mcuWidth;
            var mcusY = (state.Height + mcuHeight - 1) / mcuHeight;
            for (var mcuY = 0; mcuY < mcusY; mcuY++)
            {
                for (var mcuX = 0; mcuX < mcusX; mcuX++)
                {
                    foreach (var item in scan)
                    {
                        var component = item.Component;
                        for (var v = 0; v < component.V; v++)
                        {
                            for (var h = 0; h < component.H; h++)
                            {
                                DecodeProgressiveBlock(state, ref reader, item, mcuX * component.H + h, mcuY * component.V + v, ref eobRun);
                            }
                        }
                    }

                    if (state.RestartInterval > 0 && ++restartCounter == state.RestartInterval)
                    {
                        reader.TrySkipRestart();
                        ResetPredictions(state);
                        eobRun = 0;
                        restartCounter = 0;
                    }
                }
                progress?.Report(new ImageProgress(mcuY + 1, mcusY, "decode"));
            }
        }
    }

    private static void DecodeProgressiveBlock(JpegState state, ref JpegBitReader reader, JpegScanComponent scan, Int32 blockX, Int32 blockY, ref Int32 eobRun)
    {
        var component = scan.Component;
        var coefficients = component.Coefficients ?? throw new InvalidDataException("The progressive JPEG coefficient buffer is missing.");
        var index = (blockY * component.CoefficientsWide + blockX) * 64;

        if (state.ScanSs == 0 && state.ScanSe == 0)
        {
            if (state.ScanAh == 0)
            {
                var table = state.DcTables[scan.DcTableId] ?? throw new InvalidDataException("The JPEG DC Huffman table is missing.");
                var difference = reader.ReceiveExtend(table.Decode(ref reader));
                component.DcPrediction += difference;
                coefficients[index] = component.DcPrediction << state.ScanAl;
            }
            else if (reader.ReadBit() != 0)
            {
                coefficients[index] += 1 << state.ScanAl;
            }
            return;
        }

        if (state.ScanSs != 0 && state.ScanSe >= state.ScanSs)
        {
            var table = state.AcTables[scan.AcTableId] ?? throw new InvalidDataException("The JPEG AC Huffman table is missing.");
            if (state.ScanAh == 0)
                DecodeAcFirst(ref reader, table, coefficients, index, state.ScanSs, state.ScanSe, state.ScanAl, ref eobRun);
            else
                DecodeAcRefine(ref reader, table, coefficients, index, state.ScanSs, state.ScanSe, state.ScanAl, ref eobRun);
            return;
        }

        throw new InvalidDataException("Unsupported progressive JPEG scan bands.");
    }

    private static void DecodeAcFirst(ref JpegBitReader reader, JpegHuffmanTable table, Int32[] coefficients, Int32 index, Int32 ss, Int32 se, Int32 al, ref Int32 eobRun)
    {
        if (eobRun > 0)
        {
            eobRun--;
            return;
        }

        var k = ss;
        while (k <= se)
        {
            var rs = table.Decode(ref reader);
            var run = rs >> 4;
            var size = rs & 15;
            if (size == 0)
            {
                if (run == 15)
                {
                    k += 16;
                    continue;
                }

                eobRun = (1 << run) + reader.ReadBits(run) - 1;
                break;
            }

            k += run;
            if (k > se) throw new InvalidDataException("Invalid progressive JPEG AC run length.");
            coefficients[index + JpegShared.ZigZag[k]] = reader.ReceiveExtend(size) << al;
            k++;
        }
    }

    private static void DecodeAcRefine(ref JpegBitReader reader, JpegHuffmanTable table, Int32[] coefficients, Int32 index, Int32 ss, Int32 se, Int32 al, ref Int32 eobRun)
    {
        var bit = 1 << al;
        var k = ss;

        if (eobRun > 0)
        {
            for (; k <= se; k++) RefineCoefficient(ref reader, coefficients, index + JpegShared.ZigZag[k], bit);
            eobRun--;
            return;
        }

        while (k <= se)
        {
            var rs = table.Decode(ref reader);
            var run = rs >> 4;
            var size = rs & 15;
            var sign = 0;
            if (size != 0)
            {
                if (size != 1) throw new InvalidDataException("Invalid progressive JPEG refinement size.");
                sign = reader.ReadBit() != 0 ? bit : -bit;
            }
            else if (run != 15)
            {
                eobRun = (1 << run) + reader.ReadBits(run) - 1;
                for (; k <= se; k++) RefineCoefficient(ref reader, coefficients, index + JpegShared.ZigZag[k], bit);
                return;
            }

            // 前进：读取已非零系数的修正位，跳过 run 个零系数
            while (k <= se)
            {
                var position = index + JpegShared.ZigZag[k];
                if (coefficients[position] != 0)
                    RefineCoefficient(ref reader, coefficients, position, bit);
                else if (--run < 0)
                    break;
                k++;
            }

            if (sign != 0)
            {
                if (k > se) throw new InvalidDataException("Invalid progressive JPEG AC run length.");
                coefficients[index + JpegShared.ZigZag[k]] = sign;
            }
            k++;
        }
    }

    private static void RefineCoefficient(ref JpegBitReader reader, Int32[] coefficients, Int32 position, Int32 bit)
    {
        if (coefficients[position] != 0 && reader.ReadBit() != 0 && (coefficients[position] & bit) == 0)
            coefficients[position] += coefficients[position] > 0 ? bit : -bit;
    }

    private static void FinalizeProgressive(JpegState state)
    {
        Span<Int32> coefficients = stackalloc Int32[64];
        foreach (var component in state.Components)
        {
            var source = component.Coefficients ?? throw new InvalidDataException("The progressive JPEG coefficient buffer is missing.");
            var quant = state.QuantTables[component.QuantTableId] ?? throw new InvalidDataException("The JPEG quantization table is missing.");
            for (var blockY = 0; blockY < component.BlocksHigh; blockY++)
            {
                for (var blockX = 0; blockX < component.BlocksWide; blockX++)
                {
                    var offset = (blockY * component.CoefficientsWide + blockX) * 64;
                    for (var i = 0; i < 64; i++) coefficients[i] = source[offset + i] * quant[i];
                    JpegDct.InverseScaled(coefficients, component.Plane, component.PlaneWidth, component.PlaneHeight, blockX, blockY, state.Scale);
                }
            }
        }
    }

    private static void DecodeBlock(JpegState state, ref JpegBitReader reader, JpegScanComponent scan, Int32 blockX, Int32 blockY)
    {
        var component = scan.Component;
        var dcTable = state.DcTables[scan.DcTableId] ?? throw new InvalidDataException("The JPEG DC Huffman table is missing.");
        var acTable = state.AcTables[scan.AcTableId] ?? throw new InvalidDataException("The JPEG AC Huffman table is missing.");
        var quantTable = state.QuantTables[component.QuantTableId] ?? throw new InvalidDataException("The JPEG quantization table is missing.");

        Span<Int32> coefficients = stackalloc Int32[64];

        // 一次预取 16 位，短码直接在同一窗口里取符号和附加值位，长码整段退回常规路径
        ref var dcLookup = ref dcTable.Lookup;
        ref var acLookup = ref acTable.Lookup;

        var dcPeek = reader.PeekBits(16);
        var dcEntry = Unsafe.Add(ref dcLookup, dcPeek >> 7);
        var dcLength = dcEntry & 0xFF;
        var category = dcLength != 0 ? dcEntry >> 8 : dcTable.Decode(ref reader);
        if (dcLength != 0 && dcLength + category <= 16)
        {
            reader.ConsumeBits(dcLength + category);
            var value = (Int32)(((UInt32)dcPeek << dcLength) >> (16 - category) & (UInt32)((1 << category) - 1));
            if (category > 0 && value < 1 << (category - 1)) value -= (1 << category) - 1;
            component.DcPrediction += value;
        }
        else
        {
            if (dcLength != 0) reader.ConsumeBits(dcLength);
            component.DcPrediction += reader.ReceiveExtend(category);
        }

        coefficients[0] = component.DcPrediction;

        for (var k = 1; k < 64;)
        {
            var peek = reader.PeekBits(16);
            var entry = Unsafe.Add(ref acLookup, peek >> 7);
            var length = entry & 0xFF;
            var rs = length != 0 ? entry >> 8 : acTable.Decode(ref reader);
            var run = rs >> 4;
            var size = rs & 15;
            if (size == 0)
            {
                if (length != 0) reader.ConsumeBits(length);

                if (run == 15)
                {
                    k += 16;
                    continue;
                }
                break;
            }

            k += run;
            if (k > 63) throw new InvalidDataException("Invalid JPEG AC run length.");

            Int32 value;
            if (length != 0 && length + size <= 16)
            {
                reader.ConsumeBits(length + size);
                value = (Int32)(((UInt32)peek << length) >> (16 - size) & (UInt32)((1 << size) - 1));
                if (value < 1 << (size - 1)) value -= (1 << size) - 1;
            }
            else
            {
                if (length != 0) reader.ConsumeBits(length);
                value = reader.ReceiveExtend(size);
            }

            coefficients[JpegShared.ZigZag[k]] = value;
            k++;
        }

        // 反量化走向量，64 次乘法压成 8 次
#if NET8_0_OR_GREATER
        if (Avx2.IsSupported)
        {
            ref var coeffRef = ref MemoryMarshal.GetReference(coefficients);
            ref var quantRef = ref MemoryMarshal.GetReference(quantTable.AsSpan());
            for (var i = 0; i < 64; i += 8)
            {
                var scaled = Vector256.LoadUnsafe(ref Unsafe.Add(ref coeffRef, i)) * Vector256.LoadUnsafe(ref Unsafe.Add(ref quantRef, i));
                Vector256.StoreUnsafe(scaled, ref Unsafe.Add(ref coeffRef, i));
            }
        }
        else
#endif
        {
            for (var i = 0; i < 64; i++) coefficients[i] *= quantTable[i];
        }

        JpegDct.InverseScaled(coefficients, component.Plane, component.PlaneWidth, component.PlaneHeight, blockX, blockY, state.Scale);
    }

    private static ImageFrame CreateFrame(JpegState state, PixelFormat? targetFormat)
    {
        var width = (state.Width + state.Scale - 1) / state.Scale;
        var height = (state.Height + state.Scale - 1) / state.Scale;

        if (state.Components.Count == 1)
        {
            var frame = new ImageFrame(width, height, PixelFormat.Gray8);
            var sampler = new PlaneSampler(state.Components[0], state.MaxH, state.MaxV, width);
            var row = ArrayPool<Int32>.Shared.Rent(width);
            try
            {
                for (var y = 0; y < height; y++)
                {
                    var luma = row.AsSpan(0, width);
                    sampler.ReadRow(y, luma);

                    var target = frame.GetRowSpan(y);
                    for (var x = 0; x < width; x++) target[x] = Clamp(luma[x]);
                }
            }
            finally
            {
                ArrayPool<Int32>.Shared.Return(row);
            }

            return frame;
        }

        if (state.Components.Count == 3)
        {
            var rgbaTarget = targetFormat == PixelFormat.Rgba32;
            var frame = new ImageFrame(width, height, rgbaTarget ? PixelFormat.Rgba32 : PixelFormat.Rgb24);
            var pixels32 = rgbaTarget ? MemoryMarshal.Cast<Byte, UInt32>(frame.GetPixelSpan()) : default;
            var ySampler = new PlaneSampler(state.Components[0], state.MaxH, state.MaxV, width);
            var cbSampler = new PlaneSampler(state.Components[1], state.MaxH, state.MaxV, width);
            var crSampler = new PlaneSampler(state.Components[2], state.MaxH, state.MaxV, width);

            // 定点系数的乘法表是常量，逐像素只剩查表与加减
            // 三个分量逐行采样到整型行缓冲，再统一做定点色彩转换，避免逐像素重复计算采样坐标
            var yRow = ArrayPool<Int32>.Shared.Rent(width);
            var cbRow = ArrayPool<Int32>.Shared.Rent(width);
            var crRow = ArrayPool<Int32>.Shared.Rent(width);
#if NET8_0_OR_GREATER
            // 暂存区与常量向量放在行循环外，避免逐行重复分配栈空间
            Span<Int32> rgbScratch = stackalloc Int32[24];
            var alpha = Vector256.Create(unchecked((Int32)0xFF000000));
            var crR = Vector256.Create(91881);
            var cbG = Vector256.Create(22554);
            var crG = Vector256.Create(46802);
            var cbB = Vector256.Create(116130);
            var half = Vector256.Create(32768);
            var center = Vector256.Create(128);
            var upper = Vector256.Create(255);
#endif
            try
            {
                for (var y = 0; y < height; y++)
                {
                    var lumaRow = yRow.AsSpan(0, width);
                    var cbLine = cbRow.AsSpan(0, width);
                    var crLine = crRow.AsSpan(0, width);
                    ySampler.ReadRow(y, lumaRow);
                    cbSampler.ReadRow(y, cbLine);
                    crSampler.ReadRow(y, crLine);

                    var row = frame.GetRowSpan(y);
                    var row32 = rgbaTarget ? pixels32.Slice(y * width, width) : default;
                    var offset = 0;
                    var x = 0;
#if NET8_0_OR_GREATER
                    for (; x <= width - 8; x += 8)
                    {
                        var luma = Vector256.LoadUnsafe(ref lumaRow[x]);
                        var cb = Vector256.LoadUnsafe(ref cbLine[x]) - center;
                        var cr = Vector256.LoadUnsafe(ref crLine[x]) - center;

                        var rv = Vector256.ShiftRightArithmetic(cr * crR + half, 16) + luma;
                        var gv = luma - Vector256.ShiftRightArithmetic(cb * cbG + cr * crG + half, 16);
                        var bv = Vector256.ShiftRightArithmetic(cb * cbB + half, 16) + luma;

                        rv = Vector256.Min(Vector256.Max(rv, Vector256<Int32>.Zero), upper);
                        gv = Vector256.Min(Vector256.Max(gv, Vector256<Int32>.Zero), upper);
                        bv = Vector256.Min(Vector256.Max(bv, Vector256<Int32>.Zero), upper);

                        if (rgbaTarget)
                        {
                            // 三通道在向量里就地打包成 32 位整像素，一次存 8 个像素
                            var packed = rv | (gv << 8) | (bv << 16) | alpha;
                            Vector256.StoreUnsafe(packed, ref Unsafe.As<UInt32, Int32>(ref MemoryMarshal.GetReference(row32.Slice(x))));
                        }
                        else
                        {
                            Vector256.StoreUnsafe(rv, ref Unsafe.Add(ref MemoryMarshal.GetReference(rgbScratch), 0));
                            Vector256.StoreUnsafe(gv, ref Unsafe.Add(ref MemoryMarshal.GetReference(rgbScratch), 8));
                            Vector256.StoreUnsafe(bv, ref Unsafe.Add(ref MemoryMarshal.GetReference(rgbScratch), 16));

                            for (var k = 0; k < 8; k++)
                            {
                                row[offset] = (Byte)rgbScratch[k];
                                row[offset + 1] = (Byte)rgbScratch[k + 8];
                                row[offset + 2] = (Byte)rgbScratch[k + 16];
                                offset += 3;
                            }
                        }
                    }
#endif
                    var lastPixel = width - 1;
                    for (; x < width; x++)
                    {
                        var luma = lumaRow[x];
                        var cb = cbLine[x];
                        var cr = crLine[x];

                        // 定点 YCbCr→RGB，与浮点实现相差不超过 1 级
                        var r = Clamp(luma + ((_crToR[cr] + 32768) >> 16));
                        var g = Clamp(luma - ((_cbToG[cb] + _crToG[cr] + 32768) >> 16));
                        var b = Clamp(luma + ((_cbToB[cb] + 32768) >> 16));

                        // 三个通道打包成 32 位一次写入，最后一个像素可能越过行尾，单独处理
                        if (rgbaTarget)
                        {
                            row32[x] = (UInt32)r | (UInt32)g << 8 | (UInt32)b << 16 | 0xFF000000u;
                        }
                        else if (x < lastPixel && offset + 4 <= row.Length)
                        {
                            var packed = (UInt32)r | ((UInt32)g << 8) | ((UInt32)b << 16);
                            Unsafe.WriteUnaligned(ref row[offset], packed);
                        }
                        else
                        {
                            row[offset] = r;
                            row[offset + 1] = g;
                            row[offset + 2] = b;
                        }

                        offset += 3;
                    }
                }
            }
            finally
            {
                ArrayPool<Int32>.Shared.Return(crRow);
                ArrayPool<Int32>.Shared.Return(cbRow);
                ArrayPool<Int32>.Shared.Return(yRow);
            }

            return frame;
        }

        if (state.Components.Count == 4) return CreateCmykFrame(state);

        throw new NotSupportedException("JPEG with more than four components is not supported yet.");
    }

    private static ImageFrame CreateCmykFrame(JpegState state)
    {
        var width = state.Width;
        var height = state.Height;
        var frame = new ImageFrame(width, height, PixelFormat.Rgb24);
        var cSampler = new PlaneSampler(state.Components[0], state.MaxH, state.MaxV, width);
        var mSampler = new PlaneSampler(state.Components[1], state.MaxH, state.MaxV, width);
        var ySampler = new PlaneSampler(state.Components[2], state.MaxH, state.MaxV, width);
        var kSampler = new PlaneSampler(state.Components[3], state.MaxH, state.MaxV, width);
        var cRow = ArrayPool<Int32>.Shared.Rent(width);
        var mRow = ArrayPool<Int32>.Shared.Rent(width);
        var yRow = ArrayPool<Int32>.Shared.Rent(width);
        var kRow = ArrayPool<Int32>.Shared.Rent(width);
        try
        {
            for (var y = 0; y < height; y++)
            {
                var cLine = cRow.AsSpan(0, width);
                var mLine = mRow.AsSpan(0, width);
                var yLine = yRow.AsSpan(0, width);
                var kLine = kRow.AsSpan(0, width);
                cSampler.ReadRow(y, cLine);
                mSampler.ReadRow(y, mLine);
                ySampler.ReadRow(y, yLine);
                kSampler.ReadRow(y, kLine);

                var row = frame.GetRowSpan(y);
                var offset = 0;
                for (var x = 0; x < width; x++)
                {
                    var c = (Int32)Clamp(cLine[x]);
                    var m = (Int32)Clamp(mLine[x]);
                    var yy = (Int32)Clamp(yLine[x]);
                    var k = (Int32)Clamp(kLine[x]);

                    if (state.Adobe)
                    {
                        if (state.AdobeTransform == 2)
                        {
                            // YCCK：前三通道先按 YCbCr 转 RGB，再转回 CMY 与 K 合成
                            var luma = c;
                            var cb = m;
                            var cr = yy;
                            var r0 = Clamp(luma + ((_crToR[cr] + 32768) >> 16));
                            var g0 = Clamp(luma - ((_cbToG[cb] + _crToG[cr] + 32768) >> 16));
                            var b0 = Clamp(luma + ((_cbToB[cb] + 32768) >> 16));
                            c = 255 - r0;
                            m = 255 - g0;
                            yy = 255 - b0;
                        }
                        else
                        {
                            // Adobe CMYK JPEG 以 C/M/Y 反相值存储
                            c = 255 - c;
                            m = 255 - m;
                            yy = 255 - yy;
                        }

                        // Adobe 的 K 通道同样按 255 反相存储
                        k = 255 - k;
                    }

                    row[offset] = (Byte)(255 - Math.Min(255, c + k));
                    row[offset + 1] = (Byte)(255 - Math.Min(255, m + k));
                    row[offset + 2] = (Byte)(255 - Math.Min(255, yy + k));
                    offset += 3;
                }
            }
        }
        finally
        {
            ArrayPool<Int32>.Shared.Return(kRow);
            ArrayPool<Int32>.Shared.Return(yRow);
            ArrayPool<Int32>.Shared.Return(mRow);
            ArrayPool<Int32>.Shared.Return(cRow);
        }

        return frame;
    }

    /// <summary>定点系数的乘法表，表项为 (系数 * (采样值 - 128))</summary>
    private static Int32[] BuildColorTable(Int32 coefficient)
    {
        var table = new Int32[256];
        for (var i = 0; i < 256; i++) table[i] = coefficient * (i - 128);

        return table;
    }

    private static readonly Int32[] _crToR = BuildColorTable(91881);
    private static readonly Int32[] _cbToB = BuildColorTable(116130);
    private static readonly Int32[] _crToG = BuildColorTable(46802);
    private static readonly Int32[] _cbToG = BuildColorTable(22554);

    /// <summary>分量平面采样器，预计算采样比例与横向权重，按行输出</summary>
    private struct PlaneSampler
    {
        private readonly JpegComponent _component;
        private readonly Int32 _maxH;
        private readonly Int32 _maxV;
        private readonly Int32 _scaleX;
        private readonly Int32 _scaleY;
        private readonly Int32[] _x0;
        private readonly Int32[] _x1;
        private readonly Int32[] _wx;
        private Int32[] _cacheTop;
        private Int32[] _cacheBottom;
        private Int32 _cacheKey;

        public PlaneSampler(JpegComponent component, Int32 maxH, Int32 maxV, Int32 width)
        {
            _component = component;
            _maxH = maxH;
            _maxV = maxV;
            _scaleX = maxH / component.H;
            _scaleY = maxV / component.V;
            _cacheTop = null;
            _cacheBottom = null;
            _cacheKey = -1;

            if (_scaleX == 2)
            {
                var x0 = new Int32[width];
                var x1 = new Int32[width];
                var wx = new Int32[width];
                for (var x = 0; x < width; x++)
                {
                    MapHalf(x, component.PlaneWidth, out x0[x], out x1[x], out wx[x]);
                }

                _x0 = x0;
                _x1 = x1;
                _wx = wx;
            }
            else
            {
                _x0 = null;
                _x1 = null;
                _wx = null;
            }
        }

        /// <summary>采样一整行到整型缓冲，1 倍直取、2 倍双线性、其它比例退回浮点插值</summary>
        public void ReadRow(Int32 y, Span<Int32> dest)
        {
            var plane = _component.Plane;
            var planeWidth = _component.PlaneWidth;
            var width = dest.Length;

            if (_scaleX <= 1 && _scaleY <= 1)
            {
                var start = y * planeWidth;
#if NET8_0_OR_GREATER
                var x = 0;
                var source = plane.AsSpan(start, width);
                for (; x <= width - 32; x += 32)
                {
                    var bytes = Vector256.LoadUnsafe(ref MemoryMarshal.GetReference(source.Slice(x)));
                    var (w0, w1) = Vector256.Widen(bytes);
                    var (i0, i1) = Vector256.Widen(w0);
                    var (i2, i3) = Vector256.Widen(w1);
                    Vector256.StoreUnsafe(i0.AsInt32(), ref dest[x]);
                    Vector256.StoreUnsafe(i1.AsInt32(), ref dest[x + 8]);
                    Vector256.StoreUnsafe(i2.AsInt32(), ref dest[x + 16]);
                    Vector256.StoreUnsafe(i3.AsInt32(), ref dest[x + 24]);
                }
                for (; x < width; x++) dest[x] = plane[start + x];
#else
                for (var x = 0; x < width; x++) dest[x] = plane[start + x];
#endif
                return;
            }

            if (_scaleX == 2 && _scaleY == 2)
            {
                // 4:2:0 常见路径：横向 0.75/0.25 上采样结果按行对缓存，相邻两行输出行复用同一对色度行
                MapHalf(y, _component.PlaneHeight, out var y0, out var y1, out var wy);
                var key = y0 * 65536 + y1;
                if (key != _cacheKey)
                {
                    _cacheTop ??= new Int32[width];
                    _cacheBottom ??= new Int32[width];
                    BuildHalfRow(y0, _cacheTop);
                    BuildHalfRow(y1, _cacheBottom);
                    _cacheKey = key;
                }

                var top = _cacheTop;
                var bottom = _cacheBottom;
                if (wy == 0)
                {
                    for (var x = 0; x < width; x++) dest[x] = top[x];
                }
                else
                {
#if NET8_0_OR_GREATER
                    var x = 0;
                    var wt = Vector256.Create(256 - wy);
                    var wb = Vector256.Create(wy);
                    var half = Vector256.Create(128);
                    for (; x <= width - 8; x += 8)
                    {
                        var t = Vector256.LoadUnsafe(ref top[x]);
                        var b = Vector256.LoadUnsafe(ref bottom[x]);
                        var value = Vector256.ShiftRightArithmetic(t * wt + b * wb + half, 8);
                        Vector256.StoreUnsafe(value, ref dest[x]);
                    }
                    for (; x < width; x++) dest[x] = (top[x] * (256 - wy) + bottom[x] * wy + 128) >> 8;
#else
                    for (var x = 0; x < width; x++) dest[x] = (top[x] * (256 - wy) + bottom[x] * wy + 128) >> 8;
#endif
                }

                return;
            }

            if (_scaleX is >= 1 and <= 2 && _scaleY is >= 1 and <= 2)
            {
                Int32 topRow, bottomRow, wy;
                if (_scaleY == 1)
                {
                    topRow = y * planeWidth;
                    bottomRow = topRow;
                    wy = 0;
                }
                else
                {
                    MapHalf(y, _component.PlaneHeight, out var y0, out var y1, out wy);
                    topRow = y0 * planeWidth;
                    bottomRow = y1 * planeWidth;
                }

                var x0 = _x0;
                var x1 = _x1;
                var wx = _wx;
                if (x0 == null || x1 == null || wx == null)
                {
                    if (wy == 0)
                    {
                        for (var x = 0; x < width; x++) dest[x] = plane[topRow + x];
                    }
                    else
                    {
                        for (var x = 0; x < width; x++)
                        {
                            var top = plane[topRow + x];
                            var bottom = plane[bottomRow + x];
                            dest[x] = (top * (256 - wy) + bottom * wy + 128) >> 8;
                        }
                    }

                    return;
                }

                for (var x = 0; x < width; x++)
                {
                    var left = x0[x];
                    var right = x1[x];
                    var weight = wx[x];
                    var top = (plane[topRow + left] * (256 - weight) + plane[topRow + right] * weight + 128) >> 8;
                    if (wy != 0)
                    {
                        var bottom = (plane[bottomRow + left] * (256 - weight) + plane[bottomRow + right] * weight + 128) >> 8;
                        top = (top * (256 - wy) + bottom * wy + 128) >> 8;
                    }

                    dest[x] = top;
                }

                return;
            }

            for (var x = 0; x < width; x++) dest[x] = (Int32)Sample(_component, _maxH, _maxV, x, y);
        }

        /// <summary>把一行色度横向放大一倍，结果缓存供相邻输出行复用</summary>
        private void BuildHalfRow(Int32 row, Int32[] dest)
        {
            var plane = _component.Plane;
            var planeWidth = _component.PlaneWidth;
            var start = row * planeWidth;
            var last = planeWidth - 1;

            // 首列没有左邻，权重 64+192=256 正好还原原值
            var first = plane[start];
            dest[0] = (first * 64 + first * 192 + 128) >> 8;
            if (dest.Length > 1 && planeWidth > 1) dest[1] = (first * 192 + plane[start + 1] * 64 + 128) >> 8;

            var k = 1;
            var limit = dest.Length - 15;
#if NET8_0_OR_GREATER
            if (Sse2.IsSupported)
            {
                // 8 个采样点一次算完：权重总和 256，16 位无符号运算不会溢出
                var w64 = Vector128.Create((UInt16)64);
                var w192 = Vector128.Create((UInt16)192);
                var half = Vector128.Create((UInt16)128);
                for (; k <= last - 8 && k * 2 < limit; k += 8)
                {
                    var cur = Vector128.Widen(Vector128.LoadUnsafe(ref plane[start + k])).Lower;
                    var prev = Vector128.Widen(Vector128.LoadUnsafe(ref plane[start + k - 1])).Lower;
                    var next = Vector128.Widen(Vector128.LoadUnsafe(ref plane[start + k + 1])).Lower;

                    var even = Vector128.ShiftRightLogical(prev * w64 + cur * w192 + half, 8);
                    var odd = Vector128.ShiftRightLogical(cur * w192 + next * w64 + half, 8);

                    var (lo0, lo1) = Vector128.Widen(Sse2.UnpackLow(even, odd));
                    var (hi0, hi1) = Vector128.Widen(Sse2.UnpackHigh(even, odd));
                    var pos = k * 2;
                    Vector128.StoreUnsafe(lo0.AsInt32(), ref dest[pos]);
                    Vector128.StoreUnsafe(lo1.AsInt32(), ref dest[pos + 4]);
                    Vector128.StoreUnsafe(hi0.AsInt32(), ref dest[pos + 8]);
                    Vector128.StoreUnsafe(hi1.AsInt32(), ref dest[pos + 12]);
                }
            }
#endif
            for (; k < planeWidth; k++)
            {
                var current = plane[start + k];
                var previous = plane[start + k - 1];
                var next = k < last ? plane[start + k + 1] : current;

                dest[k * 2] = (previous * 64 + current * 192 + 128) >> 8;
                if (k * 2 + 1 < dest.Length) dest[k * 2 + 1] = (current * 192 + next * 64 + 128) >> 8;
            }
        }
    }

    /// <summary>4:2:0 纵向权重映射，偶数行取 (k-1,k) 与 3/4，奇数行取 (k,k+1) 与 1/4</summary>
    private static void MapHalf(Int32 output, Int32 length, out Int32 index0, out Int32 index1, out Int32 weight)
    {
        var k = output >> 1;
        if ((output & 1) == 0)
        {
            if (k == 0)
            {
                index0 = 0;
                index1 = Math.Min(1, length - 1);
                weight = 0;
            }
            else
            {
                index0 = k - 1;
                index1 = Math.Min(k, length - 1);
                weight = 192;
            }
        }
        else
        {
            index0 = Math.Min(k, length - 1);
            index1 = Math.Min(index0 + 1, length - 1);
            weight = 64;
        }
    }

    private static Single Sample(JpegComponent component, Int32 maxH, Int32 maxV, Int32 x, Int32 y)
    {
        var fx = (x + 0.5f) * component.H / maxH - 0.5f;
        var fy = (y + 0.5f) * component.V / maxV - 0.5f;
        if (fx < 0) fx = 0;
        if (fy < 0) fy = 0;
        if (fx > component.PlaneWidth - 1) fx = component.PlaneWidth - 1;
        if (fy > component.PlaneHeight - 1) fy = component.PlaneHeight - 1;

        var x0 = (Int32)fx;
        var y0 = (Int32)fy;
        var x1 = Math.Min(x0 + 1, component.PlaneWidth - 1);
        var y1 = Math.Min(y0 + 1, component.PlaneHeight - 1);
        var wx = fx - x0;
        var wy = fy - y0;

        var top = component.Plane[y0 * component.PlaneWidth + x0] * (1 - wx) + component.Plane[y0 * component.PlaneWidth + x1] * wx;
        var bottom = component.Plane[y1 * component.PlaneWidth + x0] * (1 - wx) + component.Plane[y1 * component.PlaneWidth + x1] * wx;

        return top * (1 - wy) + bottom * wy;
    }

    /// <summary>分支无关的限幅，色彩转换每像素调用三次</summary>
    private static Byte Clamp(Int32 value)
    {
        value &= ~(value >> 31);
        var mask = (255 - value) >> 31;

        return (Byte)((value & ~mask) | (255 & mask));
    }

    private sealed class JpegState
    {
        public Int32 Width;
        public Int32 Height;
        public Int32 Precision;
        public Int32 MaxH = 1;
        public Int32 MaxV = 1;
        public Int32 RestartInterval;
        public Boolean Progressive;
        public Boolean Lossless;
        public Int32 Scale = 1;
        public Int32 ScanSs;
        public Int32 ScanSe;
        public Int32 ScanAh;
        public Int32 ScanAl;
        public Boolean Adobe;
        public Int32 AdobeTransform;
        public readonly List<JpegComponent> Components = [];
        public readonly Int32[][] QuantTables = new Int32[4][];
        public readonly JpegHuffmanTable[] DcTables = new JpegHuffmanTable[4];
        public readonly JpegHuffmanTable[] AcTables = new JpegHuffmanTable[4];
    }

    private sealed class JpegComponent
    {
        public Int32 Id;
        public Int32 H;
        public Int32 V;
        public Int32 QuantTableId;
        public Int32 PlaneWidth;
        public Int32 PlaneHeight;
        public Int32 BlocksWide;
        public Int32 BlocksHigh;
        public Int32 CoefficientsWide;
        public Int32 CoefficientsHigh;
        public Byte[] Plane;
        public Boolean PlanePooled;
        public Int32[] Coefficients;
        public Int32 DcPrediction;
    }

    private sealed class JpegScanComponent
    {
        public JpegComponent Component;
        public Int32 DcTableId;
        public Int32 AcTableId;
    }
}




