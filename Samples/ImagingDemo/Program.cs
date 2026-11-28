using NewLife.Imaging;
using NewLife.Imaging.Codecs;

// 创建一个 8x4 的 RGBA 图像帧，并逐行写入渐变像素
var frame = ImageFrame.Create(8, 4, PixelFormat.Rgba32);
for (var y = 0; y < frame.Height; y++)
{
    var row = frame.GetRowSpan(y);
    for (var x = 0; x < frame.Width; x++)
    {
        var offset = x * 4;
        row[offset] = (Byte)(x * 32);
        row[offset + 1] = (Byte)(y * 64);
        row[offset + 2] = 128;
        row[offset + 3] = 255;
    }
}

var info = ImageInfo.From(frame);
Console.WriteLine($"ImageInfo: {info}");

// 编码为 PNG 并读回文件头
var png = new PngCodec().Encode(frame);
Console.WriteLine($"PNG: {png.Length} bytes, {ImageCodecs.DetectFormat(png)}");
if (ImageCodecs.TryReadInfo(png, out var fileInfo)) Console.WriteLine($"FileInfo: {fileInfo}");

// 解码 PNG，并演示按行访问
var decoded = ImageCodecs.Decode(png, PixelFormat.Rgba32);
var rowSpan = decoded.GetRowSpan(2);
Console.WriteLine($"Decoded: {decoded.Width}x{decoded.Height}, Row 2 first pixel R={rowSpan[0]}, G={rowSpan[1]}, B={rowSpan[2]}, A={rowSpan[3]}");

// 编码为 JPEG 并解码
var jpeg = new JpegCodec().Encode(frame, 90);
var jpegFrame = ImageCodecs.Decode(jpeg);
Console.WriteLine($"JPEG: {jpeg.Length} bytes, decoded {jpegFrame.Width}x{jpegFrame.Height}");