namespace NewLife.Imaging.Benchmarks;

/// <summary>基准测试图像，RGBA32 紧密排列</summary>
public sealed class PerfImage
{
    /// <summary>名称</summary>
    public String Name { get; }

    /// <summary>宽度</summary>
    public Int32 Width { get; }

    /// <summary>高度</summary>
    public Int32 Height { get; }

    /// <summary>RGBA32 像素，长度 = 宽 × 高 × 4</summary>
    public Byte[] Rgba { get; }

    /// <summary>实例化</summary>
    public PerfImage(String name, Int32 width, Int32 height, Byte[] rgba)
    {
        Name = name;
        Width = width;
        Height = height;
        Rgba = rgba;
    }
}

/// <summary>确定性测试语料工厂，避免依赖外部图片文件</summary>
public static class PerfCorpus
{
    /// <summary>照片风格：多倍频噪声 + 颗粒，默认 1024×1024</summary>
    public static PerfImage Photo(Int32 size = 1024) => Generate("photo", size, size, (x, y) =>
    {
        var n1 = Fbm(x, y, 256, 1);
        var n2 = Fbm(x, y, 256, 2);
        var n3 = Fbm(x, y, 256, 3);
        var grain = (Hash(x, y, 99) - 0.5) * 10;

        var r = 40 + 180 * n1 + 40 * n2;
        var g = 30 + 170 * n2 + 45 * n3;
        var b = 25 + 150 * n3 + 40 * n1;
        var vignette = 1 - 0.35 * Dist(x, y, size);
        return new Rgba(
            Clamp(r * vignette + grain),
            Clamp(g * vignette + grain),
            Clamp(b * vignette + grain),
            255);
    });

    /// <summary>截图风格：大片纯色、边框与“文字”块，默认 1024×768</summary>
    public static PerfImage Screenshot(Int32 width = 1024, Int32 height = 768)
    {
        var rgba = new Byte[width * height * 4];
        Fill(rgba, new Rgba(244, 246, 249, 255));

        // 顶栏
        FillRect(rgba, width, height, 0, 0, width, 48, new Rgba(32, 78, 145, 255));
        FillRect(rgba, width, height, 16, 16, 120, 16, new Rgba(235, 240, 248, 255));

        // 侧边栏与卡片
        FillRect(rgba, width, height, 0, 48, 220, height - 48, new Rgba(252, 253, 255, 255));
        for (var i = 0; i < 9; i++)
            FillRect(rgba, width, height, 16, 72 + i * 36, 140 - i * 6, 12, new Rgba(90, 98, 112, 255));

        for (var row = 0; row < 3; row++)
        {
            for (var col = 0; col < 3; col++)
            {
                var x = 248 + col * 256;
                var y = 72 + row * 232;
                FillRect(rgba, width, height, x, y, 232, 208, new Rgba(255, 255, 255, 255));
                FillRect(rgba, width, height, x, y, 232, 2, new Rgba(205, 212, 224, 255));
                FillRect(rgba, width, height, x, y + 206, 232, 2, new Rgba(205, 212, 224, 255));
                FillRect(rgba, width, height, x + 16, y + 16, 80, 24, new Rgba((Byte)(40 + row * 55), (Byte)(110 + col * 40), 170, 255));

                // 模拟文字行
                for (var line = 0; line < 6; line++)
                {
                    var lw = 200 - (line * 37 + row * 13 + col * 19) % 140;
                    FillRect(rgba, width, height, x + 16, y + 60 + line * 22, lw, 8, new Rgba(112, 118, 128, 255));
                }
            }
        }

        // 一条折线图
        for (var i = 0; i < 200; i++)
        {
            var px = 260 + i;
            var py = 420 + (Int32)(60 * Math.Sin(i * 0.08) + 30 * Math.Sin(i * 0.021));
            FillRect(rgba, width, height, px, py, 1, 3, new Rgba(220, 80, 60, 255));
        }

        return new PerfImage("screenshot", width, height, rgba);
    }

    /// <summary>带 Alpha 的渐变图，默认 512×512</summary>
    public static PerfImage Alpha(Int32 size = 512) => Generate("alpha", size, size, (x, y) =>
    {
        var n1 = Fbm(x, y, 128, 11);
        var n2 = Fbm(x, y, 128, 12);
        var cx = x - size / 2.0;
        var cy = y - size / 2.0;
        var d = Math.Sqrt(cx * cx + cy * cy) / (size * 0.5);
        var a = Clamp(255 * (1.15 - d));

        // 左上角保持完全透明，检验解码器对 Alpha 的处理
        if (x < size / 4 && y < size / 4) a = 0;

        return new Rgba(Clamp(60 + 170 * n1), Clamp(50 + 160 * n2), Clamp(70 + 150 * n1), a);
    });

    /// <summary>随机噪声图，默认 512×512，最坏情况</summary>
    public static PerfImage Noise(Int32 size = 512)
    {
        var rgba = new Byte[size * size * 4];
        var state = 0x9E3779B9u;
        for (var i = 0; i < rgba.Length; i += 4)
        {
            state ^= state << 13;
            state ^= state >> 17;
            state ^= state << 5;
            rgba[i] = (Byte)state;
            rgba[i + 1] = (Byte)(state >> 8);
            rgba[i + 2] = (Byte)(state >> 16);
            rgba[i + 3] = 255;
        }

        return new PerfImage("noise", size, size, rgba);
    }

    #region 辅助
    private readonly struct Rgba
    {
        public readonly Byte R;
        public readonly Byte G;
        public readonly Byte B;
        public readonly Byte A;

        public Rgba(Byte r, Byte g, Byte b, Byte a)
        {
            R = r;
            G = g;
            B = b;
            A = a;
        }
    }

    private static PerfImage Generate(String name, Int32 width, Int32 height, Func<Int32, Int32, Rgba> shader)
    {
        var rgba = new Byte[width * height * 4];
        var i = 0;
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                var c = shader(x, y);
                rgba[i++] = c.R;
                rgba[i++] = c.G;
                rgba[i++] = c.B;
                rgba[i++] = c.A;
            }
        }

        return new PerfImage(name, width, height, rgba);
    }

    private static Byte Clamp(Double value) => value <= 0 ? (Byte)0 : value >= 255 ? (Byte)255 : (Byte)(value + 0.5);

    private static Double Dist(Int32 x, Int32 y, Int32 size)
    {
        var cx = (x - size / 2.0) / (size * 0.5);
        var cy = (y - size / 2.0) / (size * 0.5);
        return Math.Min(1, Math.Sqrt(cx * cx + cy * cy));
    }

    private static Double Fbm(Int32 x, Int32 y, Int32 scale, UInt32 seed)
    {
        Double sum = 0;
        Double amplitude = 1;
        Double total = 0;
        for (var octave = 0; octave < 5; octave++)
        {
            var cell = Math.Max(2, scale >> octave);
            sum += amplitude * ValueNoise(x, y, cell, seed + (UInt32)octave * 101);
            total += amplitude;
            amplitude *= 0.55;
        }

        return sum / total;
    }

    private static Double ValueNoise(Int32 x, Int32 y, Int32 cell, UInt32 seed)
    {
        var gx = x / cell;
        var gy = y / cell;
        var fx = (x % cell) / (Double)cell;
        var fy = (y % cell) / (Double)cell;
        fx = fx * fx * (3 - 2 * fx);
        fy = fy * fy * (3 - 2 * fy);

        var v00 = Hash(gx, gy, seed);
        var v10 = Hash(gx + 1, gy, seed);
        var v01 = Hash(gx, gy + 1, seed);
        var v11 = Hash(gx + 1, gy + 1, seed);
        var top = v00 + (v10 - v00) * fx;
        var bottom = v01 + (v11 - v01) * fx;

        return top + (bottom - top) * fy;
    }

    private static Double Hash(Int32 x, Int32 y, UInt32 seed)
    {
        var h = (UInt32)x * 374761393u + (UInt32)y * 668265263u + seed * 2246822519u;
        h = (h ^ (h >> 13)) * 1274126177u;
        return ((h ^ (h >> 16)) & 0xFFFFFF) / 16777215.0;
    }

    private static void Fill(Byte[] rgba, Rgba color)
    {
        for (var i = 0; i < rgba.Length; i += 4)
        {
            rgba[i] = color.R;
            rgba[i + 1] = color.G;
            rgba[i + 2] = color.B;
            rgba[i + 3] = color.A;
        }
    }

    private static void FillRect(Byte[] rgba, Int32 width, Int32 height, Int32 x, Int32 y, Int32 w, Int32 h, Rgba color)
    {
        var x0 = Math.Max(0, x);
        var y0 = Math.Max(0, y);
        var x1 = Math.Min(width, x + w);
        var y1 = Math.Min(height, y + h);
        for (var py = y0; py < y1; py++)
        {
            var offset = (py * width + x0) * 4;
            for (var px = x0; px < x1; px++)
            {
                rgba[offset++] = color.R;
                rgba[offset++] = color.G;
                rgba[offset++] = color.B;
                rgba[offset++] = color.A;
            }
        }
    }
    #endregion
}
