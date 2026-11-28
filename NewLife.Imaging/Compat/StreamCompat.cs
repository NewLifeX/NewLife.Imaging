using System;
using System.IO;

namespace NewLife.Imaging;

/// <summary>流写入兼容层。netstandard2.1 及以上直接写入 Span，旧目标框架退化为数组写入。</summary>
internal static class StreamCompat
{
    /// <summary>写入字节跨度</summary>
    /// <param name="stream">目标流</param>
    /// <param name="data">待写入数据</param>
    public static void Write(Stream stream, ReadOnlySpan<Byte> data)
    {
#if NETSTANDARD2_1_OR_GREATER || NETCOREAPP
        stream.Write(data);
#else
        if (data.Length > 0) stream.Write(data.ToArray(), 0, data.Length);
#endif
    }
}
