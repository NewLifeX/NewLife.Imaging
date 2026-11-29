#if NET10_0_OR_GREATER
using PictureSharp;
using PictureSharp.Formats.Heif;

namespace NewLife.Imaging.Codecs;

/// <summary>PictureSharp HEIF 模块注册辅助</summary>
/// <remarks>PictureSharp 的 <c>Image.Load/SaveAsHeic</c> 通过全局默认配置解析格式；只注册一次，避免重复模块。</remarks>
internal static class PictureSharpHeif
{
    private static readonly Object _lock = new();
    private static Boolean _registered;

    /// <summary>确保 HEIF 格式已加入 PictureSharp 默认配置</summary>
    public static void EnsureRegistered()
    {
        if (_registered) return;

        lock (_lock)
        {
            if (_registered) return;

            ImageConfiguration.Default = ImageConfiguration.Default.ToBuilder()
                .AddFormat(new HeifFormat())
                .Build();
            _registered = true;
        }
    }
}
#endif
