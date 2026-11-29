namespace NewLife.Imaging.Processing;

/// <summary>调色板，最多 256 种颜色</summary>
/// <remarks>
/// 由 <see cref="ImageProcessor.BuildPalette"/> 用中位切割生成：像素先落到 5-5-5 直方图，
/// 再对颜色范围最大的盒子按像素数中位切分，直到达到目标颜色数。
/// </remarks>
public sealed class ImagePalette
{
    private readonly Byte[] _colors;

    /// <summary>颜色数量</summary>
    public Int32 Count => _colors.Length / 3;

    /// <summary>按 RGB 顺序存放的颜色分量，长度等于颜色数乘 3</summary>
    public ReadOnlyMemory<Byte> Colors => _colors;

    /// <summary>创建调色板</summary>
    /// <param name="colors">RGB 顺序的颜色分量，长度必须为 3 的倍数且不超过 768</param>
    public ImagePalette(Byte[] colors)
    {
        if (colors == null) throw new ArgumentNullException(nameof(colors));
        if (colors.Length == 0 || colors.Length % 3 != 0) throw new ArgumentException("Colors length must be a positive multiple of 3", nameof(colors));
        if (colors.Length > 768) throw new ArgumentException("Palette cannot hold more than 256 colors", nameof(colors));

        _colors = colors;
    }

    /// <summary>查找最接近的颜色</summary>
    /// <param name="r">红色分量</param>
    /// <param name="g">绿色分量</param>
    /// <param name="b">蓝色分量</param>
    /// <param name="nr">匹配到的红色分量</param>
    /// <param name="ng">匹配到的绿色分量</param>
    /// <param name="nb">匹配到的蓝色分量</param>
    public void FindNearest(Byte r, Byte g, Byte b, out Byte nr, out Byte ng, out Byte nb)
    {
        var index = FindNearestIndex(r, g, b) * 3;
        nr = _colors[index];
        ng = _colors[index + 1];
        nb = _colors[index + 2];
    }

    /// <summary>查找最接近的颜色索引</summary>
    /// <param name="r">红色分量</param>
    /// <param name="g">绿色分量</param>
    /// <param name="b">蓝色分量</param>
    /// <returns>调色板中的颜色索引</returns>
    internal Int32 FindNearestIndex(Byte r, Byte g, Byte b)
    {
        var best = Int32.MaxValue;
        var index = 0;
        for (var i = 0; i < _colors.Length; i += 3)
        {
            var dr = r - _colors[i];
            var dg = g - _colors[i + 1];
            var db = b - _colors[i + 2];
            var distance = dr * dr + dg * dg + db * db;
            if (distance < best)
            {
                best = distance;
                index = i;
                if (distance == 0) break;
            }
        }

        return index / 3;
    }

    /// <summary>从图像统计中位切割调色板</summary>
    /// <param name="source">源图像帧</param>
    /// <param name="colors">目标颜色数（1~256）</param>
    /// <returns>调色板</returns>
    public static ImagePalette FromImage(ImageFrame source, Int32 colors)
    {
        if (source == null) throw new ArgumentNullException(nameof(source));
        if (colors < 1 || colors > 256) throw new ArgumentOutOfRangeException(nameof(colors), colors, "Color count must be in [1, 256]");

        // 5-5-5 直方图：32768 个桶，桶内累加真实分量以便求平均色
        const Int32 Bins = 1 << 15;
        var counts = new Int32[Bins];
        var sumsR = new Int64[Bins];
        var sumsG = new Int64[Bins];
        var sumsB = new Int64[Bins];

        var format = source.Format;
        var bytes = format.GetBytesPerPixel();
        var src = source.GetPixelSpan();
        for (var y = 0; y < source.Height; y++)
        {
            var row = y * source.Stride;
            for (var x = 0; x < source.Width; x++)
            {
                ImagePixels.Read(src, row + x * bytes, format, out var r, out var g, out var b, out _);
                var bin = ((r >> 3) << 10) | ((g >> 3) << 5) | (b >> 3);
                counts[bin]++;
                sumsR[bin] += r;
                sumsG[bin] += g;
                sumsB[bin] += b;
            }
        }

        var used = new List<Int32>();
        for (var i = 0; i < Bins; i++)
        {
            if (counts[i] > 0) used.Add(i);
        }

        if (used.Count == 0) return new ImagePalette([0, 0, 0]);

        var boxes = new List<ColorBox> { ColorBox.Create(used, counts) };
        while (boxes.Count < colors)
        {
            var index = -1;
            var widest = -1;
            for (var i = 0; i < boxes.Count; i++)
            {
                var box = boxes[i];
                if (box.BinCount <= 1) continue;

                var range = box.MajorRange;
                if (range > widest)
                {
                    widest = range;
                    index = i;
                }
            }

            if (index < 0) break;

            var (left, right) = boxes[index].Split(counts);
            if (left == null || right == null) break;

            boxes[index] = left;
            boxes.Add(right);
        }

        var palette = new Byte[boxes.Count * 3];
        for (var i = 0; i < boxes.Count; i++)
        {
            boxes[i].GetAverage(sumsR, sumsG, sumsB, out var r, out var g, out var b);
            palette[i * 3] = r;
            palette[i * 3 + 1] = g;
            palette[i * 3 + 2] = b;
        }

        return new ImagePalette(palette);
    }

    /// <summary>中位切割的盒子，保存桶列表与像素总数</summary>
    private sealed class ColorBox
    {
        private readonly Int32[] _bins;
        private readonly Int32 _pixels;
        private readonly Int32 _minR, _maxR, _minG, _maxG, _minB, _maxB;

        private ColorBox(Int32[] bins, Int32 pixels, Int32 minR, Int32 maxR, Int32 minG, Int32 maxG, Int32 minB, Int32 maxB)
        {
            _bins = bins;
            _pixels = pixels;
            _minR = minR;
            _maxR = maxR;
            _minG = minG;
            _maxG = maxG;
            _minB = minB;
            _maxB = maxB;
        }

        /// <summary>桶数量</summary>
        public Int32 BinCount => _bins.Length;

        /// <summary>最宽通道的取值跨度</summary>
        public Int32 MajorRange => Math.Max(_maxR - _minR, Math.Max(_maxG - _minG, _maxB - _minB));

        public static ColorBox Create(List<Int32> bins, Int32[] counts)
        {
            Int32 minR = 31, maxR = 0, minG = 31, maxG = 0, minB = 31, maxB = 0;
            var pixels = 0;
            foreach (var bin in bins)
            {
                var r = (bin >> 10) & 31;
                var g = (bin >> 5) & 31;
                var b = bin & 31;
                if (r < minR) minR = r;
                if (r > maxR) maxR = r;
                if (g < minG) minG = g;
                if (g > maxG) maxG = g;
                if (b < minB) minB = b;
                if (b > maxB) maxB = b;
                pixels += counts[bin];
            }

            return new ColorBox(bins.ToArray(), pixels, minR, maxR, minG, maxG, minB, maxB);
        }

        public (ColorBox Left, ColorBox Right) Split(Int32[] counts)
        {
            // 按最宽通道排序后取像素数中位
            var axis = 0;
            var widest = _maxR - _minR;
            if (_maxG - _minG > widest)
            {
                axis = 1;
                widest = _maxG - _minG;
            }
            if (_maxB - _minB > widest) axis = 2;

            Array.Sort(_bins, (a, b) => Axis(a, axis).CompareTo(Axis(b, axis)));

            var half = _pixels / 2;
            var sum = 0;
            var split = 1;
            for (var i = 0; i < _bins.Length - 1; i++)
            {
                sum += counts[_bins[i]];
                split = i + 1;
                if (sum >= half) break;
            }

            var leftBins = new Int32[split];
            var rightBins = new Int32[_bins.Length - split];
            Array.Copy(_bins, 0, leftBins, 0, split);
            Array.Copy(_bins, split, rightBins, 0, rightBins.Length);

            return (Create(new List<Int32>(leftBins), counts), Create(new List<Int32>(rightBins), counts));
        }

        public void GetAverage(Int64[] sumsR, Int64[] sumsG, Int64[] sumsB, out Byte r, out Byte g, out Byte b)
        {
            if (_pixels <= 0)
            {
                r = g = b = 0;
                return;
            }

            Int64 sr = 0, sg = 0, sb = 0;
            foreach (var bin in _bins)
            {
                sr += sumsR[bin];
                sg += sumsG[bin];
                sb += sumsB[bin];
            }

            r = (Byte)(sr / _pixels);
            g = (Byte)(sg / _pixels);
            b = (Byte)(sb / _pixels);
        }

        private static Int32 Axis(Int32 bin, Int32 axis) => axis switch
        {
            0 => (bin >> 10) & 31,
            1 => (bin >> 5) & 31,
            _ => bin & 31,
        };
    }
}
