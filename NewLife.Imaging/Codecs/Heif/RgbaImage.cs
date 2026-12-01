namespace NewLife.Imaging.Codecs.Heif;

/// <summary>内部 RGBA 图像，样本按目标位深保存</summary>
/// <remarks>把各种像素格式统一成 4 通道 UInt16，后续 YCbCr 转换、Alpha 平面与缩略图都基于它。</remarks>
internal sealed class RgbaImage
{
    /// <summary>宽度</summary>
    public Int32 Width { get; }

    /// <summary>高度</summary>
    public Int32 Height { get; }

    /// <summary>位深</summary>
    public Int32 Depth { get; }

    /// <summary>RGBA 样本，行优先，每个像素 4 个</summary>
    public UInt16[] Pixels { get; }

    /// <summary>位深上限</summary>
    public Int32 Maximum => (1 << Depth) - 1;

    private RgbaImage(Int32 width, Int32 height, Int32 depth, UInt16[] pixels)
    {
        Width = width;
        Height = height;
        Depth = depth;
        Pixels = pixels;
    }

    /// <summary>直接创建 RGBA 图像</summary>
    /// <param name="width">宽度</param>
    /// <param name="height">高度</param>
    /// <param name="depth">位深</param>
    /// <param name="pixels">RGBA 样本，长度必须为 宽×高×4</param>
    /// <returns>RGBA 图像</returns>
    public static RgbaImage Create(Int32 width, Int32 height, Int32 depth, UInt16[] pixels) => new(width, height, depth, pixels);

    /// <summary>从图像帧转换</summary>
    /// <param name="frame">源帧</param>
    /// <param name="depth">目标位深 8 或 10</param>
    /// <returns>RGBA 图像</returns>
    public static RgbaImage FromFrame(ImageFrame frame, Int32 depth)
    {
        if (frame == null) throw new ArgumentNullException(nameof(frame));
        if (depth is not (8 or 10)) throw new ArgumentOutOfRangeException(nameof(depth), depth, "Depth must be 8 or 10.");

        var width = frame.Width;
        var height = frame.Height;
        var pixels = new UInt16[(Int64)width * height * 4];
        var data = frame.GetPixelSpan();
        var stride = frame.Stride;
        var maximum = (1 << depth) - 1;
        for (var y = 0; y < height; y++)
        {
            var row = y * stride;
            var target = y * width * 4;
            switch (frame.Format)
            {
                case PixelFormat.Gray8:
                    for (var x = 0; x < width; x++)
                    {
                        var value = (UInt16)Hevc.HevcMath.FromU8(data[row + x], depth);
                        var index = target + (x * 4);
                        pixels[index] = value;
                        pixels[index + 1] = value;
                        pixels[index + 2] = value;
                        pixels[index + 3] = (UInt16)maximum;
                    }

                    break;

                case PixelFormat.Rgb24:
                case PixelFormat.Bgr24:
                    var swap = frame.Format == PixelFormat.Bgr24;
                    for (var x = 0; x < width; x++)
                    {
                        var source = row + (x * 3);
                        var index = target + (x * 4);
                        pixels[index] = (UInt16)Hevc.HevcMath.FromU8(data[swap ? source + 2 : source], depth);
                        pixels[index + 1] = (UInt16)Hevc.HevcMath.FromU8(data[source + 1], depth);
                        pixels[index + 2] = (UInt16)Hevc.HevcMath.FromU8(data[swap ? source : source + 2], depth);
                        pixels[index + 3] = (UInt16)maximum;
                    }

                    break;

                case PixelFormat.Rgba32:
                case PixelFormat.Bgra32:
                    var reorder = frame.Format == PixelFormat.Bgra32;
                    for (var x = 0; x < width; x++)
                    {
                        var source = row + (x * 4);
                        var index = target + (x * 4);
                        pixels[index] = (UInt16)Hevc.HevcMath.FromU8(data[reorder ? source + 2 : source], depth);
                        pixels[index + 1] = (UInt16)Hevc.HevcMath.FromU8(data[source + 1], depth);
                        pixels[index + 2] = (UInt16)Hevc.HevcMath.FromU8(data[reorder ? source : source + 2], depth);
                        pixels[index + 3] = (UInt16)Hevc.HevcMath.FromU8(data[source + 3], depth);
                    }

                    break;

                case PixelFormat.Gray16:
                    for (var x = 0; x < width; x++)
                    {
                        var value = (UInt16)Hevc.HevcMath.FromU16(ReadUInt16(data, row + (x * 2)), depth);
                        var index = target + (x * 4);
                        pixels[index] = value;
                        pixels[index + 1] = value;
                        pixels[index + 2] = value;
                        pixels[index + 3] = (UInt16)maximum;
                    }

                    break;

                case PixelFormat.Rgb48:
                    for (var x = 0; x < width; x++)
                    {
                        var source = row + (x * 6);
                        var index = target + (x * 4);
                        pixels[index] = (UInt16)Hevc.HevcMath.FromU16(ReadUInt16(data, source), depth);
                        pixels[index + 1] = (UInt16)Hevc.HevcMath.FromU16(ReadUInt16(data, source + 2), depth);
                        pixels[index + 2] = (UInt16)Hevc.HevcMath.FromU16(ReadUInt16(data, source + 4), depth);
                        pixels[index + 3] = (UInt16)maximum;
                    }

                    break;

                case PixelFormat.Rgba64:
                    for (var x = 0; x < width; x++)
                    {
                        var source = row + (x * 8);
                        var index = target + (x * 4);
                        pixels[index] = (UInt16)Hevc.HevcMath.FromU16(ReadUInt16(data, source), depth);
                        pixels[index + 1] = (UInt16)Hevc.HevcMath.FromU16(ReadUInt16(data, source + 2), depth);
                        pixels[index + 2] = (UInt16)Hevc.HevcMath.FromU16(ReadUInt16(data, source + 4), depth);
                        pixels[index + 3] = (UInt16)Hevc.HevcMath.FromU16(ReadUInt16(data, source + 6), depth);
                    }

                    break;

                default:
                    throw new NotSupportedException($"Pixel format {frame.Format} cannot be encoded as HEIC.");
            }
        }

        return new RgbaImage(width, height, depth, pixels);
    }

    /// <summary>是否含非不透明 Alpha</summary>
    /// <returns>存在 Alpha 返回 true</returns>
    public Boolean HasAlpha()
    {
        var maximum = Maximum;
        for (var i = 3; i < Pixels.Length; i += 4)
        {
            if (Pixels[i] != maximum) return true;
        }

        return false;
    }

    /// <summary>是否所有像素 R/G/B 相同</summary>
    /// <returns>灰度返回 true</returns>
    public Boolean IsGray()
    {
        for (var i = 0; i < Pixels.Length; i += 4)
        {
            if (Pixels[i] != Pixels[i + 1] || Pixels[i + 1] != Pixels[i + 2]) return false;
        }

        return true;
    }

    /// <summary>按区域平均生成缩略图</summary>
    /// <param name="maxDimension">最大边长</param>
    /// <returns>缩略图；源图不超限时返回自身</returns>
    public RgbaImage CreateThumbnail(Int32 maxDimension)
    {
        if (maxDimension <= 0) return this;

        var scale = Math.Min((Double)maxDimension / Width, (Double)maxDimension / Height);
        if (scale >= 1) return this;

        var width = Math.Max(1, (Int32)Math.Round(Width * scale));
        var height = Math.Max(1, (Int32)Math.Round(Height * scale));
        var pixels = new UInt16[width * height * 4];
        for (var y = 0; y < height; y++)
        {
            var y0 = (Int32)((Int64)y * Height / height);
            var y1 = Math.Max(y0 + 1, (Int32)((Int64)(y + 1) * Height / height));
            for (var x = 0; x < width; x++)
            {
                var x0 = (Int32)((Int64)x * Width / width);
                var x1 = Math.Max(x0 + 1, (Int32)((Int64)(x + 1) * Width / width));
                var sums = new Int64[4];
                var count = 0;
                for (var sy = y0; sy < y1; sy++)
                {
                    for (var sx = x0; sx < x1; sx++)
                    {
                        var source = ((sy * Width) + sx) * 4;
                        sums[0] += Pixels[source];
                        sums[1] += Pixels[source + 1];
                        sums[2] += Pixels[source + 2];
                        sums[3] += Pixels[source + 3];
                        count++;
                    }
                }

                var target = ((y * width) + x) * 4;
                for (var c = 0; c < 4; c++) pixels[target + c] = (UInt16)((sums[c] + (count >> 1)) / count);
            }
        }

        return new RgbaImage(width, height, Depth, pixels);
    }

    /// <summary>裁剪左上角区域</summary>
    /// <param name="x">起始 X</param>
    /// <param name="y">起始 Y</param>
    /// <param name="width">目标宽度</param>
    /// <param name="height">目标高度</param>
    /// <returns>裁剪结果；区域与自身一致时返回自身</returns>
    public RgbaImage Crop(Int32 x, Int32 y, Int32 width, Int32 height)
    {
        if (x == 0 && y == 0 && width == Width && height == Height) return this;
        if (x < 0 || y < 0 || width <= 0 || height <= 0 || (Int64)x + width > Width || (Int64)y + height > Height)
            throw new ArgumentOutOfRangeException(nameof(x), "The crop rectangle exceeds the image.");

        var pixels = new UInt16[(Int64)width * height * 4];
        for (var row = 0; row < height; row++)
        {
            var source = (((Int64)y + row) * Width + x) * 4;
            Array.Copy(Pixels, source, pixels, (Int64)row * width * 4, (Int64)width * 4);
        }

        return new RgbaImage(width, height, Depth, pixels);
    }

    /// <summary>逆时针旋转 90 度的整数倍</summary>
    /// <param name="quarterTurns">旋转份数，取值 0~3</param>
    /// <returns>旋转结果；份数为 0 时返回自身</returns>
    public RgbaImage Rotate(Int32 quarterTurns)
    {
        var turns = ((quarterTurns % 4) + 4) % 4;
        if (turns == 0) return this;

        var width = turns == 2 ? Width : Height;
        var height = turns == 2 ? Height : Width;
        var pixels = new UInt16[(Int64)width * height * 4];
        for (var y = 0; y < Height; y++)
        {
            for (var x = 0; x < Width; x++)
            {
                var (tx, ty) = turns switch
                {
                    1 => (y, Width - 1 - x),
                    2 => (Width - 1 - x, Height - 1 - y),
                    _ => (Height - 1 - y, x),
                };
                var source = (((Int64)y * Width) + x) * 4;
                var target = (((Int64)ty * width) + tx) * 4;
                for (var c = 0; c < 4; c++) pixels[target + c] = Pixels[source + c];
            }
        }

        return new RgbaImage(width, height, Depth, pixels);
    }

    /// <summary>按图 23008-12 的镜像轴翻转</summary>
    /// <param name="verticalAxis">true 表示绕垂直轴翻转（左右），false 表示绕水平轴翻转（上下）</param>
    /// <returns>翻转结果</returns>
    public RgbaImage Mirror(Boolean verticalAxis)
    {
        var pixels = new UInt16[(Int64)Width * Height * 4];
        for (var y = 0; y < Height; y++)
        {
            for (var x = 0; x < Width; x++)
            {
                var sx = verticalAxis ? Width - 1 - x : x;
                var sy = verticalAxis ? y : Height - 1 - y;
                var source = (((Int64)sy * Width) + sx) * 4;
                var target = (((Int64)y * Width) + x) * 4;
                for (var c = 0; c < 4; c++) pixels[target + c] = Pixels[source + c];
            }
        }

        return new RgbaImage(Width, Height, Depth, pixels);
    }

    private static UInt16 ReadUInt16(ReadOnlySpan<Byte> data, Int32 offset) => (UInt16)(data[offset] | (data[offset + 1] << 8));
}
