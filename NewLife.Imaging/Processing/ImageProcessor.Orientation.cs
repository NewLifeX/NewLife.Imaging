namespace NewLife.Imaging.Processing;

/// <summary>图像处理器：EXIF 方向自动旋正</summary>
public static partial class ImageProcessor
{
    /// <summary>按 EXIF 方向值把图像旋正</summary>
    /// <param name="source">源图像帧</param>
    /// <param name="orientation">EXIF Orientation（1~8），超出范围视为 1（不处理）</param>
    /// <returns>旋正后的新图像帧，像素格式与源一致</returns>
    /// <remarks>
    /// 映射关系：2 水平翻转、3 旋转 180、4 垂直翻转、5 主对角线转置、6 顺时针 90、
    /// 7 副对角线转置、8 逆时针 90。5/6/7/8 会交换宽高。
    /// </remarks>
    public static ImageFrame AutoOrient(ImageFrame source, Int32 orientation)
    {
        if (source == null) throw new ArgumentNullException(nameof(source));

        return orientation switch
        {
            2 => Flip(source, true, false),
            3 => Rotate(source, 180),
            4 => Flip(source, false, true),
            5 => Flip(Rotate(source, 90), true, false),
            6 => Rotate(source, 90),
            7 => Flip(Rotate(source, 90), false, true),
            8 => Rotate(source, 270),
            _ => CopyTight(source),
        };
    }

    /// <summary>按元数据里的 EXIF 方向值把图像旋正</summary>
    /// <param name="source">源图像帧</param>
    /// <param name="metadata">图像元数据，为 null 时返回紧密拷贝</param>
    /// <returns>旋正后的新图像帧</returns>
    public static ImageFrame AutoOrient(ImageFrame source, ImageMetadata metadata) =>
        AutoOrient(source, metadata?.Orientation ?? 1);
}
