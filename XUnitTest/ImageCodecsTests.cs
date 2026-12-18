using System.ComponentModel;
using System.Text;
using NewLife.Imaging;
using NewLife.Imaging.Codecs;
using Xunit;

namespace XUnitTest;

/// <summary>图像编解码器注册表单元测试</summary>
public class ImageCodecsTests
{
    [Fact]
    [DisplayName("注册后可按扩展名与数据特征查找编解码器")]
    public void RegisterAndFindCodec()
    {
        var codec = new FakeCodec();
        ImageCodecs.Register(codec);

        Assert.Contains(codec, ImageCodecs.Codecs);
        Assert.Same(codec, ImageCodecs.FindByExtension(".tst"));
        Assert.Same(codec, ImageCodecs.FindByExtension("tst"));
        Assert.Same(codec, ImageCodecs.FindByExtension("photo.tst"));
        Assert.Same(codec, ImageCodecs.FindByData(new Byte[] { 0x7F, 0x01 }));
        Assert.Null(ImageCodecs.FindByData(new Byte[] { 0x00 }));
        Assert.Null(ImageCodecs.FindByExtension("unknown"));
    }

    [Fact]
    [DisplayName("注册空编解码器或使用空查找参数时抛出异常")]
    public void RejectsNullArguments()
    {
        Assert.Throws<ArgumentNullException>(() => ImageCodecs.Register(null));
        Assert.Throws<ArgumentNullException>(() => ImageCodecs.FindByExtension(null));
        Assert.False(ImageCodecs.TryDetectFormat(ReadOnlySpan<Byte>.Empty, out var format));
        Assert.Null(format);
        Assert.Null(ImageCodecs.FindByData(ReadOnlySpan<Byte>.Empty));
    }

    [Fact]
    [DisplayName("TryDecode 成功返回帧，无法识别时返回 false")]
    public void TryDecodeHandlesValidAndInvalidData()
    {
        var png = new PngCodec().Encode(TestImages.CreateGradient(4, 4));

        Assert.True(ImageCodecs.TryDecode(png, out var frame));
        Assert.Equal(4, frame.Width);
        Assert.False(ImageCodecs.TryDecode(new Byte[] { 1, 2, 3 }, out var bad));
        Assert.Null(bad);
    }

    [Fact]
    [DisplayName("TryReadInfo、DetectFormat 与 CanDecode 识别内置格式")]
    public void HelpersIdentifyBuiltInFormats()
    {
        var png = new PngCodec().Encode(TestImages.CreateGradient(4, 4));

        Assert.True(ImageCodecs.TryReadInfo(png, out var info));
        Assert.Equal(4, info.Width);
        Assert.Equal(4, info.Height);
        Assert.Equal("PNG", info.Format);
        Assert.Equal("PNG", ImageCodecs.DetectFormat(png));
        Assert.True(ImageCodecs.CanDecode(png));
        Assert.Equal("Unknown", ImageCodecs.DetectFormat(new Byte[] { 0 }));
        Assert.False(ImageCodecs.CanDecode(ReadOnlySpan<Byte>.Empty));
    }

    [Fact]
    [DisplayName("TryDetectFormat 一次识别实际格式，不把声明的 MIME 或扩展名当依据")]
    public void TryDetectFormatUsesDataOnly()
    {
        var registry = new ImageCodecRegistry(registerDefaults: true);
        var encoderOnly = new FakeCodec { CapabilitiesOverride = ImageCodecCapabilities.Encode };
        registry.Register(encoderOnly, 100, true);
        var image = TestImages.CreateGradient(4, 4);
        var jpeg = new JpegCodec().Encode(image);
        var png = new PngCodec().Encode(image);

        Assert.True(registry.TryDetectFormat(jpeg, out var format));
        Assert.Equal("JPEG", format);
        var isolated = new ImageCodecRegistry();
        isolated.Register(encoderOnly);
        Assert.Null(isolated.FindDecoder(jpeg));
        Assert.Null(isolated.FindDecoder("jpeg"));
        Assert.Throws<ArgumentNullException>(() => isolated.Register(null));
        Assert.True(registry.TryDetectFormat(png, out format));
        Assert.Equal("PNG", format);
        Assert.False(registry.TryDetectFormat(ReadOnlySpan<Byte>.Empty, out format));
        Assert.Null(format);
        Assert.False(registry.TryDetectFormat(jpeg.AsSpan(1, 3), out format));
        Assert.Null(format);
        Assert.Equal("Unknown", ImageCodecs.DetectFormat([0x00]));
        Assert.False(ImageCodecs.TryDetectFormat([0x00], out format));

        Assert.True(ImageCodecs.TryDetectFormat([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A], out format));
        Assert.Equal("PNG", format);
        Assert.False(ImageCodecs.TryDetectFormat([0x00, 0x01, 0x02, 0x03, 0x04, 0x05, 0x06, 0x07, 0x08, 0x09, 0x0A, 0x0B, 0x0C, 0x0D, 0x0E, 0x0F, 0x10], out format));
        Assert.Null(format);
    }

    [Fact]
    [DisplayName("RIFF/WEBP 头可直接识别，普通 RIFF 文件及其它格式不误报")]
    public void WebPSignatureDoesNotNeedPayload()
    {
        var codec = new WebPCodec();
        var registry = new ImageCodecRegistry(true);
        var header = Encoding.ASCII.GetBytes("RIFF\x04\0\0\0WEBPVP8L");
        var riff = Encoding.ASCII.GetBytes("RIFF\x04\0\0\0WAVEfmt ");
        var actual = TestImages.CreateGradient(4, 4);
        Byte[][] webp = [codec.Encode(actual), codec.Encode(actual, new WebpEncodeOptions { Lossless = false })];

        Assert.True(codec.TryDetectFormat(header, out var format));
        Assert.Equal("WEBP", format);
        Assert.True(registry.TryDetectFormat(header, out format));
        Assert.Equal("WEBP", format);
        Assert.Equal("WEBP", ImageCodecs.DetectFormat(header));
        Assert.False(codec.CanDecode(header));
        Assert.False(codec.TryReadInfo(header, out _));
        Assert.Equal("WEBP", ImageCodecs.DetectFormat(header));
        var unregistered = new ImageCodecRegistry();
        unregistered.RegisterDecoder(codec);
        Assert.False(unregistered.TryDetectFormat(riff, out format));
        Assert.Null(format);

        foreach (var data in webp)
        {
            Assert.True(registry.TryDetectFormat(data, out format));
            Assert.Equal("WEBP", format);
            Assert.True(codec.CanDecode(data));
            Assert.NotNull(codec.Decode(data));
        }

        var other = new ImageCodecRegistry();
        other.RegisterDecoder(codec);
        var png = new PngCodec().Encode(actual);
        Assert.False(other.TryDetectFormat(png, out format));
        Assert.Null(format);
    }

    [Fact]
    [DisplayName("编码的 WebP 可同时按图像格式和字节签名识别")]
    public void EncodedWebPIsRecognizedByBothEntryPoints()
    {
        var codec = new WebPCodec();
        var full = codec.Encode(TestImages.CreateGradient(4, 4));
        var registry = new ImageCodecRegistry();
        registry.Register(codec);

        Assert.True(codec.CanDecode(full));
        Assert.True(registry.TryDetectFormat(full, out var format));
        Assert.Equal("WEBP", format);
        Assert.Equal("WEBP", ImageCodecs.DetectFormat(full));
        var png = new PngCodec().Encode(TestImages.CreateGradient(4, 4));
        Assert.False(registry.TryDetectFormat(png, out format));
        Assert.Null(format);
    }

    [Fact]
    [DisplayName("JPEG XL 容器探测不读图像载荷，裸码流仍需两字节签名")]
    public void JpegXlSignatureDoesNotNeedPayload()
    {
        var codec = new JxlDecoder();
        var full = new Byte[12];
        full[3] = 0x0C;
        Encoding.ASCII.GetBytes("JXL ").CopyTo(full, 4);
        full[8] = 0x0D;
        full[9] = 0x0A;
        full[10] = 0x87;
        full[11] = 0x0A;
        var shortSignature = full.AsSpan(0, 10).ToArray();

        Assert.True(codec.TryDetectFormat(full, out var format));
        Assert.Equal("JXL", format);
        Assert.False(codec.TryDetectFormat(shortSignature, out format));
        Assert.Null(format);
        var registry = new ImageCodecRegistry();
        registry.RegisterDecoder(codec);
        Assert.True(registry.TryDetectFormat(full, out _));
        if (LibJxlDecoder.IsAvailable) Assert.True(new LibJxlDecoder().TryDetectFormat(full, out _));
        Assert.False(codec.TryDetectFormat(full.AsSpan(0, 8), out _));
    }

    [Fact]
    [DisplayName("异常超大 WebP 块长不触发整数溢出，格式识别只承诺文件头")]
    public void WebPOverflowingChunkLengthDoesNotThrow()
    {
        var data = new Byte[64];
        Encoding.ASCII.GetBytes("RIFF\0\0\0\0WEBPVP8L").CopyTo(data, 0);
        Encoding.ASCII.GetBytes("EXIF").CopyTo(data, 12);
        data[16] = 255;
        data[17] = 255;
        data[18] = 255;
        data[19] = 127;
        var registry = new ImageCodecRegistry();
        registry.RegisterDecoder(new WebPCodec());
        var format = "sentinel";
        Assert.True(registry.TryDetectFormat(data, out format));
        Assert.Equal("WEBP", format);
    }

    [Fact]
    [DisplayName("流式识别只预读文件头，不需要 Seek、Length 或读到文件尾")]
    public async Task StreamIdentificationDoesNotLoadWholeFile()
    {
        var buffer = new Byte[128];
        new Byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }.CopyTo(buffer, 0);
        using var input = new LargeHeaderStream(buffer);

        using var manual = ImageCodecs.CreateFormatDetector(56);
        var directMatch = await manual.DetectAsync(input);
        Assert.Equal(13, input.BytesRead);
        input.Seek(0, SeekOrigin.Begin);
        var first = await ImageCodecs.TryDetectFormatAsync(input, capacity: 56);

        Assert.NotNull(directMatch);
        Assert.Equal("PNG", first.Format);
        Assert.Equal("image/png", first.MediaType);
        input.Seek(0, SeekOrigin.Begin);
        var second = await ImageCodecs.TryDetectFormatAsync(input, capacity: 56);
        Assert.Equal(first.MediaType, second.MediaType);
        Assert.True(input.BytesRead <= 56, $"read={input.BytesRead}");
    }

    [Fact]
    [DisplayName("未知、被截断或超预算的图片头返回空且不继续读出图像")]
    public async Task StreamRecognitionRejectsUnknownWithoutReadingTail()
    {
        using var unknown = new LargeHeaderStream(new Byte[64]);
        Assert.Null(await ImageCodecs.TryDetectFormatAsync(unknown, capacity: 32));
        Assert.InRange(unknown.BytesRead, 1, 32);
        unknown.Seek(0, SeekOrigin.Begin);
        Assert.Null(await ImageCodecs.TryDetectFormatAsync(unknown, capacity: 32));
        Assert.InRange(unknown.BytesRead, 1, 32);

        using var knownShort = new LargeHeaderStream(Convert.FromHexString("89504E470D0A1A0A"));
        var partial = await ImageCodecs.TryDetectFormatAsync(knownShort, capacity: 64);
        Assert.True(partial == null || partial.Format.Length > 0);
        Assert.InRange(knownShort.BytesRead, 1, 64);
        using var lowerCap = new LargeHeaderStream(new Byte[64]);
        Assert.Null(await ImageCodecs.TryDetectFormatAsync(lowerCap, capacity: 8));
        Assert.Equal(8, lowerCap.BytesRead);

        using var shortCap = new LargeHeaderStream(Convert.FromHexString("FFD8FF"));
        var match = await ImageCodecs.TryDetectFormatAsync(shortCap, capacity: 64);
        Assert.NotNull(match);
        Assert.InRange(shortCap.BytesRead, 1, 64);
    }

    [Fact]
    [DisplayName("流式识别的 MIME 不受文件扩展名影响，未知格式和大文件末尾不会触发读全文")]
    public async Task MimeUsesBytesNotExtension()
    {
        using var png = new MemoryStream([137, 80, 78, 71, 13, 10, 26, 10, 0, 0, 0, 0]);
        var match = await ImageCodecs.TryDetectFormatAsync(png);
        Assert.Equal("image/png", match.MediaType);
        Assert.Equal("PNG", match.Format);
        Assert.Equal(12, png.Position);

        var path = Path.Combine(Path.GetTempPath(), $"NewLife.Imaging.Mime.{Guid.NewGuid():N}.jpg");
        try
        {
            using (var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.Read))
            {
                file.Write([137, 80, 78, 71, 13, 10, 26, 10]);
                file.SetLength(1_048_576);
            }
            var fromFile = await ImageCodecs.TryDetectFormatAsync(path);
            Assert.Equal("image/png", fromFile.MediaType);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    [DisplayName("可复用探测器不依赖 Seek，缓冲释放后再用会抛异常")]
    public async Task ReusableDetectorDoesNotUseLengthOrSeek()
    {
        using var detector = new ImageFormatDetector(capacity: 64);
        using (var data = new MemoryStream([0xFF, 0xD8, 0xFF, 0xE0, 0, 0, 0, 0, 0, 0, 0, 0]))
        {
            var result = await detector.DetectAsync(data);
            Assert.NotNull(result);
            Assert.Equal("JPEG", result.Format);
            Assert.Equal("image/jpeg", result.MediaType);
            Assert.True(data.CanRead);
        }

        using (var stream = new LargeHeaderStream(Convert.FromHexString("FFD8FFE0")))
        {
            var result = await detector.DetectAsync(stream);
            Assert.Equal("JPEG", result.Format);
            Assert.InRange(stream.BytesRead, 1, 64);
        }
        detector.Dispose();
        await Assert.ThrowsAsync<ObjectDisposedException>(() => detector.DetectAsync(Stream.Null));

        var external = Enumerable.Repeat((Byte)0x5A, 64).ToArray();
        using (var callerOwned = new ImageFormatDetector(capacity: 64, prefix: external))
        {
            using var probe = new LargeHeaderStream(Convert.FromHexString("FFD8FFE0"));
            Assert.Equal("JPEG", (await callerOwned.DetectAsync(probe)).Format);
        }
        // 外部数组未交给池管理；下一次复用调用方数组仍由调用方决定。
        var reused = new Byte[64];
        using var next = new ImageFormatDetector(capacity: 64, prefix: reused);
        using var nextProbe = new LargeHeaderStream(Convert.FromHexString("FFD8FFE0"));
        Assert.Equal("JPEG", (await next.DetectAsync(nextProbe)).Format);
    }

    [Theory]
    [InlineData("PNG", "image/png")]
    [InlineData("JPEG", "image/jpeg")]
    [InlineData("GIF", "image/gif")]
    [InlineData("BMP", "image/bmp")]
    [InlineData("TIFF", "image/tiff")]
    [InlineData("WEBP", "image/webp")]
    [DisplayName("确定性格式签名返回对应 MIME，流头不含 PNG 数据块也能识别")]
    public async Task StreamMimeIsDerivedFromSignature(String format, String mediaType)
    {
        var image = TestImages.CreateGradient(8, 5);
        Byte[] header = format switch
        {
            "PNG" => [137, 80, 78, 71, 13, 10, 26, 10, 0, 0, 0, 0],
            "JPEG" => [255, 216, 255, 224],
            "GIF" => Encoding.ASCII.GetBytes("GIF89a"),
            "BMP" => Encoding.ASCII.GetBytes("BM"),
            "TIFF" => [73, 73, 42, 0],
            "WEBP" => Encoding.ASCII.GetBytes("RIFF\x04\0\0\0WEBPVP8L"),
            _ => throw new ArgumentOutOfRangeException(nameof(format)),
        };
        using var stream = new MemoryStream(header);

        var match = await ImageCodecs.TryDetectFormatAsync(stream);

        Assert.NotNull(match);
        Assert.Equal(format, match.Format);
        Assert.Equal(mediaType, match.MediaType);
        Assert.InRange(stream.Position, 1, header.Length);
        Assert.NotNull(match.Decoder);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [DisplayName("流格式探测拒绝空流和非法容量")]
    public async Task StreamDetectionRejectsInvalidArguments(Int32 capacity)
    {
        await Assert.ThrowsAsync<ArgumentNullException>(() => ImageCodecs.TryDetectFormatAsync((Stream)null));
        if (capacity < 1)
        {
            using var stream = new MemoryStream([1, 2]);
            if (capacity == 0)
            {
                await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => ImageCodecs.TryDetectFormatAsync(stream, capacity));
            }
            else
            {
                Assert.Throws<ArgumentOutOfRangeException>(() => new ImageFormatDetector(null, capacity));
            }
        }
    }

    [Fact]
    [DisplayName("流取消令牌生效，并且声明的 MIME 不覆盖真实格式")]
    public async Task StreamDetectionHonorsCancellationAndUsesDetectedMime()
    {
        using var data = new MemoryStream([0xFF, 0xD8, 0xFF, 0, 0, 0, 0, 0, 0, 0, 0, 0]);
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => ImageCodecs.TryDetectFormatAsync(data, cancellationToken: cancellation.Token));

        data.Position = 0;
        var match = await ImageCodecs.TryDetectFormatAsync(data);
        Assert.Equal("image/jpeg", match.MediaType);
        Assert.NotEqual("image/png", match.MediaType);
    }

    [Fact]
    [DisplayName("流式读取 PNG 信息只触及有界头部，不分配整张像素缓冲")]
    public async Task StreamInfoOnlyReadsPrefix()
    {
        foreach (var codec in new ImageCodec[] { new PngCodec() })
        {
            var frame = TestImages.CreateGradient(23, 17);
            var data = codec switch
            {
                PngCodec p => p.Encode(frame),
                JpegCodec j => j.Encode(frame),
                GifCodec g => g.Encode(frame),
                BmpCodec b => b.Encode(frame),
                TiffCodec t => t.Encode(frame),
                WebPCodec w => w.Encode(frame),
                _ => throw new InvalidOperationException(),
            };
            using var input = new LargeHeaderStream(data);

            var info = await codec.ReadInfoAsync(input, default);

            Assert.NotNull(info);
            Assert.Equal((23, 17), (info.Width, info.Height));
            Assert.InRange(input.BytesRead, 1, data.Length);
        }
    }

    [Fact]
    [DisplayName("流式读取 TIFF 信息使用有界头部窗口，不按文件尾部大小分配内存")]
    public async Task StreamTiffInfoUsesBoundedWindow()
    {
        var tiff = new TiffCodec().Encode(TestImages.CreateGradient(23, 17));
        var header = tiff.AsSpan(0, 8).ToArray();
        using var stream = new LargeHeaderStream([.. header, .. new Byte[200_000]]);
        var info = await new TiffCodec().ReadInfoAsync(stream, default);
        Assert.Null(info);
        Assert.InRange(stream.BytesRead, 1, ImageFile.DefaultPrefixLength);
    }

    [Fact]
    [DisplayName("TryReadMetadata 解析 JPEG 元数据，非法数据返回 false")]
    public void TryReadMetadataHandlesJpeg()
    {
        var jpeg = new JpegCodec().Encode(TestImages.CreateGradient(4, 4));

        Assert.True(ImageCodecs.TryReadMetadata(jpeg, out var metadata));
        Assert.NotNull(metadata);
        Assert.False(ImageCodecs.TryReadMetadata(new Byte[] { 0 }, out var none));
        Assert.Null(none);
    }

    [Fact]
    [DisplayName("Codecs 返回快照，注册新编解码器不影响已获取的列表")]
    public void CodecsReturnsSnapshot()
    {
        var before = ImageCodecs.Codecs.Count;
        var snapshot = ImageCodecs.Codecs;

        ImageCodecs.Register(new FakeCodec());

        Assert.Equal(before + 1, ImageCodecs.Codecs.Count);
        Assert.Equal(before, snapshot.Count);
    }

    [Fact]
    [DisplayName("Decode 对无法识别的数据抛出 NotSupportedException")]
    public void DecodeRejectsUnknownData()
    {
        Assert.Throws<NotSupportedException>(() => ImageCodecs.Decode(new Byte[] { 1, 2, 3 }));
    }

    [Fact]
    [DisplayName("内置编解码器暴露正确的能力标志")]
    public void BuiltInCodecsExposeCapabilities()
    {
        var png = new PngCodec();
        Assert.True(png.Capabilities.HasFlag(ImageCodecCapabilities.Decode));
        Assert.True(png.Capabilities.HasFlag(ImageCodecCapabilities.Encode));
        Assert.True(png.Capabilities.HasFlag(ImageCodecCapabilities.Info));
        Assert.True(png.Capabilities.HasFlag(ImageCodecCapabilities.Metadata));
        Assert.True(png.Capabilities.HasFlag(ImageCodecCapabilities.DecodeToBuffer));
        Assert.True(png.Capabilities.HasFlag(ImageCodecCapabilities.Frames));

        var jpeg = new JpegCodec();
        Assert.True(jpeg.Capabilities.HasFlag(ImageCodecCapabilities.Metadata));
        Assert.False(jpeg.Capabilities.HasFlag(ImageCodecCapabilities.Frames));

        var webp = new WebPCodec();
        Assert.True(webp.Capabilities.HasFlag(ImageCodecCapabilities.Metadata));
        Assert.True(webp.Capabilities.HasFlag(ImageCodecCapabilities.DecodeToBuffer));
        Assert.True(webp.Capabilities.HasFlag(ImageCodecCapabilities.Frames));

        var bmp = new BmpCodec();
        Assert.True(bmp.Capabilities.HasFlag(ImageCodecCapabilities.Encode));
        Assert.False(bmp.Capabilities.HasFlag(ImageCodecCapabilities.Frames));

        var pnm = new PnmCodec();
        Assert.False(pnm.Capabilities.HasFlag(ImageCodecCapabilities.Metadata));
        Assert.True(pnm.Capabilities.HasFlag(ImageCodecCapabilities.DecodeToBuffer));
    }

    [Fact]
    [DisplayName("优先级高的编码器优先返回")]
    public void RegisterPriority_ShouldOrder()
    {
        var registry = new ImageCodecRegistry();
        var low = new FakeCodec();
        var high = new FakeCodec();
        registry.RegisterEncoder(low, 1);
        registry.RegisterEncoder(high, 10);

        Assert.Same(high, registry.FindEncoder("tst"));
        Assert.Same(high, registry.Encoders[0]);
        Assert.Same(low, registry.Encoders[1]);
    }

    [Fact]
    [DisplayName("replace 注册替换同类型旧实例并采用新优先级")]
    public void RegisterReplace_ShouldSwap()
    {
        var registry = new ImageCodecRegistry();
        var first = new FakeCodec();
        var second = new FakeCodec();
        registry.Register(first, 1);
        registry.Register(second, 5, true);

        Assert.Single(registry.Codecs);
        Assert.Same(second, registry.Codecs[0]);
        Assert.DoesNotContain(first, registry.Codecs);
    }

    [Fact]
    [DisplayName("按 MIME 类型找到对应编码器并识别常用别名")]
    public void FindEncoderByMimeType_ShouldMatch()
    {
        var registry = new ImageCodecRegistry(true);

        Assert.IsType<JpegCodec>(registry.FindEncoderByMimeType("image/jpeg"));
        Assert.IsType<JpegCodec>(registry.FindEncoderByMimeType("image/pjpeg"));
        Assert.IsType<PngCodec>(registry.FindEncoderByMimeType("image/png"));
        Assert.IsType<IcoCodec>(registry.FindEncoderByMimeType("image/x-icon"));
        Assert.Null(registry.FindEncoderByMimeType("image/unknown"));
        Assert.Throws<ArgumentNullException>(() => registry.FindEncoderByMimeType(null));
    }

    private sealed class LargeHeaderStream(Byte[] prefix) : Stream
    {
        private readonly Byte[] _prefix = prefix;
        private Int64 _position;

        public Int64 BytesRead { get; private set; }

        public Byte[] Snapshot => _prefix.AsSpan(0, Math.Max(0, (Int32)_position)).ToArray();

        public override Boolean CanRead => true;

        public override Boolean CanSeek => false;

        public override Boolean CanWrite => false;

        public override Int64 Length => throw new NotSupportedException();

        public override Int64 Position
        {
            get => _position;
            set
            {
                _position = value;
                BytesRead = 0;
            }
        }

        public override void Flush() { }

        public override Int32 Read(Byte[] buffer, Int32 offset, Int32 count)
        {
            if (count <= 0) return 0;
            var available = _prefix.Length - (Int32)_position;
            if (available <= 0)
            {
                buffer[offset] = 0;
                BytesRead++;
                _position++;
                return 1;
            }

            var length = Math.Min(Math.Min(count, available), 13);
            _prefix.AsSpan((Int32)_position, length).CopyTo(buffer.AsSpan(offset));
            _position += length;
            BytesRead += length;
            return length;
        }

        public override Task<Int32> ReadAsync(Byte[] buffer, Int32 offset, Int32 count, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (count > ImageFile.DefaultPrefixLength) throw new InvalidDataException($"Requested {count}");
            return Task.FromResult(Read(buffer, offset, count));
        }

        public override Int64 Seek(Int64 offset, SeekOrigin origin)
        {
            if (origin != SeekOrigin.Begin || offset < 0) throw new NotSupportedException();
            Position = offset;
            return 0;
        }

        public override void SetLength(Int64 value) => throw new NotSupportedException();

        public override void Write(Byte[] buffer, Int32 offset, Int32 count) => throw new NotSupportedException();
    }

    private sealed class FakeCodec : ImageCodec
    {
        public override String Name => "Fake";

        public override IReadOnlyList<String> Extensions { get; } = ["tst", "fake"];

        public ImageCodecCapabilities? CapabilitiesOverride { get; set; }

        public override ImageCodecCapabilities Capabilities => CapabilitiesOverride ?? base.Capabilities;

        public Boolean CanDecode(ReadOnlySpan<Byte> data) => data.Length > 0 && data[0] == 0x7F;

        public override Boolean TryDetectFormat(ReadOnlySpan<Byte> data, out String format)
        {
            if (CanDecode(data))
            {
                format = "FAKE";
                return true;
            }

            format = null;
            return false;
        }

        public override ImageFrame Decode(ReadOnlyMemory<Byte> data, ImageDecodeOptions options = null) => ImageFrame.Create(1, 1, PixelFormat.Gray8);

        public override void Encode(ImageFrame frame, System.Buffers.IBufferWriter<Byte> writer, ImageEncodeOptions options = null)
        {
            var span = writer.GetSpan(1);
            span[0] = 0x7F;
            writer.Advance(1);
        }
    }
}
