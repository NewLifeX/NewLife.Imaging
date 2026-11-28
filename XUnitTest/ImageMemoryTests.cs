using System.Buffers;
using System.ComponentModel;
using NewLife.Imaging;
using NewLife.Imaging.Codecs;
using Xunit;

namespace XUnitTest;

/// <summary>像素内存分配、池化、非托管与内存映射单元测试</summary>
public class ImageMemoryTests
{
    [Fact]
    [DisplayName("图像帧只使用缓冲区前段并暴露按行内存视图")]
    public void FrameSlicesLargerBuffer()
    {
        var buffer = new Byte[64];
        var frame = new ImageFrame(2, 2, PixelFormat.Gray8, 4, buffer);

        Assert.Equal(8, frame.Data.Length);
        Assert.Equal(2, frame.GetRowMemory(0).Length);
        Assert.Equal(2, frame.GetRowMemory(1).Length);

        frame.GetRowMemory(1).Span[0] = 0x5A;
        Assert.Equal(0x5A, buffer[4]);
        Assert.Throws<ArgumentOutOfRangeException>(() => frame.GetRowMemory(2));
    }

    [Fact]
    [DisplayName("DecodeOwned_像素由数据包承载_释放即归还")]
    public void DecodeOwnedUsesPacket()
    {
        var source = ImageFrame.Create(12, 9, PixelFormat.Rgba32);
        for (var y = 0; y < 9; y++)
        {
            var row = source.GetRowSpan(y);
            for (var x = 0; x < row.Length; x++) row[x] = (Byte)(x * 11 + y * 5);
        }

        var png = new PngCodec().Encode(source);
        var expected = ImageCodecs.Decode(png, new ImageDecodeOptions { Format = PixelFormat.Rgba32 });

        var lease = ImageCodecs.DecodeOwned(png, new ImageDecodeOptions { Format = PixelFormat.Rgba32 });
        try
        {
            Assert.False(lease.IsDisposed);
            // 输出帧直接落在租约的数据包内存上
            Assert.True(lease.Frame.Data.Equals(lease.Owner.Memory.Slice(0, lease.Frame.Data.Length)));
            Assert.Equal(expected.GetPixelSpan().ToArray(), lease.Frame.GetPixelSpan().ToArray());
        }
        finally
        {
            lease.Dispose();
        }

        Assert.True(lease.IsDisposed);
    }

    [Fact]
    [DisplayName("GIF解码输出缓冲_直接写入调用方缓冲且像素一致")]
    public void GifDecodeUsesOutputBuffer()
    {
        var source = ImageFrame.Create(24, 16, PixelFormat.Rgba32);
        for (var y = 0; y < 16; y++)
        {
            var row = source.GetRowSpan(y);
            for (var x = 0; x < 24; x++)
            {
                row[x * 4] = (Byte)(x * 9);
                row[x * 4 + 1] = (Byte)(y * 15);
                row[x * 4 + 2] = (Byte)((x + y) * 5);
                row[x * 4 + 3] = 255;
            }
        }

        var gif = new GifCodec().Encode(source);
        var expected = new GifCodec().Decode(gif, new ImageDecodeOptions { Format = PixelFormat.Rgba32 });

        var buffer = new Byte[24 * 16 * 4];
        var actual = new GifCodec().Decode(gif, new ImageDecodeOptions { Format = PixelFormat.Rgba32, OutputBuffer = buffer });

        // 帧直接指向调用方缓冲，像素与常规解码完全一致
        Assert.True(actual.Data.Equals(buffer.AsMemory()));
        Assert.Equal(expected.GetPixelSpan().ToArray(), actual.GetPixelSpan().ToArray());

        // 缓冲不足时回退到新分配，结果仍然正确
        var small = new Byte[64];
        var fallback = new GifCodec().Decode(gif, new ImageDecodeOptions { Format = PixelFormat.Rgba32, OutputBuffer = small });
        Assert.False(fallback.Data.Equals(small.AsMemory()));
        Assert.Equal(expected.GetPixelSpan().ToArray(), fallback.GetPixelSpan().ToArray());
    }

    [Fact]
    [DisplayName("解码输出缓冲_长度足够时直接包装调用方缓冲")]
    public void DecodeUsesOutputBuffer()
    {
        var source = ImageFrame.Create(16, 16, PixelFormat.Rgba32);
        for (var y = 0; y < 16; y++)
        {
            var row = source.GetRowSpan(y);
            for (var x = 0; x < row.Length; x++) row[x] = (Byte)(x * 7 + y * 13);
        }

        var png = new PngCodec().Encode(source);
        var expected = new PngCodec().Decode(png, new ImageDecodeOptions { Format = PixelFormat.Rgba32 });

        var buffer = new Byte[16 * 16 * 4];
        var actual = new PngCodec().Decode(png, new ImageDecodeOptions { Format = PixelFormat.Rgba32, OutputBuffer = buffer });

        // 帧直接指向调用方缓冲，且像素与常规解码一致
        Assert.True(actual.Data.Equals(buffer.AsMemory()));
        Assert.Equal(expected.GetPixelSpan().ToArray(), actual.GetPixelSpan().ToArray());

        // 缓冲不足时回退到新分配，结果仍然正确
        var small = new Byte[16];
        var fallback = new PngCodec().Decode(png, new ImageDecodeOptions { Format = PixelFormat.Rgba32, OutputBuffer = small });
        Assert.False(fallback.Data.Equals(small.AsMemory()));
        Assert.Equal(expected.GetPixelSpan().ToArray(), fallback.GetPixelSpan().ToArray());
    }

    [Fact]
    [DisplayName("包装带偏移的内存块时从偏移处开始")]
    public void FrameWrapsOffsetMemory()
    {
        var buffer = new Byte[32];
        var frame = new ImageFrame(2, 2, PixelFormat.Rgba32, 8, new Memory<Byte>(buffer, 8, 16));

        Assert.Equal(16, frame.Data.Length);

        frame.Data.Span[0] = 0xAB;
        Assert.Equal(0xAB, buffer[8]);
        Assert.Equal(0, buffer[0]);
    }

    [Fact]
    [DisplayName("池化帧租约释放后归还数组池并拒绝继续访问")]
    public void PooledLeaseReturnsBuffer()
    {
        var pool = new TrackingPool();
        var lease = ImageMemory.RentFrame(4, 4, PixelFormat.Rgba32, 0, pool);

        Assert.Equal(64, lease.Frame.Data.Length);
        lease.Frame.Data.Span[3] = 0x7F;
        Assert.Equal(0x7F, lease.Frame.Data.Span[3]);
        Assert.Equal(1, pool.RentCount);
        Assert.False(lease.IsDisposed);

        lease.Dispose();

        Assert.True(lease.IsDisposed);
        Assert.True(pool.Returned);
        Assert.Throws<ObjectDisposedException>(() => { var _ = lease.Frame.Data.Span.Length; });
    }

    [Fact]
    [DisplayName("托管内存所有者释放后拒绝访问")]
    public void ManagedOwnerRejectsAccessAfterDispose()
    {
        var owner = ImageMemory.AllocateManaged(16);
        var frame = new ImageFrame(4, 4, PixelFormat.Gray8, 0, owner.Memory);
        frame.Data.Span[0] = 9;
        Assert.Equal(9, frame.Data.Span[0]);

        owner.Dispose();

        Assert.Throws<ObjectDisposedException>(() => { var _ = owner.Memory.Span.Length; });
    }

    [Fact]
    [DisplayName("非托管内存按指定对齐分配并可读写")]
    public void NativeMemoryIsAlignedAndUsable()
    {
        var owner = ImageMemory.AllocateNative(1024, 64);
        var frame = new ImageFrame(16, 16, PixelFormat.Rgba32, 0, owner.Memory);

        Assert.Equal(64, owner.Alignment);
        Assert.Equal(1024, owner.Length);
        Assert.Equal(0, owner.Pointer.ToInt64() % 64);
        Assert.Equal(1024, frame.Data.Length);

        frame.Data.Span[0] = 0x12;
        frame.Data.Span[1023] = 0x34;
        Assert.Equal(0x12, frame.Data.Span[0]);
        Assert.Equal(0x34, frame.Data.Span[1023]);
    }

    [Fact]
    [DisplayName("非托管内存释放后可安全重复释放")]
    public void NativeMemoryDisposeIsIdempotent()
    {
        var owner = ImageMemory.AllocateNative(64);
        owner.Dispose();
        owner.Dispose();

        Assert.True(owner.IsDisposed);
        Assert.Throws<ObjectDisposedException>(() => { var _ = owner.Memory.Span.Length; });
    }

    [Fact]
    [DisplayName("内存映射文件写入后可重新映射读取")]
    public void MappedFileRoundTrip()
    {
        var path = TempPath();
        try
        {
            using (var map = ImageMemory.CreateFile(path, MappedFileMemory.ViewAlignment * 2))
            {
                Assert.True(map.IsWritable);
                Assert.Equal(MappedFileMemory.ViewAlignment * 2, map.Capacity);

                using var view = map.GetView(0, 16);
                var frame = new ImageFrame(2, 2, PixelFormat.Rgba32, 0, view.Memory);
                frame.Data.Span[0] = 0x11;
                frame.Data.Span[15] = 0x22;
            }

            using (var map = ImageMemory.OpenFile(path))
            {
                Assert.False(map.IsWritable);

                using var view = map.GetView(0, 16);
                Assert.Equal(0x11, view.Memory.Span[0]);
                Assert.Equal(0x22, view.Memory.Span[15]);
            }
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    [DisplayName("映射视图偏移按 64KB 对齐且不得越界")]
    public void MappedViewValidatesOffsetAndLength()
    {
        var path = TempPath();
        try
        {
            using var map = ImageMemory.CreateFile(path, MappedFileMemory.ViewAlignment * 2);

            Assert.Throws<ArgumentOutOfRangeException>(() => map.GetView(1024, 16));
            Assert.Throws<ArgumentOutOfRangeException>(() => map.GetView(0, 0));
            Assert.Throws<ArgumentOutOfRangeException>(() => map.GetView(0, MappedFileMemory.ViewAlignment * 2 + 1));

            using var second = map.GetView(MappedFileMemory.ViewAlignment, 16);
            second.Memory.Span[0] = 0x5A;
            Assert.Equal(0x5A, second.Memory.Span[0]);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    [DisplayName("关闭映射后文件可以删除")]
    public void MappedFileReleasesFileHandle()
    {
        var path = TempPath();
        var map = ImageMemory.CreateFile(path, MappedFileMemory.ViewAlignment);
        var view = map.GetView(0, 16);
        view.Memory.Span[0] = 1;

        view.Dispose();
        map.Dispose();

        File.Delete(path);
        Assert.False(File.Exists(path));
    }

    [Fact]
    [DisplayName("共享内存映射可跨句柄读写")]
    public void SharedMemoryWorks()
    {
        // 命名映射目前仅 Windows 全面支持，其他平台跳过
        if (!OperatingSystem.IsWindows()) return;

        var name = "nlimaging-" + Guid.NewGuid().ToString("N");

        using var writer = ImageMemory.CreateShared(name, 4096);
        using var reader = ImageMemory.OpenShared(name, 4096);
        using var view = writer.GetView(0, 16);

        view.Memory.Span[4] = 0x66;
        using var readerView = reader.GetView(0, 16);
        Assert.Equal(0x66, readerView.Memory.Span[4]);
    }

    private static String TempPath() => Path.Combine(Path.GetTempPath(), "nlimaging-" + Guid.NewGuid().ToString("N") + ".raw");

    /// <summary>记录租用与归还次数的数组池</summary>
    private sealed class TrackingPool : ArrayPool<Byte>
    {
        public Int32 RentCount;
        public Boolean Returned;

        public override Byte[] Rent(Int32 minimumLength)
        {
            RentCount++;
            return new Byte[minimumLength];
        }

        public override void Return(Byte[] array, Boolean clearArray = false) => Returned = true;
    }
}
