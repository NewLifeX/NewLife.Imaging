using System.Buffers.Binary;
using System.ComponentModel;
using System.Text;
using NewLife.Imaging;
using NewLife.Imaging.Codecs;
using NewLife.Imaging.Codecs.Png;
using SixLabors.ImageSharp.PixelFormats;
using Xunit;

namespace XUnitTest;

/// <summary>EXIF/IPTC 标签模型单元测试</summary>
public class MetadataProfileTests
{
    [Fact]
    [DisplayName("EXIF 解析常用相机、曝光、时间与方向标签")]
    public void ExifProfileReadsCommonTags()
    {
        var metadata = new ImageMetadata { Exif = CreateExif() };

        var exif = metadata.ExifProfile;
        Assert.NotNull(exif);
        Assert.Equal("Canon", exif.Make);
        Assert.Equal(6, exif.Orientation);
        Assert.Equal(0.01, exif.ExposureTime!.Value, 6);
        Assert.Equal(new DateTime(2024, 5, 6, 7, 8, 9), exif.DateTimeOriginal);
        Assert.True(exif.Tags.ContainsKey(0x010F));
    }

    [Fact]
    [DisplayName("IPTC 解析说明、关键词与 XMP 文本")]
    public void IptcProfileReadsCommonTags()
    {
        var metadata = new ImageMetadata
        {
            Iptc = CreateIptc(),
            Xmp = Encoding.UTF8.GetBytes("<xmp/>"),
        };

        var iptc = metadata.IptcProfile;
        Assert.NotNull(iptc);
        Assert.Equal("Hello", iptc.Caption);
        Assert.Equal(["one", "two"], iptc.Keywords);
        Assert.Equal(3, iptc.Entries.Count);
        Assert.Equal("<xmp/>", metadata.XmpText);
    }

    [Fact]
    [DisplayName("EXIF 标签模型可序列化并重新解析")]
    public void ExifProfileWriteRoundTrip()
    {
        var profile = new ExifProfile();
        profile.SetTag(0x010F, "NewLife");
        profile.SetTag(0x0112, 6);
        profile.SetExifTag(0x829A, 0.01);
        profile.SetExifTag(0x9003, "2024:05:06 07:08:09");
        profile.SetGpsTag(1, "N");
        profile.SetGpsTag(2, new[] { 40D, 30D, 0D });

        var parsed = ExifProfile.Parse(profile.ToByteArray());

        Assert.NotNull(parsed);
        Assert.Equal("NewLife", parsed.Make);
        Assert.Equal(6, parsed.Orientation);
        Assert.Equal(0.01, parsed.ExposureTime!.Value, 6);
        Assert.Equal(new DateTime(2024, 5, 6, 7, 8, 9), parsed.DateTimeOriginal);
        Assert.Equal(40.5, parsed.GpsLatitude!.Value, 6);
    }

    [Fact]
    [DisplayName("ImageSharp 能读取我方写出的 EXIF 标签")]
    public void ImageSharpReadsOurExif()
    {
        var profile = new ExifProfile();
        profile.SetTag(0x010F, "NewLife");
        profile.SetTag(0x0112, 6);
        profile.SetExifTag(0x829A, 0.01);

        var frame = new ImageFrame(8, 6, PixelFormat.Rgb24);
        var metadata = new ImageMetadata { Exif = profile.ToByteArray() };
        var jpeg = new JpegCodec().Encode(frame, new ImageEncodeOptions { Metadata = metadata });

        using var image = SixLabors.ImageSharp.Image.Load<Rgba32>(jpeg);
        Assert.NotNull(image.Metadata.ExifProfile);
        Assert.True(image.Metadata.ExifProfile!.TryGetValue(SixLabors.ImageSharp.Metadata.Profiles.Exif.ExifTag.Make, out var make));
        Assert.Equal("NewLife", make.Value);
        Assert.True(image.Metadata.ExifProfile.TryGetValue(SixLabors.ImageSharp.Metadata.Profiles.Exif.ExifTag.Orientation, out var orientation));
        Assert.Equal(6, orientation.Value);
    }

    [Fact]
    [DisplayName("IPTC 标签模型可序列化并重新解析")]
    public void IptcProfileWriteRoundTrip()
    {
        var profile = new IptcProfile();
        profile.SetText(2, 120, "Caption");
        profile.SetText(2, 80, "Author");
        profile.AddKeyword("one");
        profile.AddKeyword("two");

        var parsed = IptcProfile.Parse(profile.ToByteArray());

        Assert.NotNull(parsed);
        Assert.Equal("Caption", parsed.Caption);
        Assert.Equal("Author", parsed.Byline);
        Assert.Equal(["one", "two"], parsed.Keywords);
    }

    [Fact]
    [DisplayName("XMP 常用字段可序列化并重新解析")]
    public void XmpProfileWriteRoundTrip()
    {
        var xmp = new XmpProfile
        {
            Title = "Title",
            Description = "Description",
            Rights = "Copyright",
            CreatorTool = "NewLife.Imaging",
            Rating = 4,
            Label = "Green",
            Headline = "Headline",
            Instructions = "Instructions",
            City = "Shanghai",
            Country = "CN",
            CopyrightMarked = true,
            UsageTerms = "Internal",
            WebStatement = "https://example.com/license",
        };
        xmp.Creators.Add("Alice");
        xmp.Keywords.Add("one");
        xmp.Keywords.Add("two");

        var metadata = new ImageMetadata { Xmp = xmp.ToByteArray() };
        var parsed = metadata.XmpProfile;
        Assert.NotNull(parsed);
        Assert.Equal("Title", parsed.Title);
        Assert.Equal("Description", parsed.Description);
        Assert.Equal("Copyright", parsed.Rights);
        Assert.Equal("NewLife.Imaging", parsed.CreatorTool);
        Assert.Equal(4, parsed.Rating);
        Assert.Equal("Green", parsed.Label);
        Assert.Equal("Headline", parsed.Headline);
        Assert.Equal("Instructions", parsed.Instructions);
        Assert.Equal("Shanghai", parsed.City);
        Assert.Equal("CN", parsed.Country);
        Assert.True(parsed.CopyrightMarked);
        Assert.Equal("Internal", parsed.UsageTerms);
        Assert.Equal("https://example.com/license", parsed.WebStatement);
        Assert.Equal(["Alice"], parsed.Creators);
        Assert.Equal(["one", "two"], parsed.Keywords);
        Assert.Contains("xmpmeta", metadata.XmpText);
    }

    [Fact]
    [DisplayName("损坏的 EXIF/IPTC 不影响图像元数据对象")]
    public void InvalidProfilesReturnNull()
    {
        var metadata = new ImageMetadata
        {
            Exif = [1, 2, 3],
            Iptc = [1, 2, 3],
        };

        Assert.Null(metadata.ExifProfile);
        Assert.Null(metadata.IptcProfile);
    }

    [Fact]
    [DisplayName("TIFF 可写入并读回方向、DPI、注释、XMP 与 IPTC")]
    public void TiffMetadataRoundTrip()
    {
        var frame = TestImages.CreateGradient(4, 3);
        var metadata = new ImageMetadata
        {
            Orientation = 6,
            DpiX = 96,
            DpiY = 72,
            Comment = "tiff-comment",
            Xmp = Encoding.UTF8.GetBytes("<xmp/>"),
            Iptc = [1, 2, 3, 4, 5],
        };
        var data = new TiffCodec().Encode(frame, new TiffEncodeOptions { Metadata = metadata });

        Assert.True(new TiffCodec().TryReadMetadata(data, out var read));
        Assert.Equal(6, read.Orientation);
        Assert.Equal(96, read.DpiX, 1);
        Assert.Equal(72, read.DpiY, 1);
        Assert.Equal("tiff-comment", read.Comment);
        Assert.Equal(metadata.Xmp, read.Xmp);
        Assert.Equal(metadata.Iptc, read.Iptc);
        Assert.Equal(4, new TiffCodec().Decode(data).Width);
    }

    [Fact]
    [DisplayName("XMP 扩展字段可解析并写回")]
    public void XmpExtendedFieldsRoundTrip()
    {
        var profile = new XmpProfile
        {
            AuthorsPosition = "Photographer",
            CaptionWriter = "Editor",
            Category = "News",
            State = "CA",
            CountryCode = "US",
            Location = "San Francisco",
            TransmissionReference = "REF-1",
            Urgency = 5,
            IntellectualGenre = "Feature",
        };
        profile.Owners.Add("Owner A");
        profile.SupplementalCategories.Add("Cat1");
        profile.SubjectCodes.Add("SC1");
        profile.Scenes.Add("011");

        var parsed = XmpProfile.Parse(profile.ToByteArray());
        Assert.NotNull(parsed);
        Assert.Equal("Photographer", parsed.AuthorsPosition);
        Assert.Equal("Editor", parsed.CaptionWriter);
        Assert.Equal("News", parsed.Category);
        Assert.Equal("CA", parsed.State);
        Assert.Equal("US", parsed.CountryCode);
        Assert.Equal("San Francisco", parsed.Location);
        Assert.Equal("REF-1", parsed.TransmissionReference);
        Assert.Equal(5, parsed.Urgency);
        Assert.Equal("Feature", parsed.IntellectualGenre);
        Assert.Equal(["Owner A"], parsed.Owners);
        Assert.Equal(["Cat1"], parsed.SupplementalCategories);
        Assert.Equal(["SC1"], parsed.SubjectCodes);
        Assert.Equal(["011"], parsed.Scenes);
    }

    [Fact]
    [DisplayName("PreserveMetadata 为 false 时剥离 EXIF/XMP/IPTC/ICC 原始块")]
    public void PreserveMetadataFalseStripsRawBlocks()
    {
        var metadata = new ImageMetadata
        {
            DpiX = 150,
            DpiY = 150,
            Comment = "keep me",
            Exif = CreateExif(),
            Xmp = Encoding.UTF8.GetBytes("<xmp/>"),
            Iptc = CreateIptc(),
            IccProfile = [1, 2, 3, 4],
        };
        metadata.Text["Author"] = "NewLife";

        var frame = TestImages.CreateGradient(12, 8);
        var stripped = new ImageEncodeOptions { PreserveMetadata = false, Metadata = metadata };

        // PNG：DPI 保留，原始块全部消失
        var pngData = new PngCodec().Encode(frame, stripped);
        Assert.True(new PngCodec().TryReadMetadata(pngData, out var pngRead));
        Assert.Null(pngRead.Exif);
        Assert.Null(pngRead.Xmp);
        Assert.Null(pngRead.IccProfile);
        Assert.Equal(150, pngRead.DpiX, 1);

        // JPEG：同样只保留结构化字段
        var jpegData = new JpegCodec().Encode(frame, stripped);
        Assert.True(new JpegCodec().TryReadMetadata(jpegData, out var jpegRead));
        Assert.Null(jpegRead.Exif);
        Assert.Null(jpegRead.Xmp);
        Assert.Null(jpegRead.Iptc);
        Assert.Equal("keep me", jpegRead.Comment);
        Assert.Equal(150, jpegRead.DpiX, 1);

        // WebP：VP8X 不带 EXIF/XMP/ICCP 标记
        var webpData = new WebPCodec().Encode(frame, stripped);
        Assert.True(new WebPCodec().TryReadMetadata(webpData, out var webpRead));
        Assert.Null(webpRead.Exif);
        Assert.Null(webpRead.Xmp);
        Assert.Null(webpRead.IccProfile);

        // TIFF：XMP/IPTC 标签不写入
        var tiffData = new TiffCodec().Encode(frame, stripped);
        Assert.True(new TiffCodec().TryReadMetadata(tiffData, out var tiffRead));
        Assert.Null(tiffRead.Xmp);
        Assert.Null(tiffRead.Iptc);
        Assert.Equal(150, tiffRead.DpiX, 1);
    }

    [Fact]
    [DisplayName("默认保留元数据原始块")]
    public void PreserveMetadataDefaultsToTrue()
    {
        var metadata = new ImageMetadata { Exif = CreateExif(), Xmp = Encoding.UTF8.GetBytes("<xmp/>") };
        var frame = TestImages.CreateGradient(9, 7);

        var data = new JpegCodec().Encode(frame, new ImageEncodeOptions { Metadata = metadata });
        Assert.True(new JpegCodec().TryReadMetadata(data, out var read));
        Assert.NotNull(read.Exif);
        Assert.NotNull(read.Xmp);
    }

    [Fact]
    [DisplayName("EXIF GPS 经纬度解析")]
    public void ExifProfileReadsGpsCoordinates()
    {
        var metadata = new ImageMetadata { Exif = CreateGpsExif() };

        var exif = metadata.ExifProfile;

        Assert.NotNull(exif);
        Assert.Equal(31.5, exif.GpsLatitude!.Value, 3);
        Assert.Equal(121.5, exif.GpsLongitude!.Value, 3);
    }

    [Fact]
    [DisplayName("TIFF 读取 ICC 原始配置")]
    public void TiffReadsIccProfile()
    {
        var icc = new Byte[] { 1, 2, 3, 4, 5 };
        var data = TestTiff.CreateWithIcc(icc);

        Assert.True(new TiffCodec().TryReadMetadata(data, out var metadata));
        Assert.Equal(icc, metadata.IccProfile);
    }

    [Fact]
    [DisplayName("PNG cICP/mDCV/cLLI HDR 元数据往返")]
    public void PngHdrMetadataRoundTrips()
    {
        var mdcv = new Byte[24];
        for (var i = 0; i < mdcv.Length; i++) mdcv[i] = (Byte)(i + 1);
        var metadata = new ImageMetadata
        {
            Cicp = [9, 16, 0, 1],
            Mdcv = mdcv,
            Clli = [0x03, 0xE8, 0x01, 0xF4],
        };
        var codec = new PngCodec();
        var data = codec.Encode(TestImages.CreateGradient(4, 3), new PngEncodeOptions { Metadata = metadata });

        Assert.True(codec.TryReadMetadata(data, out var actual));
        Assert.Equal(metadata.Cicp, actual.Cicp);
        Assert.Equal(metadata.Mdcv, actual.Mdcv);
        Assert.Equal(metadata.Clli, actual.Clli);
        Assert.Equal(9, actual.ColorPrimaries);
        Assert.Equal(16, actual.TransferFunction);
        Assert.Equal(0, actual.MatrixCoefficients);
        Assert.True(actual.FullRange);
        Assert.True(actual.IsHdr);
    }

    [Fact]
    [DisplayName("PNG zTXt/iTXt 文本块解码")]
    public void PngReadsCompressedAndInternationalText()
    {
        var png = CreateTextPng();

        Assert.True(new PngCodec().TryReadMetadata(png, out var metadata));
        Assert.Equal("compressed text", metadata.Text["Note"]);
        Assert.Equal("国际化标题", metadata.Text["Title"]);
    }

    private static Byte[] CreateGpsExif()
    {
        var data = new Byte[128];
        data[0] = (Byte)'I';
        data[1] = (Byte)'I';
        data[2] = 42;
        data[4] = 8;

        data[8] = 1;
        WriteEntry(data, 10, 0x8825, 4, 1, 26);

        data[26] = 4;
        WriteEntry(data, 28, 0x0001, 2, 2, 0x4E);
        WriteEntry(data, 40, 0x0002, 5, 3, 80);
        WriteEntry(data, 52, 0x0003, 2, 2, 0x45);
        WriteEntry(data, 64, 0x0004, 5, 3, 104);

        WriteRational(data, 80, 31, 1);
        WriteRational(data, 88, 30, 1);
        WriteRational(data, 96, 0, 1);
        WriteRational(data, 104, 121, 1);
        WriteRational(data, 112, 30, 1);
        WriteRational(data, 120, 0, 1);

        return data;
    }

    private static void WriteRational(Byte[] data, Int32 offset, Int32 numerator, Int32 denominator)
    {
        BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(offset), numerator);
        BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(offset + 4), denominator);
    }

    private static Byte[] CreateTextPng()
    {
        using var output = new CodecBufferWriter();
        output.WriteBytes(PngShared.Signature);

        var ihdr = new Byte[13];
        BinaryPrimitives.WriteInt32BigEndian(ihdr.AsSpan(0), 2);
        BinaryPrimitives.WriteInt32BigEndian(ihdr.AsSpan(4), 1);
        ihdr[8] = 8;
        ihdr[9] = 0;
        PngShared.WriteChunk(output, PngShared.IhdrType, ihdr);

        var note = Encoding.ASCII.GetBytes("Note");
        var compressed = PngShared.CompressZlib(Encoding.UTF8.GetBytes("compressed text"));
        var ztxt = new Byte[note.Length + 2 + compressed.Length];
        note.CopyTo(ztxt, 0);
        compressed.CopyTo(ztxt, note.Length + 2);
        PngShared.WriteChunk(output, Encoding.ASCII.GetBytes("zTXt"), ztxt);

        var title = Encoding.ASCII.GetBytes("Title");
        var text = Encoding.UTF8.GetBytes("国际化标题");
        var itxt = new Byte[title.Length + 5 + text.Length];
        title.CopyTo(itxt, 0);
        text.CopyTo(itxt, title.Length + 5);
        PngShared.WriteChunk(output, Encoding.ASCII.GetBytes("iTXt"), itxt);

        PngShared.WriteChunk(output, PngShared.IdatType, PngShared.CompressZlib([0, 0x40, 0x80]));
        PngShared.WriteChunk(output, PngShared.IendType, ReadOnlySpan<Byte>.Empty);

        return output.ToArray();
    }

    private static Byte[] CreateExif()
    {
        var data = new Byte[114];
        data[0] = (Byte)'I';
        data[1] = (Byte)'I';
        data[2] = 42;
        data[4] = 8;

        data[8] = 3;
        WriteEntry(data, 10, 0x010F, 2, 6, 50);
        WriteEntry(data, 22, 0x0112, 3, 1, 6);
        WriteEntry(data, 34, 0x8769, 4, 1, 56);

        Encoding.ASCII.GetBytes("Canon\0").CopyTo(data, 50);

        data[56] = 2;
        WriteEntry(data, 58, 0x829A, 5, 1, 86);
        WriteEntry(data, 70, 0x9003, 2, 20, 94);

        data[86] = 1;
        data[90] = 100;
        Encoding.ASCII.GetBytes("2024:05:06 07:08:09\0").CopyTo(data, 94);

        return data;
    }

    private static void WriteEntry(Byte[] data, Int32 offset, UInt16 tag, UInt16 type, UInt32 count, UInt32 value)
    {
        data[offset] = (Byte)tag;
        data[offset + 1] = (Byte)(tag >> 8);
        data[offset + 2] = (Byte)type;
        data[offset + 3] = (Byte)(type >> 8);
        data[offset + 4] = (Byte)count;
        data[offset + 5] = (Byte)(count >> 8);
        data[offset + 6] = (Byte)(count >> 16);
        data[offset + 7] = (Byte)(count >> 24);
        data[offset + 8] = (Byte)value;
        data[offset + 9] = (Byte)(value >> 8);
        data[offset + 10] = (Byte)(value >> 16);
        data[offset + 11] = (Byte)(value >> 24);
    }

    private static Byte[] CreateIptc()
    {
        var data = new List<Byte>();
        Add(data, 2, 120, "Hello");
        Add(data, 2, 25, "one");
        Add(data, 2, 25, "two");

        return [.. data];
    }

    private static void Add(List<Byte> data, Byte record, Byte dataset, String value)
    {
        var bytes = Encoding.UTF8.GetBytes(value);
        data.Add(0x1C);
        data.Add(record);
        data.Add(dataset);
        data.Add((Byte)(bytes.Length >> 8));
        data.Add((Byte)bytes.Length);
        data.AddRange(bytes);
    }

    #region 文件头前缀读取
    [Fact]
    [DisplayName("文件头前缀读取只消费有限字节")]
    public async Task ReadInfoStopsAfterPrefix()
    {
        var frame = new ImageFrame(64, 32, PixelFormat.Rgba32);
        var data = new PngCodec().Encode(frame);
        using var stream = new MemoryStream(data);

        var info = await ImageCodecs.ReadInfoAsync(stream, 64);

        Assert.NotNull(info);
        Assert.Equal((64, 32), (info.Width, info.Height));
        Assert.True(stream.Position <= 64, $"position={stream.Position}");
    }

    [Fact]
    [DisplayName("前缀不足时回退读取剩余数据")]
    public async Task ReadInfoFallsBackWhenPrefixTooShort()
    {
        var frame = new ImageFrame(16, 8, PixelFormat.Rgba32);
        var data = new PngCodec().Encode(frame);
        using var stream = new MemoryStream(data);

        var info = await ImageCodecs.ReadInfoAsync(stream, 8);

        Assert.NotNull(info);
        Assert.Equal((16, 8), (info.Width, info.Height));
        Assert.Equal(data.Length, stream.Position);
    }

    [Fact]
    [DisplayName("元数据前缀读取命中 JPEG 注释")]
    public async Task ReadMetadataFromPrefix()
    {
        var frame = new ImageFrame(8, 8, PixelFormat.Rgba32);
        var jpeg = new JpegCodec().Encode(frame, new ImageEncodeOptions { Metadata = new ImageMetadata { Comment = "prefix-comment" } });
        using var stream = new MemoryStream(jpeg);

        var metadata = await ImageCodecs.ReadMetadataAsync(stream, 4096);

        Assert.NotNull(metadata);
        Assert.Equal("prefix-comment", metadata.Comment);
        Assert.True(stream.Position <= 4096, $"position={stream.Position}");
    }

    [Fact]
    [DisplayName("前缀读取拒绝非法参数")]
    public async Task ReadPrefixRejectsInvalidArguments()
    {
        using var stream = new MemoryStream(new Byte[16]);

        await Assert.ThrowsAsync<ArgumentNullException>(() => ImageCodecs.ReadInfoAsync(null, 64));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => ImageCodecs.ReadInfoAsync(stream, 0));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => ImageCodecs.ReadMetadataAsync(stream, -1));
    }
    #endregion
}
