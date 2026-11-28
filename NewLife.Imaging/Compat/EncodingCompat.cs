using System.Text;

namespace NewLife.Imaging;

/// <summary>字符串编码兼容层。netstandard2.1 及以上直接从 Span 解码，旧目标框架退化为数组。</summary>
internal static class EncodingCompat
{
    /// <summary>把字节跨度按指定编码解码为字符串</summary>
    /// <param name="encoding">字符编码</param>
    /// <param name="data">字节数据</param>
    /// <returns>解码后的字符串</returns>
    public static String GetString(Encoding encoding, ReadOnlySpan<Byte> data)
    {
#if NETSTANDARD2_1_OR_GREATER || NETCOREAPP
        return encoding.GetString(data);
#else
        return encoding.GetString(data.ToArray());
#endif
    }
}
