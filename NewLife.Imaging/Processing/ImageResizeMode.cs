namespace NewLife.Imaging.Processing;

/// <summary>图像缩放插值模式</summary>
public enum ImageResizeMode
{
    /// <summary>最近邻，直接取最近源像素，速度最快，适合像素画与缩略图</summary>
    NearestNeighbor = 0,

    /// <summary>双线性，按周围四像素加权平均，放大更平滑</summary>
    Bilinear = 1,

    /// <summary>双三次（Catmull-Rom），用 4×4 邻域加权，放大细节更锐利</summary>
    Bicubic = 2,

    /// <summary>面积平均，按源像素覆盖面积加权，缩小照片时抗摩尔纹最好；放大时退化为双线性</summary>
    Area = 3,
}
