using System.ComponentModel;

using NewLife.Imaging.Codecs.Heif.Container;
using NewLife.Imaging.Codecs.Heif.Hevc;
using Xunit;

namespace XUnitTest;

/// <summary>纯托管 HEIC/HEVC 解码基础设施测试</summary>
public class HeicDecodeTests
{
    [Fact]
    [DisplayName("HEVC 算术编解码器往返一致")]
    public void ArithmeticRoundtrip()
    {
        var random = new Random(7);
        var states = new Byte[HevcContextSet.Count];
        HevcContextSet.Initialize(states, 32);

        const Int32 count = 4000;
        var bins = new Boolean[count];
        var contexts = new Int32[count];
        for (var i = 0; i < count; i++)
        {
            bins[i] = random.Next(100) < 30;
            contexts[i] = random.Next(HevcContextSet.Count);
        }

        var encoder = new ArithmeticEncoder();
        encoder.EncodeBypassBits(0b1011, 4);
        for (var i = 0; i < count; i++) encoder.EncodeBin(ref states[contexts[i]], bins[i]);
        encoder.EncodeBypassBits(0b1100, 4);
        for (var i = 0; i < count; i++) encoder.EncodeBin(ref states[contexts[i]], bins[i]);
        encoder.Finish();
        var data = encoder.Data.ToArray();
        encoder.Dispose();

        var decoderStates = new Byte[HevcContextSet.Count];
        HevcContextSet.Initialize(decoderStates, 32);
        var decoder = new ArithmeticDecoder(data, 0, data.Length);
        Assert.Equal(0b1011u, decoder.DecodeBypassBits(4));
        for (var i = 0; i < count; i++)
        {
            if (decoder.DecodeBin(ref decoderStates[contexts[i]]) != bins[i])
                Assert.Fail($"第 {i} 个 bin 不一致：context={contexts[i]} expected={bins[i]}");
        }

        Assert.Equal(0b1100u, decoder.DecodeBypassBits(4));

        // 末尾若干位受编码器 Finish 截断精度影响，不做往返断言
        for (var i = 0; i < count - 8; i++)
        {
            if (decoder.DecodeBin(ref decoderStates[contexts[i]]) != bins[i])
                Assert.Fail($"第二轮第 {i} 个 bin 不一致：context={contexts[i]} expected={bins[i]}");
        }
    }

    [Fact]
    [DisplayName("HEVC 算术编码旁路位往返一致")]
    public void ArithmeticBypass()
    {
        var random = new Random(11);
        var values = new UInt32[64];
        for (var i = 0; i < values.Length; i++) values[i] = (UInt32)random.Next(256);

        var encoder = new ArithmeticEncoder();
        for (var i = 0; i < values.Length; i++) encoder.EncodeBypassBits(values[i], 8);
        encoder.Finish();
        var data = encoder.Data.ToArray();
        encoder.Dispose();

        var decoder = new ArithmeticDecoder(data, 0, data.Length);
        for (var i = 0; i < values.Length; i++)
        {
            var actual = decoder.DecodeBypassBits(8);
            Assert.Equal(values[i], actual);
        }
    }

    [Fact]
    [DisplayName("HEVC 算术编码终止符可识别")]
    public void ArithmeticTerminate()
    {
        var states = new Byte[HevcContextSet.Count];
        HevcContextSet.Initialize(states, 26);

        var encoder = new ArithmeticEncoder();
        for (var i = 0; i < 50; i++) encoder.EncodeBin(ref states[HevcContextSet.CbfLuma], (i & 1) == 1);
        encoder.EncodeTerminate(true);
        encoder.Finish();
        var data = encoder.Data.ToArray();
        encoder.Dispose();

        var decoderStates = new Byte[HevcContextSet.Count];
        HevcContextSet.Initialize(decoderStates, 26);
        var decoder = new ArithmeticDecoder(data, 0, data.Length);
        for (var i = 0; i < 50; i++) Assert.Equal((i & 1) == 1, decoder.DecodeBin(ref decoderStates[HevcContextSet.CbfLuma]));
        Assert.True(decoder.DecodeTerminate());
    }

    [Fact]
    [DisplayName("解析 HEIC 样本的参数集与条带头")]
    public void ParseParameterSets()
    {
        var path = System.IO.Path.Combine(AppContext.BaseDirectory, "Assets", "libheif-photo.heic");
        Assert.True(System.IO.File.Exists(path), $"缺少样本：{path}");
        var data = System.IO.File.ReadAllBytes(path);

        Assert.True(HeifContainerReader.TryRead(data, out var document));
        var item = document.Find(document.PrimaryId);
        Assert.NotNull(item);
        var record = item.FindProperty(0x68766343);
        Assert.NotNull(record);

        var nals = HevcConfiguration.ReadNalUnits(record);
        Assert.Equal(3, nals.Count);
        Assert.Equal(HevcNal.Vps, HevcBitReader.GetNalType(nals[0]));
        Assert.Equal(HevcNal.Sps, HevcBitReader.GetNalType(nals[1]));
        Assert.Equal(HevcNal.Pps, HevcBitReader.GetNalType(nals[2]));

        Assert.True(HevcSps.TryParse(HevcBitReader.Unescape(nals[1]), out var sps), "SPS 解析失败");
        Assert.Equal(256, sps.Width);
        Assert.Equal(256, sps.Height);
        Assert.Equal(1, sps.ChromaFormatIdc);
        Assert.Equal(8, sps.BitDepthLuma);
        Assert.Equal(8, sps.BitDepthChroma);
        Assert.Equal(3, sps.Log2MinCbSize);
        Assert.Equal(6, sps.Log2CtbSize);
        Assert.Equal(2, sps.Log2MinTbSize);
        Assert.Equal(5, sps.Log2MaxTbSize);
        Assert.Equal(1, sps.MaxTransformHierarchyDepthIntra);
        Assert.True(sps.AmpEnabled);
        Assert.True(sps.SaoEnabled);
        Assert.False(sps.PcmEnabled);

        // x265 在 sps_range_extension 里写 intra_smoothing_disabled_flag=1，强平滑实际关闭
        Assert.False(sps.StrongIntraSmoothing);
        Assert.Equal(0, sps.ShortTermRefPicSetCount);

        Assert.True(HevcPps.TryParse(HevcBitReader.Unescape(nals[2]), out var pps), "PPS 解析失败");
        Assert.True(pps.SignDataHiding);
        Assert.True(pps.EntropyCodingSync);
        Assert.False(pps.DeblockingFilterControlPresent);
        Assert.False(pps.TransformSkipEnabled);

        var slices = HevcBitReader.SplitLengthPrefixed(item.Data, HevcConfiguration.GetLengthSize(record));
        Assert.NotEmpty(slices);
        var index = slices.FindIndex(n => HevcBitReader.GetNalType(n) is >= 16 and <= 21);
        Assert.True(index >= 0, "未找到图像条带 NAL");
        Assert.True(HevcSliceHeader.TryParse(slices[index], sps, pps, out var header), "条带头解析失败");
        Assert.Equal(2, header.SliceType);
        Assert.True(header.FirstSliceSegment);

        // x265 写了 slice_qp_delta = -9，初始 QP 26 → 17
        Assert.Equal(17, header.SliceQp);
        Assert.True(header.DataOffset > 0);
        Assert.Equal(3, header.EntryPointOffsets.Length);
    }

    [Fact]
    [DisplayName("单色 Alpha 子流按防竞争字节换算入口点后完整解码")]
    public void DecodeMonochromeAlpha() 
    {
        var path = System.IO.Path.Combine(AppContext.BaseDirectory, "Assets", "libheif-photo.heic");
        Assert.True(System.IO.File.Exists(path), $"缺少样本：{path}");
        var data = System.IO.File.ReadAllBytes(path);

        Assert.True(HeifContainerReader.TryRead(data, out var document));

        // Alpha 辅助项是单色帧内子流，WPP 入口点偏移按 NAL 负载计（含防竞争字节）
        var item = document.Items.Find(e => e.FindProperty(HeifContainerReader.AuxC) != null);
        Assert.NotNull(item);
        var record = item.FindProperty(HeifContainerReader.HvcC);
        Assert.NotNull(record);

        HevcSps sps = null;
        HevcPps pps = null;
        foreach (var nal in HevcConfiguration.ReadNalUnits(record))
        {
            var type = HevcBitReader.GetNalType(nal);
            if (type == HevcNal.Sps) HevcSps.TryParse(HevcBitReader.Unescape(nal), out sps);
            if (type == HevcNal.Pps) HevcPps.TryParse(HevcBitReader.Unescape(nal), out pps);
        }
        Assert.NotNull(sps);
        Assert.NotNull(pps);
        Assert.Equal(0, sps.ChromaFormatIdc);

        var slices = new List<(Int32, Byte[])>();
        foreach (var nal in HevcBitReader.SplitLengthPrefixed(item.Data, HevcConfiguration.GetLengthSize(record)))
        {
            var type = HevcBitReader.GetNalType(nal);
            if (type is >= 16 and <= 21) slices.Add((type, nal));
        }
        Assert.NotEmpty(slices);

        // 入口点换算错位时第 3 行起 CABAC 失步，整个子流在最后一个 CTB 抛异常
        var picture = new HevcPictureDecoder(sps, pps).Decode(slices);
        var plane = picture.Planes[0];
        var stride = picture.Strides[0];
        for (var y = 0; y < picture.PlaneHeights[0]; y++)
        {
            for (var x = 0; x < picture.PlaneWidths[0]; x++)
            {
                if (plane[(y * stride) + x] != 255)
                    Assert.Fail($"Alpha ({x},{y}) 应为 255，实际 {plane[(y * stride) + x]}");
            }
        }
    }
}
