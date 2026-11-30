#if NET10_0_OR_GREATER
using System.IO;

using NewLife.Imaging.Processing;

namespace NewLife.Imaging.Codecs;

/// <summary>JPEG XL 多帧解码</summary>
public sealed partial class JpegXlCodec
{
    #region 多帧解码
    /// <summary>打开 JPEG XL 多帧读取器</summary>
    /// <param name="data">JPEG XL 数据</param>
    /// <param name="options">解码选项</param>
    /// <returns>多帧读取器</returns>
    public IImageFrameReader OpenFrames(ReadOnlyMemory<Byte> data, ImageDecodeOptions options = null) => new JxlFrameReader(data, options);

    /// <summary>从流异步读取多帧并返回内存读取器</summary>
    /// <param name="stream">JPEG XL 流</param>
    /// <param name="options">解码选项</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>多帧读取器</returns>
    public async Task<IImageFrameReader> OpenFramesAsync(Stream stream, ImageDecodeOptions options = null, CancellationToken cancellationToken = default)
    {
        var data = await ImageDecoder.ReadAllAsync(stream, cancellationToken).ConfigureAwait(false);

        return OpenFrames(data, options);
    }
    #endregion

    #region 读取器
    private sealed class JxlFrameReader : IImageFrameReader
    {
        private readonly List<ImageFrame> _frames = [];
        private readonly List<TimeSpan> _durations = [];
        private readonly List<GifDisposalMethod> _disposals = [];
        private Int32 _row;

        public JxlFrameReader(ReadOnlyMemory<Byte> data, ImageDecodeOptions options)
        {
            if (data.IsEmpty) throw new ArgumentException("Image data is empty", nameof(data));

            PeachImage.AnimatedImage animated;
            try
            {
                using var stream = new MemoryStream(data.ToArray(), writable: false);
                animated = PeachImage.AnimatedImage.Load(stream, new PeachImage.DecoderOptions
                {
                    TargetPixelFormat = PeachImage.PixelFormat.Rgba32,
                    MaxPixels = options?.MaxPixels > 0 ? options.MaxPixels : null,
                });
            }
            catch (InvalidDataException)
            {
                throw;
            }
            catch (Exception ex)
            {
                throw new InvalidDataException("Failed to decode JPEG XL frames.", ex);
            }

            var maxFrames = options?.MaxFrames ?? 0;
            foreach (var item in animated.Frames)
            {
                if (maxFrames > 0 && _frames.Count >= maxFrames) break;

                using var image = item.Image;
                var frame = new ImageFrame(image.Width, image.Height, ToPixelFormat(image.PixelFormat));
                image.CopyPixelsTo(frame.GetPixelSpan(), 0);
                _frames.Add(frame);
                _durations.Add(item.Duration);
                _disposals.Add(ToDisposal(item.Disposal));
            }

            if (_frames.Count == 0) throw new InvalidDataException("JPEG XL image has no frames.");

            LoopCount = _frames.Count > 1 ? animated.LoopCount : null;
            Info = new ImageFileInfo(animated.Width, animated.Height, "JXL", _frames.Count);
        }

        public ImageFileInfo Info { get; }

        public Int32 FrameCount => _frames.Count;

        public Int32? LoopCount { get; }

        public ImageFrameInfo GetFrameInfo(Int32 index)
        {
            var frame = GetFrame(index);

            return new ImageFrameInfo(frame.Width, frame.Height, frame.Format, _durations[index], _disposals[index]);
        }

        public ImageFrame DecodeFrame(Int32 index, ImageDecodeOptions options = null)
        {
            var frame = GetFrame(index);
            if (options?.Format != null && options.Format != frame.Format) return ImageProcessor.Convert(frame, options.Format);

            return frame;
        }

        public Int32 ReadRows(Span<Byte> destination, Int32 rowCount)
        {
            if (destination.IsEmpty || rowCount <= 0) return 0;

            var frame = _frames[0];
            if (_row >= frame.Height) return 0;

            var count = Math.Min(rowCount, frame.Height - _row);
            var rowBytes = frame.Width * frame.Format.GetBytesPerPixel();
            if (destination.Length < count * rowBytes) throw new ArgumentException("Destination is too small.", nameof(destination));

            for (var i = 0; i < count; i++)
                frame.GetRowSpan(_row + i).CopyTo(destination.Slice(i * rowBytes, rowBytes));

            _row += count;
            return count;
        }

        public void Dispose() { }

        private ImageFrame GetFrame(Int32 index)
        {
            if (index < 0 || index >= _frames.Count) throw new ArgumentOutOfRangeException(nameof(index), index, "Frame index is out of range");

            return _frames[index];
        }
    }
    #endregion

    #region 辅助
    private static PixelFormat ToPixelFormat(PeachImage.PixelFormat format) => format switch
    {
        PeachImage.PixelFormat.Gray8 => PixelFormat.Gray8,
        PeachImage.PixelFormat.Rgb24 => PixelFormat.Rgb24,
        PeachImage.PixelFormat.Gray16 => PixelFormat.Gray16,
        PeachImage.PixelFormat.Rgb48 => PixelFormat.Rgb48,
        PeachImage.PixelFormat.Rgba64 => PixelFormat.Rgba64,
        PeachImage.PixelFormat.GrayF32 => PixelFormat.GrayFloat32,
        PeachImage.PixelFormat.RgbF32 => PixelFormat.RgbFloat32,
        PeachImage.PixelFormat.RgbaF32 => PixelFormat.RgbaFloat32,
        _ => PixelFormat.Rgba32,
    };

    private static GifDisposalMethod ToDisposal(PeachImage.FrameDisposalMethod disposal) => disposal switch
    {
        PeachImage.FrameDisposalMethod.DoNotDispose => GifDisposalMethod.Keep,
        PeachImage.FrameDisposalMethod.RestoreToBackground => GifDisposalMethod.Background,
        PeachImage.FrameDisposalMethod.RestoreToPrevious => GifDisposalMethod.Previous,
        _ => GifDisposalMethod.Unspecified,
    };
    #endregion
}
#endif
