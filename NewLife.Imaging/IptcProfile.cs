using System.IO;
using System.Text;

namespace NewLife.Imaging;

/// <summary>IPTC IIM 数据集</summary>
/// <param name="Record">记录号</param>
/// <param name="Dataset">数据集号</param>
/// <param name="Value">原始值</param>
public readonly record struct IptcEntry(Byte Record, Byte Dataset, Byte[] Value)
{
    /// <summary>按 UTF-8 解码的文本值</summary>
    public String Text => Encoding.UTF8.GetString(Value);
}

/// <summary>IPTC 标签模型</summary>
/// <remarks>解析 IIM 1.1 数据集，保留全部记录并提供常用字段。</remarks>
public sealed class IptcProfile
{
    private readonly List<IptcEntry> _entries = [];

    /// <summary>全部数据集</summary>
    public IReadOnlyList<IptcEntry> Entries => _entries;

    /// <summary>标题</summary>
    public String ObjectName => GetText(2, 5);

    /// <summary>说明/标题正文</summary>
    public String Caption => GetText(2, 120);

    /// <summary>作者</summary>
    public String Byline => GetText(2, 80);

    /// <summary>版权声明</summary>
    public String Copyright => GetText(2, 116);

    /// <summary>关键词</summary>
    public IReadOnlyList<String> Keywords => _entries.FindAll(e => e.Record == 2 && e.Dataset == 25).ConvertAll(e => e.Text);

    /// <summary>设置文本数据集</summary>
    /// <param name="record">记录号</param>
    /// <param name="dataset">数据集号</param>
    /// <param name="value">文本值；传 null 删除</param>
    public void SetText(Byte record, Byte dataset, String value)
    {
        _entries.RemoveAll(e => e.Record == record && e.Dataset == dataset);
        if (value != null) _entries.Add(new IptcEntry(record, dataset, Encoding.UTF8.GetBytes(value)));
    }

    /// <summary>添加关键词</summary>
    /// <param name="keyword">关键词</param>
    public void AddKeyword(String keyword)
    {
        if (!String.IsNullOrEmpty(keyword)) _entries.Add(new IptcEntry(2, 25, Encoding.UTF8.GetBytes(keyword)));
    }

    /// <summary>序列化为 IPTC IIM 数据</summary>
    /// <returns>原始 IPTC 数据集</returns>
    public Byte[] ToByteArray()
    {
        using var stream = new MemoryStream();
        foreach (var entry in _entries)
        {
            stream.WriteByte(0x1C);
            stream.WriteByte(entry.Record);
            stream.WriteByte(entry.Dataset);
            if (entry.Value.Length <= 0x7FFF)
            {
                stream.WriteByte((Byte)(entry.Value.Length >> 8));
                stream.WriteByte((Byte)entry.Value.Length);
            }
            else
            {
                stream.WriteByte(0x80);
                stream.WriteByte(0x04);
                stream.WriteByte((Byte)(entry.Value.Length >> 24));
                stream.WriteByte((Byte)(entry.Value.Length >> 16));
                stream.WriteByte((Byte)(entry.Value.Length >> 8));
                stream.WriteByte((Byte)entry.Value.Length);
            }
            stream.Write(entry.Value, 0, entry.Value.Length);
        }

        return stream.ToArray();
    }

    /// <summary>解析 IPTC IIM 数据</summary>
    /// <param name="data">JPEG APP13 或 PNG 中的原始 IPTC 数据</param>
    /// <returns>解析结果；无有效数据集时返回 null</returns>
    public static IptcProfile Parse(ReadOnlySpan<Byte> data)
    {
        var profile = new IptcProfile();
        var position = 0;
        while (position + 5 <= data.Length)
        {
            if (data[position] != 0x1C)
            {
                position++;
                continue;
            }

            var record = data[position + 1];
            var dataset = data[position + 2];
            var length = data[position + 3] << 8 | data[position + 4];
            var header = 5;
            if ((length & 0x8000) != 0)
            {
                var count = length & 0x7FFF;
                if (position + 5 + count > data.Length) break;
                length = 0;
                for (var i = 0; i < count; i++) length = length << 8 | data[position + 5 + i];
                header += count;
            }

            if (length < 0 || position + header + length > data.Length) break;
            profile._entries.Add(new IptcEntry(record, dataset, data.Slice(position + header, length).ToArray()));
            position += header + length;
        }

        return profile._entries.Count > 0 ? profile : null;
    }

    private String GetText(Byte record, Byte dataset)
    {
        var entry = _entries.Find(e => e.Record == record && e.Dataset == dataset);

        return entry.Value == null ? null : entry.Text;
    }
}
