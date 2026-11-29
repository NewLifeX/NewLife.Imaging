namespace NewLife.Imaging.Processing;

/// <summary>图像处理器：Alpha 预乘与合成</summary>
/// <remarks>预乘 Alpha 是合成与缩放前的推荐表示，可避免半透明边缘出现暗边。</remarks>
public static partial class ImageProcessor
{
    #region 预乘
    /// <summary>转换为预乘 Alpha（仅 32 位格式生效）</summary>
    /// <param name="source">源图像帧</param>
    /// <returns>预乘后的新图像帧；非 32 位格式直接返回紧密拷贝</returns>
    public static ImageFrame Premultiply(ImageFrame source)
    {
        if (source == null) throw new ArgumentNullException(nameof(source));
        if (source.Format != PixelFormat.Rgba32 && source.Format != PixelFormat.Bgra32) return CopyTight(source);

        var result = CopyTight(source);
        var data = result.GetPixelSpan();
        var format = result.Format;
        for (var y = 0; y < result.Height; y++)
        {
            var row = y * result.Stride;
            for (var x = 0; x < result.Width; x++)
            {
                ImagePixels.Read(data, row + x * 4, format, out var r, out var g, out var b, out var a);
                ImagePixels.Write(data, row + x * 4, format, Mul(r, a), Mul(g, a), Mul(b, a), a);
            }
        }

        return result;
    }

    /// <summary>从预乘 Alpha 还原为直通 Alpha（仅 32 位格式生效）</summary>
    /// <param name="source">源图像帧</param>
    /// <returns>反预乘后的新图像帧；Alpha 为 0 的像素保持全透明</returns>
    public static ImageFrame Unpremultiply(ImageFrame source)
    {
        if (source == null) throw new ArgumentNullException(nameof(source));
        if (source.Format != PixelFormat.Rgba32 && source.Format != PixelFormat.Bgra32) return CopyTight(source);

        var result = CopyTight(source);
        var data = result.GetPixelSpan();
        var format = result.Format;
        for (var y = 0; y < result.Height; y++)
        {
            var row = y * result.Stride;
            for (var x = 0; x < result.Width; x++)
            {
                ImagePixels.Read(data, row + x * 4, format, out var r, out var g, out var b, out var a);
                if (a == 0)
                {
                    ImagePixels.Write(data, row + x * 4, format, 0, 0, 0, 0);
                    continue;
                }

                ImagePixels.Write(data, row + x * 4, format, Div(r, a), Div(g, a), Div(b, a), a);
            }
        }

        return result;
    }

    private static Byte Mul(Byte value, Byte alpha) => (Byte)((value * alpha + 127) / 255);

    private static Byte Div(Byte value, Byte alpha)
    {
        var result = value * 255 / alpha;

        return result >= 255 ? (Byte)255 : (Byte)result;
    }
    #endregion

    #region 合成
    /// <summary>按 Porter-Duff 规则把源帧合成到目标帧副本上</summary>
    /// <param name="destination">目标帧，不会被修改</param>
    /// <param name="source">源帧，格式不同时自动转换</param>
    /// <param name="x">源帧左上角在目标中的 X 坐标</param>
    /// <param name="y">源帧左上角在目标中的 Y 坐标</param>
    /// <param name="mode">合成模式，默认 Source Over</param>
    /// <returns>合成后的新图像帧，格式与目标一致</returns>
    /// <remarks>仅按 8 位 Alpha 计算，超出目标边界的部分自动裁剪。</remarks>
    public static ImageFrame Composite(ImageFrame destination, ImageFrame source, Int32 x, Int32 y, ImageBlendMode mode = ImageBlendMode.SourceOver)
    {
        if (destination == null) throw new ArgumentNullException(nameof(destination));
        if (source == null) throw new ArgumentNullException(nameof(source));

        var result = CopyTight(destination);
        var format = result.Format;
        var bytes = format.GetBytesPerPixel();
        var hasAlpha = bytes == 4;
        var layer = source.Format == format ? source : Convert(source, format);
        var srcStride = layer.Stride;
        var dstStride = result.Stride;

        void CompositeRow(Int32 ty)
        {
            var sy = ty - y;
            if (sy < 0 || sy >= layer.Height) return;

            var src = layer.GetPixelSpan();
            var dst = result.GetPixelSpan();
            var srcRow = sy * srcStride;
            var dstRow = ty * dstStride;
            var sxStart = Math.Max(0, -x);
            var sxEnd = Math.Min(layer.Width, result.Width - x);
            for (var sx = sxStart; sx < sxEnd; sx++)
            {
                var tx = x + sx;
                var srcOffset = srcRow + sx * bytes;
                ImagePixels.Read(src, srcOffset, format, out var sr, out var sg, out var sb, out var sa);

                var dstOffset = dstRow + tx * bytes;
                if (mode == ImageBlendMode.SourceOver && sa == 255)
                {
                    src.Slice(srcOffset, bytes).CopyTo(dst.Slice(dstOffset, bytes));
                    continue;
                }

                ImagePixels.Read(dst, dstOffset, format, out var dr, out var dg, out var db, out var da);
                if (!hasAlpha) da = 255;

                Compose(mode, sr, sg, sb, sa, dr, dg, db, da, out var or, out var og, out var ob, out var oa);

                ImagePixels.Write(dst, dstOffset, format, or, og, ob, oa);
            }
        }

        if (UseParallel(result.Width, result.Height))
            Parallel.For(0, result.Height, CompositeRow);
        else
            for (var ty = 0; ty < result.Height; ty++) CompositeRow(ty);

        return result;
    }

    private static void Compose(ImageBlendMode mode, Byte sr, Byte sg, Byte sb, Byte sa, Byte dr, Byte dg, Byte db, Byte da,
        out Byte outR, out Byte outG, out Byte outB, out Byte outA)
    {
        // 归一化到 0~1 的定点运算（放大 255 倍）
        var fs = sa / 255d;
        var fd = da / 255d;
        var fo = mode switch
        {
            ImageBlendMode.Clear => 0,
            ImageBlendMode.Copy => fs,
            ImageBlendMode.SourceIn => fs * fd,
            ImageBlendMode.SourceOut => fs * (1 - fd),
            ImageBlendMode.SourceOver => fs + fd * (1 - fs),
            ImageBlendMode.DestinationIn => fd * fs,
            ImageBlendMode.DestinationOut => fd * (1 - fs),
            ImageBlendMode.DestinationOver => fd + fs * (1 - fd),
            ImageBlendMode.Xor => fs * (1 - fd) + fd * (1 - fs),
            ImageBlendMode.Plus => Math.Min(1, fs + fd),
            _ => fs + fd * (1 - fs),
        };

        if (fo <= 0)
        {
            outR = outG = outB = outA = 0;
            return;
        }

        var sWeight = mode switch
        {
            ImageBlendMode.DestinationIn or ImageBlendMode.DestinationOut or ImageBlendMode.DestinationOver or ImageBlendMode.Clear => 0,
            _ => fs,
        };
        var dWeight = mode switch
        {
            ImageBlendMode.Copy or ImageBlendMode.SourceIn or ImageBlendMode.SourceOut or ImageBlendMode.Clear => 0,
            _ => fd * (1 - fs),
        };
        if (mode == ImageBlendMode.Plus)
        {
            sWeight = fs;
            dWeight = fd;
        }

        var scale = sWeight + dWeight;
        if (scale <= 0)
        {
            outR = outG = outB = 0;
            outA = ToByteEx(fo * 255);
            return;
        }

        outR = ToByteEx((sr * sWeight + dr * dWeight) / scale);
        outG = ToByteEx((sg * sWeight + dg * dWeight) / scale);
        outB = ToByteEx((sb * sWeight + db * dWeight) / scale);
        outA = ToByteEx(fo * 255);
    }
    #endregion
}

/// <summary>Porter-Duff 合成模式</summary>
public enum ImageBlendMode
{
    /// <summary>源覆盖在目标之上（默认）</summary>
    SourceOver = 0,

    /// <summary>直接用源替换目标</summary>
    Copy = 1,

    /// <summary>只保留源与目标重叠的部分</summary>
    SourceIn = 2,

    /// <summary>只保留源在目标之外的部分</summary>
    SourceOut = 3,

    /// <summary>源绘制在目标之下</summary>
    DestinationOver = 4,

    /// <summary>只保留目标与源重叠的部分</summary>
    DestinationIn = 5,

    /// <summary>只保留目标在源之外的部分</summary>
    DestinationOut = 6,

    /// <summary>异或，重叠部分被清除</summary>
    Xor = 7,

    /// <summary>叠加亮度（加色）</summary>
    Plus = 8,

    /// <summary>清除目标区域</summary>
    Clear = 9,
}
