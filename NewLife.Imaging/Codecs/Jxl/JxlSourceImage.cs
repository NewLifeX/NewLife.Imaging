namespace NewLife.Imaging.Codecs.Jxl;

/// <summary>JPEG XL 编码输入（整型通道平面）</summary>
/// <remarks>把常见像素格式拆成 1 或 3 个颜色平面，必要时追加一个 Alpha 平面；Alpha 全不透明时省略。</remarks>
internal sealed class JxlSourceImage
{
    /// <summary>图像宽度</summary>
    public Int32 Width;

    /// <summary>图像高度</summary>
    public Int32 Height;

    /// <summary>每样本位深</summary>
    public Int32 BitsPerSample;

    /// <summary>颜色通道是否为灰度</summary>
    public Boolean IsGray;

    /// <summary>是否带 Alpha 平面</summary>
    public Boolean HasAlpha;

    /// <summary>通道平面，顺序为颜色通道在前、Alpha 在后</summary>
    public List<Int32[]> Channels = [];

    /// <summary>按像素格式拆分通道</summary>
    /// <param name="frame">图像帧</param>
    /// <returns>编码输入</returns>
    public static JxlSourceImage Create(ImageFrame frame)
    {
        if (frame == null) throw new ArgumentNullException(nameof(frame));

        var width = frame.Width;
        var height = frame.Height;
        var result = new JxlSourceImage { Width = width, Height = height };

        switch (frame.Format)
        {
            case PixelFormat.Gray8:
                result.IsGray = true;
                result.BitsPerSample = 8;
                result.Channels.Add(ReadGray8(frame));
                break;

            case PixelFormat.Gray16:
                result.IsGray = true;
                result.BitsPerSample = 16;
                result.Channels.Add(ReadGray16(frame));
                break;

            case PixelFormat.Rgb24:
            case PixelFormat.Bgr24:
                result.BitsPerSample = 8;
                result.Channels.AddRange(ReadRgb24(frame, frame.Format == PixelFormat.Bgr24));
                break;

            case PixelFormat.Rgb48:
                result.BitsPerSample = 16;
                result.Channels.AddRange(ReadRgb48(frame));
                break;

            case PixelFormat.Rgba32:
            case PixelFormat.Bgra32:
            {
                result.BitsPerSample = 8;
                var bgra = frame.Format == PixelFormat.Bgra32;
                result.Channels.AddRange(ReadRgb24(frame, bgra));

                var alpha = new Int32[width * height];
                var opaque = true;
                for (var y = 0; y < height; y++)
                {
                    var row = frame.GetRowSpan(y);
                    var offset = y * width;
                    for (var x = 0; x < width; x++)
                    {
                        var value = row[x * 4 + 3];
                        alpha[offset + x] = value;
                        if (value != 255) opaque = false;
                    }
                }
                if (!opaque)
                {
                    result.HasAlpha = true;
                    result.Channels.Add(alpha);
                }
                break;
            }

            case PixelFormat.Rgba64:
            {
                result.BitsPerSample = 16;
                var rgb = ReadRgb48(frame);
                result.Channels.AddRange(rgb);

                var alpha = new Int32[width * height];
                var opaque = true;
                for (var y = 0; y < height; y++)
                {
                    var row = frame.GetRowSpan(y);
                    var offset = y * width;
                    for (var x = 0; x < width; x++)
                    {
                        var index = x * 8 + 6;
                        var value = row[index] | (row[index + 1] << 8);
                        alpha[offset + x] = value;
                        if (value != 65535) opaque = false;
                    }
                }
                if (!opaque)
                {
                    result.HasAlpha = true;
                    result.Channels.Add(alpha);
                }
                break;
            }

            default:
                throw new NotSupportedException($"JPEG XL encoder does not support pixel format {frame.Format}.");
        }

        return result;
    }

    private static Int32[] ReadGray8(ImageFrame frame)
    {
        var width = frame.Width;
        var data = new Int32[width * frame.Height];
        for (var y = 0; y < frame.Height; y++)
        {
            var row = frame.GetRowSpan(y);
            var offset = y * width;
            for (var x = 0; x < width; x++) data[offset + x] = row[x];
        }

        return data;
    }

    private static Int32[] ReadGray16(ImageFrame frame)
    {
        var width = frame.Width;
        var data = new Int32[width * frame.Height];
        for (var y = 0; y < frame.Height; y++)
        {
            var row = frame.GetRowSpan(y);
            var offset = y * width;
            for (var x = 0; x < width; x++)
            {
                var index = x * 2;
                data[offset + x] = row[index] | (row[index + 1] << 8);
            }
        }

        return data;
    }

    private static List<Int32[]> ReadRgb24(ImageFrame frame, Boolean bgr)
    {
        var width = frame.Width;
        var height = frame.Height;
        var r = new Int32[width * height];
        var g = new Int32[width * height];
        var b = new Int32[width * height];
        var step = frame.Format is PixelFormat.Rgba32 or PixelFormat.Bgra32 ? 4 : 3;

        for (var y = 0; y < height; y++)
        {
            var row = frame.GetRowSpan(y);
            var offset = y * width;
            for (var x = 0; x < width; x++)
            {
                var index = x * step;
                if (bgr)
                {
                    b[offset + x] = row[index];
                    g[offset + x] = row[index + 1];
                    r[offset + x] = row[index + 2];
                }
                else
                {
                    r[offset + x] = row[index];
                    g[offset + x] = row[index + 1];
                    b[offset + x] = row[index + 2];
                }
            }
        }

        return [r, g, b];
    }

    private static List<Int32[]> ReadRgb48(ImageFrame frame)
    {
        var width = frame.Width;
        var height = frame.Height;
        var r = new Int32[width * height];
        var g = new Int32[width * height];
        var b = new Int32[width * height];
        var step = frame.Format == PixelFormat.Rgba64 ? 8 : 6;

        for (var y = 0; y < height; y++)
        {
            var row = frame.GetRowSpan(y);
            var offset = y * width;
            for (var x = 0; x < width; x++)
            {
                var index = x * step;
                r[offset + x] = row[index] | (row[index + 1] << 8);
                g[offset + x] = row[index + 2] | (row[index + 3] << 8);
                b[offset + x] = row[index + 4] | (row[index + 5] << 8);
            }
        }

        return [r, g, b];
    }
}
