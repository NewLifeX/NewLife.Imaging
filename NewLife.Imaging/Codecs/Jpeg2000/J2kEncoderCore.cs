namespace NewLife.Imaging.Codecs.Jpeg2000;

using NewLife.Imaging.Processing;

/// <summary>JPEG 2000 编码核心</summary>
/// <remarks>可逆 5/3 无损编码与不可逆 9/7 有损编码，单瓦片单层 LRCP，输出 JP2 容器或裸码流。</remarks>
internal static class J2kEncoderCore
{
    /// <summary>编码参数</summary>
    public sealed class Options
    {
        /// <summary>是否使用可逆 5/3 无损变换</summary>
        public Boolean Reversible = true;

        /// <summary>是否输出裸 J2K 码流</summary>
        public Boolean RawCodestream;

        /// <summary>有损压缩比，仅在不可逆路径生效</summary>
        public Double CompressionRatio = 10;

        /// <summary>小波分解层数，0 表示自动</summary>
        public Int32 DecompositionLevels;

        /// <summary>分辨率数量（分解层数 + 1），0 表示自动</summary>
        public Int32 NumResolution;
    }

    private static readonly Double[][] NormReal =
    [
        [1.000, 1.965, 4.177, 8.403, 16.90, 33.84, 67.69, 135.3, 270.6, 540.9],
        [2.022, 3.989, 8.355, 17.04, 34.27, 68.63, 137.3, 274.6, 549.0],
        [2.022, 3.989, 8.355, 17.04, 34.27, 68.63, 137.3, 274.6, 549.0],
        [2.080, 3.865, 8.307, 17.18, 34.71, 69.59, 139.3, 278.6, 557.2],
    ];

    private sealed class CodeBlockData
    {
        public Byte[] Data;
        public Int32 Passes;
        public Int32 NumBps;
    }

    /// <summary>编码图像帧</summary>
    public static Byte[] Encode(ImageFrame frame, Options options)
    {
        if (frame == null) throw new ArgumentNullException(nameof(frame));
        options ??= new Options();

        var planes = ExtractPlanes(frame, out var precision, out var components);
        var width = frame.Width;
        var height = frame.Height;

        var adjust = 1 << (precision - 1);
        foreach (var plane in planes)
        {
            for (var i = 0; i < plane.Length; i++) plane[i] -= adjust;
        }

        // JPEG 2000 Part 1 的 MCT 字段只有 0/1：1 表示使用分量变换，具体取 RCT 还是 ICT 由小波变换类型决定
        var mct = components >= 3 ? 1 : 0;
        if (mct == 1)
        {
            var p0 = planes[0];
            var p1 = planes[1];
            var p2 = planes[2];
            if (options.Reversible)
            {
                for (var i = 0; i < p0.Length; i++)
                {
                    var r = p0[i];
                    var g = p1[i];
                    var b = p2[i];
                    p0[i] = (r + 2 * g + b) >> 2;
                    p1[i] = b - g;
                    p2[i] = r - g;
                }
            }
            else
            {
                for (var i = 0; i < p0.Length; i++)
                {
                    var r = p0[i];
                    var g = p1[i];
                    var b = p2[i];
                    p0[i] = (Int32)Math.Round(0.299 * r + 0.587 * g + 0.114 * b);
                    p1[i] = (Int32)Math.Round(-0.1687 * r - 0.3313 * g + 0.5 * b);
                    p2[i] = (Int32)Math.Round(0.5 * r - 0.4187 * g - 0.0813 * b);
                }
            }
        }

        var levels = options.DecompositionLevels;
        if (options.NumResolution > 0)
            levels = Math.Max(0, options.NumResolution - 1);
        else if (levels <= 0)
        {
            levels = 0;
            var minSize = Math.Min(width, height);
            while (levels < 5 && (minSize >> (levels + 1)) >= 1) levels++;
        }

        if (levels > 0)
        {
            var minSize = Math.Min(width, height);
            var maxLevels = 0;
            while (maxLevels < 10 && (minSize >> (maxLevels + 1)) >= 1) maxLevels++;
            if (levels > maxLevels) levels = maxLevels;
        }

        var style = new J2kCodingStyle
        {
            Progression = 0,
            Layers = 1,
            MultipleComponentTransform = mct,
            DecompositionLevels = levels,
            CodeBlockWidthExp = 6,
            CodeBlockHeightExp = 6,
            CodeBlockStyle = 0,
            Transform = options.Reversible ? 1 : 0,
        };

        var baseStep = options.Reversible ? 1.0 : Math.Sqrt(Math.Max(1.0, options.CompressionRatio)) * 0.5;

        var quant = new J2kQuantization { GuardBits = 2, Style = options.Reversible ? 0 : 2 };
        var subbands = 3 * style.ResolutionCount - 2;
        quant.Exponent = new Int32[subbands];
        quant.Mantissa = new Int32[subbands];

        for (var resno = 0; resno < style.ResolutionCount; resno++)
        {
            var numbands = resno == 0 ? 1 : 3;
            for (var bandno = 0; bandno < numbands; bandno++)
            {
                var index = resno == 0 ? 0 : 3 * (resno - 1) + bandno + 1;
                var orient = resno == 0 ? 0 : bandno + 1;
                var level = resno == 0 ? levels : levels - resno;
                if (level < 0) level = 0;
                if (level > 9) level = 9;

                var gain = options.Reversible ? (orient == 0 ? 0 : orient == 3 ? 2 : 1) : 0;
                // 高通子带按能量归一化后统一相对精度；低通（LL）子带幅度与源图相当，保持基准步长
                var step = options.Reversible ? 1.0 : orient == 0 ? baseStep : baseStep / NormReal[orient][level] * NormReal[orient][0];
                var stepInt = (Int32)Math.Max(1, Math.Round(step * 8192));
                var p = FloorLog2(stepInt) - 13;
                var n = 11 - FloorLog2(stepInt);
                quant.Mantissa[index] = (n < 0 ? stepInt >> -n : stepInt << n) & 0x7FF;
                quant.Exponent[index] = options.Reversible ? precision + gain : precision - p;
            }
        }

        var info = new J2kImageInfo
        {
            Xsiz = width,
            Ysiz = height,
            XOsiz = 0,
            YOsiz = 0,
            XTsiz = width,
            YTsiz = height,
            XTOsiz = 0,
            YTOsiz = 0,
            Components = new J2kComponentInfo[components],
        };
        for (var i = 0; i < components; i++)
            info.Components[i] = new J2kComponentInfo { Precision = precision, XStep = 1, YStep = 1 };

        var tiles = new J2kTileComponent[components];
        var encodings = new Dictionary<J2kCodeBlock, CodeBlockData>[components];
        for (var c = 0; c < components; c++)
        {
            var compTile = J2kGeometry.BuildTileComponent(info, 0, 0, width, height, c, style, quant, true);
            tiles[c] = compTile;
            encodings[c] = TransformAndEncode(planes[c], width, height, compTile, style, options.Reversible);
        }

        // 确保零位平面计数非负：按实际码块位平面抬高子带名义位平面
        for (var resno = 0; resno < style.ResolutionCount; resno++)
        {
            var numbands = resno == 0 ? 1 : 3;
            for (var bandno = 0; bandno < numbands; bandno++)
            {
                var maxBps = 0;
                foreach (var tile in tiles)
                {
                    var band = tile.Resolutions[resno].Bands[bandno];
                    if (band.IsEmpty) continue;

                    foreach (var prc in band.Precincts)
                    {
                        foreach (var cblk in prc.CodeBlocks)
                        {
                            if (encodings[tile.Index].TryGetValue(cblk, out var block) && block.NumBps > maxBps) maxBps = block.NumBps;
                        }
                    }
                }

                if (maxBps > 0)
                {
                    var index = resno == 0 ? 0 : 3 * (resno - 1) + bandno + 1;
                    var needed = maxBps - quant.GuardBits + 1;
                    if (needed > quant.Exponent[index])
                    {
                        if (options.Reversible) quant.Exponent[index] = needed;

                        foreach (var tile in tiles)
                        {
                            var band = tile.Resolutions[resno].Bands[bandno];
                            if (!band.IsEmpty) band.NumBps = Math.Max(band.NumBps, maxBps);
                        }
                    }
                }
            }
        }

        var data = WritePackets(tiles, encodings, style);
        var codestream = BuildCodestream(data, width, height, precision, components, style, quant);

        return options.RawCodestream
            ? codestream
            : WrapJp2(codestream, width, height, precision, components);
    }

    /// <summary>从图像帧提取分量平面</summary>
    private static Int32[][] ExtractPlanes(ImageFrame frame, out Int32 precision, out Int32 components)
    {
        var format = frame.Format;
        var width = frame.Width;
        var height = frame.Height;

        if (format is not (PixelFormat.Gray8 or PixelFormat.Gray16 or PixelFormat.Rgb24 or PixelFormat.Bgr24 or PixelFormat.Rgba32 or PixelFormat.Bgra32 or PixelFormat.Rgb48 or PixelFormat.Rgba64))
        {
            frame = ImageProcessor.Convert(frame, PixelFormat.Rgba32);
            format = frame.Format;
        }

        precision = 8;
        components = 1;

        if (format == PixelFormat.Gray8)
        {
            var plane = new Int32[width * height];
            for (var y = 0; y < height; y++)
            {
                var row = frame.GetRowSpan(y);
                for (var x = 0; x < width; x++) plane[y * width + x] = row[x];
            }

            return [plane];
        }

        if (format == PixelFormat.Gray16)
        {
            precision = 16;
            var plane = new Int32[width * height];
            for (var y = 0; y < height; y++)
            {
                var row = frame.GetRowSpan(y);
                for (var x = 0; x < width; x++) plane[y * width + x] = row[x * 2] | row[x * 2 + 1] << 8;
            }

            return [plane];
        }

        var is16 = format is PixelFormat.Rgb48 or PixelFormat.Rgba64;
        var hasAlphaFormat = format is PixelFormat.Rgba32 or PixelFormat.Bgra32 or PixelFormat.Rgba64;
        var bgr = format is PixelFormat.Bgr24 or PixelFormat.Bgra32;

        precision = is16 ? 16 : 8;
        var bpp = format.GetBytesPerPixel();
        var maxAlpha = is16 ? 65535 : 255;

        var alpha = hasAlphaFormat ? new Int32[width * height] : null;
        var alphaOpaque = true;
        if (alpha != null)
        {
            var alphaOffset = is16 ? 6 : 3;
            for (var y = 0; y < height; y++)
            {
                var row = frame.GetRowSpan(y);
                for (var x = 0; x < width; x++)
                {
                    var offset = x * bpp + alphaOffset;
                    var value = is16 ? row[offset] | row[offset + 1] << 8 : row[offset];
                    alpha[y * width + x] = value;
                    if (value != maxAlpha) alphaOpaque = false;
                }
            }
        }

        components = alpha != null && !alphaOpaque ? 4 : 3;

        var red = new Int32[width * height];
        var green = new Int32[width * height];
        var blue = new Int32[width * height];

        for (var y = 0; y < height; y++)
        {
            var row = frame.GetRowSpan(y);
            for (var x = 0; x < width; x++)
            {
                var offset = x * bpp;
                Int32 r, g, b;
                if (is16)
                {
                    r = row[offset] | row[offset + 1] << 8;
                    g = row[offset + 2] | row[offset + 3] << 8;
                    b = row[offset + 4] | row[offset + 5] << 8;
                }
                else if (bgr)
                {
                    b = row[offset];
                    g = row[offset + 1];
                    r = row[offset + 2];
                }
                else
                {
                    r = row[offset];
                    g = row[offset + 1];
                    b = row[offset + 2];
                }

                var index = y * width + x;
                red[index] = r;
                green[index] = g;
                blue[index] = b;
            }
        }

        if (components == 4) return [red, green, blue, alpha];

        return [red, green, blue];
    }

    private static Dictionary<J2kCodeBlock, CodeBlockData> TransformAndEncode(Int32[] plane, Int32 width, Int32 height, J2kTileComponent comp, J2kCodingStyle style, Boolean reversible)
    {
        if (reversible)
            ForwardTransform53(plane, width, height, comp.Resolutions);
        else
            ForwardTransform97(plane, width, height, comp.Resolutions);

        var result = new Dictionary<J2kCodeBlock, CodeBlockData>();

        for (var resno = 0; resno < comp.Resolutions.Length; resno++)
        {
            var res = comp.Resolutions[resno];
            var prevW = resno == 0 ? 0 : comp.Resolutions[resno - 1].Width;
            var prevH = resno == 0 ? 0 : comp.Resolutions[resno - 1].Height;

            foreach (var band in res.Bands)
            {
                if (band.IsEmpty) continue;

                var offsetX = resno == 0 ? 0 : (band.BandNo & 1) != 0 ? prevW : 0;
                var offsetY = resno == 0 ? 0 : (band.BandNo & 2) != 0 ? prevH : 0;
                var step = band.StepSize;
                var limit = (1 << band.NumBps) - 1;

                foreach (var prc in band.Precincts)
                {
                    if (prc.IsEmpty) continue;

                    foreach (var cblk in prc.CodeBlocks)
                    {
                        if (cblk.Width <= 0 || cblk.Height <= 0) continue;

                        var coefficients = new Int32[cblk.Width * cblk.Height];
                        for (var y = 0; y < cblk.Height; y++)
                        {
                            var srcY = offsetY + cblk.Y0 - band.Y0 + y;
                            var src = srcY * width + offsetX + cblk.X0 - band.X0;
                            for (var x = 0; x < cblk.Width; x++)
                            {
                                var value = plane[src + x];
                                var q = reversible ? value : (Int32)Math.Round(value / step);
                                if (q > limit) q = limit;
                                if (q < -limit) q = -limit;
                                coefficients[y * cblk.Width + x] = q;
                            }
                        }

                        var encoded = J2kTier1.Encode(coefficients, cblk.Width, cblk.Height, band.BandNo, style.CodeBlockStyle, out var numBps, out var passes);
                        if (passes > 0)
                        {
                            result[cblk] = new CodeBlockData { Data = encoded, Passes = passes, NumBps = numBps };
                        }
                    }
                }
            }
        }

        return result;
    }

    private static Byte[] WritePackets(J2kTileComponent[] tiles, Dictionary<J2kCodeBlock, CodeBlockData>[] encodings, J2kCodingStyle style)
    {
        var output = new List<Byte>();
        var comps = tiles.Length;
        var resolutions = style.ResolutionCount;

        for (var resno = 0; resno < resolutions; resno++)
        {
            for (var compno = 0; compno < comps; compno++)
            {
                var res = tiles[compno].Resolutions[resno];
                var precincts = res.PrecinctCountX * res.PrecinctCountY;
                for (var precno = 0; precno < precincts; precno++)
                {
                    var writer = new J2kBitWriter();
                    var bands = new List<(J2kBand Band, J2kPrecinct Precinct, CodeBlockData[] Data)>();
                    var any = false;

                    foreach (var band in res.Bands)
                    {
                        if (band.IsEmpty || precno >= band.Precincts.Length) continue;

                        var prc = band.Precincts[precno];
                        if (prc.IsEmpty) continue;

                        var data = new CodeBlockData[prc.CodeBlocks.Length];
                        for (var i = 0; i < prc.CodeBlocks.Length; i++)
                        {
                            if (encodings[compno].TryGetValue(prc.CodeBlocks[i], out var item) && item.Passes > 0)
                            {
                                data[i] = item;
                                prc.InclusionTree.SetValue(i, 0);
                                any = true;
                            }
                            else
                            {
                                prc.InclusionTree.SetValue(i, 999);
                            }
                        }

                        bands.Add((band, prc, data));
                    }

                    writer.WriteBit(any ? 1 : 0);
                    if (any)
                    {
                        foreach (var (band, prc, data) in bands)
                        {
                            for (var i = 0; i < data.Length; i++)
                            {
                                var item = data[i];
                                prc.InclusionTree.Encode(writer, i, 1);
                                if (item == null) continue;

                                var zeroBps = Math.Max(0, band.NumBps - item.NumBps);
                                prc.ZeroBitplaneTree.SetValue(i, zeroBps);
                                prc.ZeroBitplaneTree.Encode(writer, i, 999);

                                WriteNumPasses(writer, item.Passes);

                                var increment = BitLength(item.Data.Length) - FloorLog2(item.Passes) - 3;
                                if (increment < 0) increment = 0;
                                writer.WriteCommaCode(increment);
                                var lblock = 3 + increment;
                                writer.WriteBits(item.Data.Length, lblock + FloorLog2(item.Passes));
                            }
                        }
                    }

                    output.AddRange(writer.ToArray());

                    foreach (var (_, _, data) in bands)
                    {
                        foreach (var item in data)
                        {
                            if (item != null) output.AddRange(item.Data);
                        }
                    }
                }
            }
        }

        return [.. output];
    }

    private static void WriteNumPasses(J2kBitWriter writer, Int32 passes)
    {
        if (passes == 1)
        {
            writer.WriteBit(0);
        }
        else if (passes == 2)
        {
            writer.WriteBits(2, 2);
        }
        else if (passes <= 5)
        {
            writer.WriteBits(0xC | (passes - 3), 4);
        }
        else if (passes <= 36)
        {
            writer.WriteBits(0x1E0 | (passes - 6), 9);
        }
        else
        {
            writer.WriteBits(0xFF80 | (passes - 37), 16);
        }
    }

    private static Byte[] BuildCodestream(Byte[] tileData, Int32 width, Int32 height, Int32 precision, Int32 components, J2kCodingStyle style, J2kQuantization quant)
    {
        var list = new List<Byte>();

        list.Add(0xFF);
        list.Add(0x4F);

        list.Add(0xFF);
        list.Add(0x51);
        WriteU16(list, 38 + components * 3);
        WriteU16(list, 0);
        WriteU32(list, width);
        WriteU32(list, height);
        WriteU32(list, 0);
        WriteU32(list, 0);
        WriteU32(list, width);
        WriteU32(list, height);
        WriteU32(list, 0);
        WriteU32(list, 0);
        WriteU16(list, components);
        for (var i = 0; i < components; i++)
        {
            list.Add((Byte)(precision - 1));
            list.Add(1);
            list.Add(1);
        }

        list.Add(0xFF);
        list.Add(0x52);
        WriteU16(list, 12);
        list.Add(0);
        list.Add((Byte)style.Progression);
        WriteU16(list, style.Layers);
        list.Add((Byte)style.MultipleComponentTransform);
        list.Add((Byte)style.DecompositionLevels);
        list.Add((Byte)(style.CodeBlockWidthExp - 2));
        list.Add((Byte)(style.CodeBlockHeightExp - 2));
        list.Add((Byte)style.CodeBlockStyle);
        list.Add((Byte)style.Transform);

        list.Add(0xFF);
        list.Add(0x5C);
        var subbands = 3 * style.ResolutionCount - 2;
        var qcdLength = 3 + (quant.Style == 0 ? subbands : subbands * 2);
        WriteU16(list, qcdLength);
        list.Add((Byte)(quant.GuardBits << 5 | quant.Style));
        for (var i = 0; i < subbands; i++)
        {
            if (quant.Style == 0)
            {
                list.Add((Byte)((quant.Exponent[i] & 0x1F) << 3));
            }
            else
            {
                var value = ((quant.Exponent[i] & 0x1F) << 11) | (quant.Mantissa[i] & 0x7FF);
                list.Add((Byte)(value >> 8));
                list.Add((Byte)value);
            }
        }

        var sotPos = list.Count;
        list.Add(0xFF);
        list.Add(0x90);
        WriteU16(list, 10);
        WriteU16(list, 0);
        WriteU32(list, 0);
        list.Add(0);
        list.Add(1);
        list.Add(0xFF);
        list.Add(0x93);
        list.AddRange(tileData);

        var psot = list.Count - sotPos;
        list[sotPos + 6] = (Byte)(psot >> 24);
        list[sotPos + 7] = (Byte)(psot >> 16);
        list[sotPos + 8] = (Byte)(psot >> 8);
        list[sotPos + 9] = (Byte)psot;

        list.Add(0xFF);
        list.Add(0xD9);

        return [.. list];
    }

    private static Byte[] WrapJp2(Byte[] codestream, Int32 width, Int32 height, Int32 precision, Int32 components)
    {
        var list = new List<Byte>();

        list.AddRange([0, 0, 0, 0x0C, (Byte)'j', (Byte)'P', (Byte)' ', (Byte)' ', 0x0D, 0x0A, 0x87, 0x0A]);

        WriteU32(list, 20);
        list.AddRange([(Byte)'f', (Byte)'t', (Byte)'y', (Byte)'p']);
        list.AddRange([(Byte)'j', (Byte)'p', (Byte)'2', (Byte)' ']);
        WriteU32(list, 0);
        list.AddRange([(Byte)'j', (Byte)'p', (Byte)'2', (Byte)' ']);

        var jp2h = new List<Byte>();
        WriteU32(jp2h, 22);
        jp2h.AddRange([(Byte)'i', (Byte)'h', (Byte)'d', (Byte)'r']);
        WriteU32(jp2h, height);
        WriteU32(jp2h, width);
        WriteU16(jp2h, components);
        jp2h.Add((Byte)(precision - 1));
        jp2h.Add((Byte)(components == 1 ? 17 : 16));
        jp2h.Add(0);
        jp2h.Add(0);

        WriteU32(jp2h, 15);
        jp2h.AddRange([(Byte)'c', (Byte)'o', (Byte)'l', (Byte)'r']);
        jp2h.Add(1);
        jp2h.Add(0);
        jp2h.Add(0);
        WriteU32(jp2h, (UInt32)(components == 1 ? 17 : 16));

        WriteU32(list, (UInt32)(8 + jp2h.Count));
        list.AddRange([(Byte)'j', (Byte)'p', (Byte)'2', (Byte)'h']);
        list.AddRange(jp2h);

        WriteU32(list, (UInt32)(8 + codestream.Length));
        list.AddRange([(Byte)'j', (Byte)'p', (Byte)'2', (Byte)'c']);
        list.AddRange(codestream);

        return [.. list];
    }

    #region 小波
    private static void ForwardTransform53(Int32[] plane, Int32 width, Int32 height, J2kResolution[] resolutions)
    {
        for (var resno = resolutions.Length - 1; resno >= 1; resno--)
        {
            var res = resolutions[resno];
            var prev = resolutions[resno - 1];
            var rw = res.Width;
            var rh = res.Height;
            var rw1 = prev.Width;
            var rh1 = prev.Height;
            var casRow = res.X0 & 1;
            var casCol = res.Y0 & 1;

            var column = new Int32[rh];
            for (var x = 0; x < rw; x++)
            {
                for (var y = 0; y < rh; y++) column[y] = plane[y * width + x];
                J2kWavelet.Forward53(column, rh1, rh - rh1, casCol);
                for (var y = 0; y < rh; y++) plane[y * width + x] = column[y];
            }

            var row = new Int32[rw];
            for (var y = 0; y < rh; y++)
            {
                Array.Copy(plane, y * width, row, 0, rw);
                J2kWavelet.Forward53(row, rw1, rw - rw1, casRow);
                Array.Copy(row, 0, plane, y * width, rw);
            }
        }
    }

    private static void ForwardTransform97(Int32[] plane, Int32 width, Int32 height, J2kResolution[] resolutions)
    {
        var work = new Double[plane.Length];
        for (var i = 0; i < plane.Length; i++) work[i] = plane[i];

        for (var resno = resolutions.Length - 1; resno >= 1; resno--)
        {
            var res = resolutions[resno];
            var prev = resolutions[resno - 1];
            var rw = res.Width;
            var rh = res.Height;
            var rw1 = prev.Width;
            var rh1 = prev.Height;
            var casRow = res.X0 & 1;
            var casCol = res.Y0 & 1;

            var column = new Double[rh];
            for (var x = 0; x < rw; x++)
            {
                for (var y = 0; y < rh; y++) column[y] = work[y * width + x];
                J2kWavelet.Forward97(column, rh1, rh - rh1, casCol);
                for (var y = 0; y < rh; y++) work[y * width + x] = column[y];
            }

            var row = new Double[rw];
            for (var y = 0; y < rh; y++)
            {
                Array.Copy(work, y * width, row, 0, rw);
                J2kWavelet.Forward97(row, rw1, rw - rw1, casRow);
                Array.Copy(row, 0, work, y * width, rw);
            }
        }

        for (var i = 0; i < plane.Length; i++) plane[i] = (Int32)Math.Round(work[i]);
    }

    private static Int32 FloorLog2(Int32 value)
    {
        var n = 0;
        while (value > 1)
        {
            value >>= 1;
            n++;
        }

        return n;
    }

    private static Int32 BitLength(Int32 value)
    {
        var n = 0;
        while (value > 0)
        {
            value >>= 1;
            n++;
        }

        return n;
    }

    private static void WriteU16(List<Byte> list, Int32 value)
    {
        list.Add((Byte)(value >> 8));
        list.Add((Byte)value);
    }

    private static void WriteU32(List<Byte> list, Int32 value) => WriteU32(list, (UInt32)value);

    private static void WriteU32(List<Byte> list, UInt32 value)
    {
        list.Add((Byte)(value >> 24));
        list.Add((Byte)(value >> 16));
        list.Add((Byte)(value >> 8));
        list.Add((Byte)value);
    }
    #endregion
}



