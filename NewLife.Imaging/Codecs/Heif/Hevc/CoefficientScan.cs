namespace NewLife.Imaging.Codecs.Heif.Hevc;

/// <summary>系数扫描顺序</summary>
/// <remarks>
/// 按 H.265 6.5.3~6.5.5 生成对角、水平、垂直扫描。位置编码为 x | (y &lt;&lt; 4)，
/// 索引按 log2 尺寸（0~3）与扫描方式排列，供子块扫描和 4×4 块内扫描共用。
/// </remarks>
internal static class CoefficientScan
{
    /// <summary>对角扫描</summary>
    public const Int32 Diagonal = 0;

    /// <summary>水平扫描</summary>
    public const Int32 Horizontal = 1;

    /// <summary>垂直扫描</summary>
    public const Int32 Vertical = 2;

    private static readonly Byte[][] _orders = CreateOrders();

    /// <summary>获取扫描顺序</summary>
    /// <param name="log2Size">块尺寸的 log2，0~3</param>
    /// <param name="scan">扫描方式</param>
    /// <returns>按扫描顺序排列的位置，元素为 x | (y &lt;&lt; 4)</returns>
    public static ReadOnlySpan<Byte> Get(Int32 log2Size, Int32 scan) => _orders[(log2Size * 3) + scan];

    private static Byte[][] CreateOrders()
    {
        var orders = new Byte[12][];
        for (var log2 = 0; log2 <= 3; log2++)
        {
            var size = 1 << log2;
            var diagonal = new Byte[size * size];
            var index = 0;
            var x = 0;
            var y = 0;
            while (index < diagonal.Length)
            {
                while (y >= 0)
                {
                    if (x < size && y < size) diagonal[index++] = (Byte)(x | (y << 4));
                    y--;
                    x++;
                }

                y = x;
                x = 0;
            }

            var horizontal = new Byte[size * size];
            var vertical = new Byte[size * size];
            for (var k = 0; k < horizontal.Length; k++)
            {
                horizontal[k] = (Byte)((k % size) | ((k / size) << 4));
                vertical[k] = (Byte)((k / size) | ((k % size) << 4));
            }

            orders[(log2 * 3) + Diagonal] = diagonal;
            orders[(log2 * 3) + Horizontal] = horizontal;
            orders[(log2 * 3) + Vertical] = vertical;
        }

        return orders;
    }
}
