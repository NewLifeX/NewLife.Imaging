using System.Buffers;

using NewLife.Imaging.Codecs.Ico;

namespace NewLife.Imaging.Codecs;

/// <summary>ICO/CUR 编解码器</summary>
/// <remarks>
/// 解码选择面积最大的条目，支持 PNG 与 DIB 并应用 AND 透明掩码；
/// 编码 ICO 输出 PNG 条目，编码 CUR 输出带 AND 掩码的 32 位 DIB 条目，多尺寸写入器最多 256 个。
/// </remarks>
public sealed partial class IcoCodec : ImageCodec
{
    #region 属性
    /// <summary>编解码器名称</summary>
    public override String Name => "ICO";

    /// <summary>支持的扩展名列表</summary>
    public override IReadOnlyList<String> Extensions { get; } = ["ico", "cur"];

    /// <summary>能力标志</summary>
    public override ImageCodecCapabilities Capabilities => ImageCodecCapabilities.Decode | ImageCodecCapabilities.Encode | ImageCodecCapabilities.Info | ImageCodecCapabilities.DecodeToBuffer | ImageCodecCapabilities.Frames;
    #endregion

    #region 解码
    /// <summary>检查数据是否为 ICO 或 CUR 目录</summary>
    /// <param name="data">待检测的图像数据</param>
    /// <returns>是 ICO/CUR 数据时返回 true</returns>
    public Boolean CanDecode(ReadOnlySpan<Byte> data) =>
        data.Length >= 4 && data[0] == 0 && data[1] == 0 && data[2] is 1 or 2 && data[3] == 0;

    /// <summary>识别实际格式，区分 ICO 与 CUR</summary>
    /// <param name="data">待检测的图像数据</param>
    /// <param name="format">识别出的实际格式</param>
    /// <returns>可识别时返回 true</returns>
    public override Boolean TryDetectFormat(ReadOnlySpan<Byte> data, out String format)
    {
        if (!CanDecode(data))
        {
            format = null;
            return false;
        }

        format = data[2] == 2 ? "CUR" : "ICO";
        return true;
    }

    /// <summary>将 ICO/CUR 数据解码为图像帧</summary>
    /// <param name="data">ICO/CUR 数据</param>
    /// <param name="options">解码选项</param>
    /// <returns>解码得到的图像帧</returns>
    public override ImageFrame Decode(ReadOnlyMemory<Byte> data, ImageDecodeOptions options = null) => ApplyOptions(IcoDecoder.Decode(data), options);

    /// <summary>读取 ICO/CUR 文件头信息</summary>
    /// <param name="data">ICO/CUR 数据</param>
    /// <param name="info">解析得到的文件头信息</param>
    /// <returns>解析成功时返回 true</returns>
    public override Boolean TryReadInfo(ReadOnlySpan<Byte> data, out ImageFileInfo info) => IcoDecoder.TryReadInfo(data, out info);
    #endregion

    #region 编码
    /// <summary>编码 ICO 数据（单尺寸，PNG 载荷）</summary>
    /// <param name="frame">图像帧</param>
    /// <param name="quality">编码质量，PNG 无损格式忽略该参数</param>
    /// <returns>编码结果</returns>
    /// <remarks>使用 PNG 条目，Windows Vista 及以上与主流看图工具均可读取；宽高不能超过 256。</remarks>
    public Byte[] Encode(ImageFrame frame, Int32 quality = 90)
    {
        if (frame == null) throw new ArgumentNullException(nameof(frame));

        using var writer = new CodecBufferWriter(1024);
        Encode(frame, writer);

        return writer.ToArray();
    }

    /// <summary>将图像帧编码写入目标缓冲</summary>
    /// <param name="frame">图像帧</param>
    /// <param name="writer">目标写入器</param>
    /// <param name="options">编码选项</param>
    public override void Encode(ImageFrame frame, IBufferWriter<Byte> writer, ImageEncodeOptions options = null)
    {
        if (frame == null) throw new ArgumentNullException(nameof(frame));
        if (writer == null) throw new ArgumentNullException(nameof(writer));

        var ico = options as IcoEncodeOptions;
        IcoEncoder.Encode(frame, writer, ico?.Cursor == true, ico?.HotspotX ?? 0, ico?.HotspotY ?? 0);
    }

    /// <summary>编码 CUR 光标数据</summary>
    /// <param name="frame">图像帧</param>
    /// <param name="hotspotX">热点 X 坐标</param>
    /// <param name="hotspotY">热点 Y 坐标</param>
    /// <returns>CUR 文件字节数组</returns>
    public Byte[] EncodeCursor(ImageFrame frame, Int32 hotspotX = 0, Int32 hotspotY = 0)
    {
        if (frame == null) throw new ArgumentNullException(nameof(frame));

        using var writer = new CodecBufferWriter(1024);
        EncodeCursor(frame, writer, hotspotX, hotspotY);

        return writer.ToArray();
    }

    /// <summary>编码 CUR 光标数据写入目标缓冲</summary>
    /// <param name="frame">图像帧</param>
    /// <param name="writer">目标写入器</param>
    /// <param name="hotspotX">热点 X 坐标</param>
    /// <param name="hotspotY">热点 Y 坐标</param>
    public void EncodeCursor(ImageFrame frame, IBufferWriter<Byte> writer, Int32 hotspotX = 0, Int32 hotspotY = 0)
    {
        if (frame == null) throw new ArgumentNullException(nameof(frame));
        if (writer == null) throw new ArgumentNullException(nameof(writer));

        IcoEncoder.Encode(frame, writer, true, hotspotX, hotspotY);
    }
    #endregion
}

