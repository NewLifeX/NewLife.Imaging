using NewLife.Imaging.Drawing;

namespace NewLife.Imaging.Processing;

/// <summary>缩略图与背景铺平</summary>
public static partial class ImageProcessor
{
    /// <summary>按最大宽高等比缩放生成缩略图</summary>
    /// <param name="source">源帧，不会被修改</param>
    /// <param name="maxWidth">最大宽度，必须大于 0</param>
    /// <param name="maxHeight">最大高度，必须大于 0</param>
    /// <param name="mode">缩放插值方式，默认面积平均，缩小时抗摩尔纹最好</param>
    /// <param name="fill">为 true 时按“覆盖”缩放再居中裁剪到最大尺寸，用于头像等必须撑满的场景</param>
    /// <param name="background">填充底色；有值时把等比缩放结果居中放到该底色的最大尺寸画布上</param>
    /// <returns>缩略图帧</returns>
    /// <remarks>
    /// 三种模式按优先级取其一：<paramref name="fill"/> 为 true 时居中裁剪；否则 <paramref name="background"/> 有值时居中填充；
    /// 两者都没有时只做等比缩放，且不会放大源图（源图小于边界时返回副本）。填充与裁剪模式允许放大，以便产出固定尺寸。
    /// </remarks>
    /// <example>
    /// <code>
    /// var thumb = ImageProcessor.CreateThumbnail(frame, 160, 160);
    /// var avatar = ImageProcessor.CreateThumbnail(frame, 64, 64, ImageResizeMode.Area, fill: true);
    /// var padded = ImageProcessor.CreateThumbnail(frame, 200, 200, ImageResizeMode.Area, background: ImageColor.White);
    /// </code>
    /// </example>
    public static ImageFrame CreateThumbnail(ImageFrame source, Int32 maxWidth, Int32 maxHeight, ImageResizeMode mode = ImageResizeMode.Area, Boolean fill = false, ImageColor? background = null)
    {
        if (source == null) throw new ArgumentNullException(nameof(source));
        if (maxWidth <= 0) throw new ArgumentOutOfRangeException(nameof(maxWidth), "Max width must be positive.");
        if (maxHeight <= 0) throw new ArgumentOutOfRangeException(nameof(maxHeight), "Max height must be positive.");

        if (fill)
        {
            // 覆盖：短边撑满后居中裁剪长边；长边允许超出上限，裁剪时再截断
            var cover = Math.Max((Single)maxWidth / source.Width, (Single)maxHeight / source.Height);
            var scaled = Resize(source, Math.Max(1, (Int32)Math.Round(source.Width * cover)), Math.Max(1, (Int32)Math.Round(source.Height * cover)), mode);

            return Crop(scaled, (scaled.Width - maxWidth) / 2, (scaled.Height - maxHeight) / 2, maxWidth, maxHeight);
        }

        var ratio = Math.Min((Single)maxWidth / source.Width, (Single)maxHeight / source.Height);

        if (background.HasValue)
        {
            var width = Scale(source.Width, ratio, maxWidth);
            var height = Scale(source.Height, ratio, maxHeight);
            var scaled = Resize(source, width, height, mode);

            return Pad(scaled, maxWidth, maxHeight, background.Value);
        }

        // 纯等比缩放不放大小图，避免列表页出现模糊拉伸
        if (ratio >= 1) return source.Clone();

        return Resize(source, Scale(source.Width, ratio, maxWidth), Scale(source.Height, ratio, maxHeight), mode);
    }

    /// <summary>把带 Alpha 的帧合成到指定底色</summary>
    /// <param name="source">源帧，不会被修改</param>
    /// <param name="background">底色，默认白色</param>
    /// <returns>Alpha 全部为 255 的 RGBA32 帧</returns>
    /// <remarks>按 Source Over 规则合成，供转 JPEG 等不支持 Alpha 的格式前使用；源帧没有 Alpha 通道时等价于转成 RGBA32。</remarks>
    /// <example>
    /// <code>
    /// var opaque = ImageProcessor.Flatten(frame);
    /// var onBlack = ImageProcessor.Flatten(frame, ImageColor.Black);
    /// </code>
    /// </example>
    public static ImageFrame Flatten(ImageFrame source, ImageColor? background = null)
    {
        if (source == null) throw new ArgumentNullException(nameof(source));

        var bg = background ?? ImageColor.White;
        var frame = source.Format == PixelFormat.Rgba32 ? source : Convert(source, PixelFormat.Rgba32);
        var result = new ImageFrame(frame.Width, frame.Height, PixelFormat.Rgba32);
        var pixels = frame.GetPixelSpan();
        var target = result.GetPixelSpan();

        for (var i = 0; i + 3 < pixels.Length; i += 4)
        {
            var alpha = pixels[i + 3];
            if (alpha == 255)
            {
                target[i] = pixels[i];
                target[i + 1] = pixels[i + 1];
                target[i + 2] = pixels[i + 2];
            }
            else if (alpha == 0)
            {
                target[i] = bg.R;
                target[i + 1] = bg.G;
                target[i + 2] = bg.B;
            }
            else
            {
                var remain = 255 - alpha;
                target[i] = (Byte)((pixels[i] * alpha + bg.R * remain + 127) / 255);
                target[i + 1] = (Byte)((pixels[i + 1] * alpha + bg.G * remain + 127) / 255);
                target[i + 2] = (Byte)((pixels[i + 2] * alpha + bg.B * remain + 127) / 255);
            }
            target[i + 3] = 255;
        }

        return result;
    }

    /// <summary>按缩放比例换算目标边长，四舍五入并限制在 1 到上限之间</summary>
    /// <param name="length">源边长</param>
    /// <param name="ratio">缩放比例</param>
    /// <param name="limit">边长上限</param>
    /// <returns>目标边长</returns>
    private static Int32 Scale(Int32 length, Single ratio, Int32 limit)
    {
        var value = (Int32)Math.Round(length * ratio);
        if (value < 1) value = 1;
        if (value > limit) value = limit;

        return value;
    }

    /// <summary>把缩放结果居中放到指定尺寸的底色画布上</summary>
    /// <param name="scaled">已缩放的帧</param>
    /// <param name="width">画布宽度</param>
    /// <param name="height">画布高度</param>
    /// <param name="background">底色</param>
    /// <returns>RGBA32 画布</returns>
    private static ImageFrame Pad(ImageFrame scaled, Int32 width, Int32 height, ImageColor background)
    {
        var canvas = new ImageFrame(width, height, PixelFormat.Rgba32);
        var pixels = canvas.GetPixelSpan();
        var x0 = (width - scaled.Width) / 2;
        var y0 = (height - scaled.Height) / 2;

        // 先铺底色，再把缩放结果按 Source Over 合成到中间
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                var i = (y * width + x) * 4;
                pixels[i] = background.R;
                pixels[i + 1] = background.G;
                pixels[i + 2] = background.B;
                pixels[i + 3] = 255;
            }
        }

        var source = scaled.Format == PixelFormat.Rgba32 ? scaled : Convert(scaled, PixelFormat.Rgba32);
        var sample = source.GetPixelSpan();
        for (var y = 0; y < scaled.Height; y++)
        {
            var dy = y + y0;
            if (dy < 0 || dy >= height) continue;

            for (var x = 0; x < scaled.Width; x++)
            {
                var dx = x + x0;
                if (dx < 0 || dx >= width) continue;

                var s = (y * scaled.Width + x) * 4;
                var d = (dy * width + dx) * 4;
                var alpha = sample[s + 3];
                if (alpha == 255)
                {
                    pixels[d] = sample[s];
                    pixels[d + 1] = sample[s + 1];
                    pixels[d + 2] = sample[s + 2];
                }
                else if (alpha != 0)
                {
                    var remain = 255 - alpha;
                    pixels[d] = (Byte)((sample[s] * alpha + pixels[d] * remain + 127) / 255);
                    pixels[d + 1] = (Byte)((sample[s + 1] * alpha + pixels[d + 1] * remain + 127) / 255);
                    pixels[d + 2] = (Byte)((sample[s + 2] * alpha + pixels[d + 2] * remain + 127) / 255);
                }
            }
        }

        return canvas;
    }
}
