using NewLife.Imaging;
using NewLife.Imaging.Codecs;

// AOT 冒烟：创建图像帧，编码为 PNG/JPEG，再解码回来
var frame = ImageFrame.Create(8, 8, PixelFormat.Rgba32);
for (var y = 0; y < frame.Height; y++)
{
    var row = frame.GetRowSpan(y);
    for (var x = 0; x < frame.Width; x++)
    {
        var offset = x * 4;
        row[offset] = (Byte)(x * 32);
        row[offset + 1] = (Byte)(y * 32);
        row[offset + 2] = 128;
        row[offset + 3] = 255;
    }
}

var png = new PngCodec().Encode(frame);
var pngFrame = ImageCodecs.Decode(png);
var jpeg = new JpegCodec().Encode(frame, 90);
var jpegFrame = ImageCodecs.Decode(jpeg);

// 内存来源冒烟：池化租约与非托管内存
var pooledOk = false;
using (var lease = ImageMemory.RentFrame(4, 4, PixelFormat.Rgba32))
{
    lease.Frame.Data.Span[0] = 1;
    pooledOk = lease.Frame.Data.Span[0] == 1 && lease.Frame.Data.Length == 64;
}

using var native = ImageMemory.AllocateNative(64);
var nativeFrame = new ImageFrame(4, 4, PixelFormat.Rgba32, 0, native.Memory);
nativeFrame.Data.Span[63] = 2;
var nativeOk = nativeFrame.Data.Span[63] == 2 && nativeFrame.Data.Length == 64;

Console.WriteLine($"PNG={png.Length} bytes {pngFrame.Width}x{pngFrame.Height} {pngFrame.Format}");
Console.WriteLine($"JPEG={jpeg.Length} bytes {jpegFrame.Width}x{jpegFrame.Height} {jpegFrame.Format}");
Console.WriteLine($"Info={ImageCodecs.TryReadInfo(png, out var info)} {info}");
Console.WriteLine($"Memory: pooled={pooledOk}, native={nativeOk}");

return pngFrame.Width == 8 && pngFrame.Height == 8 &&
    jpegFrame.Width == 8 && jpegFrame.Height == 8 &&
    ImageCodecs.TryReadInfo(jpeg, out var jpegInfo) && jpegInfo.Width == 8 &&
    pooledOk && nativeOk ? 0 : 1;