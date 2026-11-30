using System.Text;

namespace NewLife.Imaging.Codecs.Tiff;

/// <summary>CCITT Group 3/4 双值游程解码器</summary>
/// <remarks>输出按行排列的 Gray8 像素，白为 255、黑为 0；Group 3 支持 1D 与 2D，Group 4 使用连续 2D 编码。</remarks>
internal static class CcittDecoder
{
    private readonly struct RunCode
    {
        public readonly Int32 Bits;
        public readonly Int32 Length;
        public readonly Int32 Run;

        public RunCode(String bits, Int32 run)
        {
            Bits = 0;
            for (var i = 0; i < bits.Length; i++) Bits = Bits << 1 | (bits[i] == '1' ? 1 : 0);
            Length = bits.Length;
            Run = run;
        }
    }

    private static readonly Dictionary<Int32, Int32> _modes = BuildModes();

    public static Byte[] Decode(ReadOnlySpan<Byte> data, Int32 width, Int32 height, Boolean group4, Boolean twoDimensional)
    {
        var reader = new BitReader(data);
        var result = new Byte[width * height];
        var reference = new Boolean[width];

        for (var y = 0; y < height; y++)
        {
            Boolean[] current;
            if (group4 || twoDimensional)
            {
                if (!group4) SkipEol(ref reader);
                current = Decode2D(ref reader, width, reference);
            }
            else
            {
                SkipEol(ref reader);
                current = Decode1D(ref reader, width);
            }

            for (var x = 0; x < width; x++) result[y * width + x] = current[x] ? (Byte)0 : (Byte)255;
            reference = current;
        }

        return result;
    }

    private static Boolean[] Decode1D(ref BitReader reader, Int32 width)
    {
        var row = new Boolean[width];
        var position = 0;
        var black = false;
        while (position < width)
        {
            var run = ReadRun(ref reader, black);
            if (run <= 0) break;
            var end = Math.Min(width, position + run);
            if (black) for (var x = position; x < end; x++) row[x] = true;
            position = end;
            black = !black;
        }

        return row;
    }

    private static Boolean[] Decode2D(ref BitReader reader, Int32 width, Boolean[] reference)
    {
        var row = new Boolean[width];
        var position = 0;
        var black = false;

        while (position < width)
        {
            var mode = ReadMode(ref reader);
            if (mode == Pass)
            {
                var b2 = FindChange(reference, position, black, 2);
                Fill(row, position, Math.Min(width, b2), black);
                position = Math.Min(width, b2);
                if (position >= width) break;
                continue;
            }

            if (mode == Horizontal)
            {
                var run1 = ReadRun(ref reader, black);
                var run2 = ReadRun(ref reader, !black);
                var end1 = Math.Min(width, position + run1);
                Fill(row, position, end1, black);
                var end2 = Math.Min(width, end1 + run2);
                Fill(row, end1, end2, !black);
                position = end2;
                continue;
            }

            var b1 = FindChange(reference, position, black, 1);
            var a1 = Math.Max(position, Math.Min(width, b1 + mode));
            Fill(row, position, a1, black);
            position = a1;
            black = !black;
        }

        return row;
    }

    private static Int32 FindChange(Boolean[] reference, Int32 position, Boolean black, Int32 index)
    {
        var x = position;
        while (x < reference.Length && reference[x] == black) x++;
        if (index == 1) return x;

        while (x < reference.Length && reference[x] != black) x++;
        return x;
    }

    private static void Fill(Boolean[] row, Int32 start, Int32 end, Boolean black)
    {
        if (black) for (var x = start; x < end; x++) row[x] = true;
    }

    private static Int32 ReadRun(ref BitReader reader, Boolean black)
    {
        var table = black ? _black : _white;
        var total = 0;
        while (true)
        {
            var code = 0;
            for (var length = 1; length <= 13; length++)
            {
                code = code << 1 | reader.ReadBit();
                if (table.TryGetValue((length << 16) | code, out var value))
                {
                    total += value;
                    if (value < 64) return total;
                    break;
                }
                if (reader.End) return total;
            }
        }
    }

    private const Int32 Pass = 100;
    private const Int32 Horizontal = 101;

    private static Int32 ReadMode(ref BitReader reader)
    {
        var code = 0;
        for (var length = 1; length <= 7; length++)
        {
            code = code << 1 | reader.ReadBit();
            if (_modes.TryGetValue((length << 16) | code, out var mode)) return mode;
            if (reader.End) return 0;
        }

        return 0;
    }

    /// <summary>跳过 G3 EOL（至少 11 个 0 后跟 1）</summary>
    private static void SkipEol(ref BitReader reader)
    {
        var zeros = 0;
        while (!reader.End)
        {
            if (reader.ReadBit() == 0)
            {
                zeros++;
                continue;
            }

            if (zeros >= 11) return;
            zeros = 0;
        }
    }

    private static Dictionary<Int32, Int32> Build(RunCode[] codes)
    {
        var result = new Dictionary<Int32, Int32>(codes.Length);
        foreach (var code in codes) result[(code.Length << 16) | code.Bits] = code.Run;

        return result;
    }

    private static Dictionary<Int32, Int32> BuildModes()
    {
        var result = new Dictionary<Int32, Int32>
        {
            [(1 << 16) | 1] = 0,        // V0
            [(3 << 16) | 3] = 1,        // VR1
            [(3 << 16) | 2] = -1,       // VL1
            [(3 << 16) | 1] = Horizontal,
            [(4 << 16) | 1] = Pass,
            [(6 << 16) | 3] = 2,        // VR2
            [(6 << 16) | 2] = -2,       // VL2
            [(7 << 16) | 3] = 3,        // VR3
            [(7 << 16) | 2] = -3,       // VL3
        };

        return result;
    }

    private ref struct BitReader
    {
        private readonly ReadOnlySpan<Byte> _data;
        private Int32 _position;

        public BitReader(ReadOnlySpan<Byte> data)
        {
            _data = data;
            _position = 0;
        }

        public Boolean End => _position >= _data.Length * 8;

        public Int32 ReadBit()
        {
            if (End) return 0;
            var value = (_data[_position >> 3] >> (7 - (_position & 7))) & 1;
            _position++;
            return value;
        }
    }

    private static readonly RunCode[] WhiteCodes =
    [
        new("00110101", 0), new("000111", 1), new("0111", 2), new("1000", 3), new("1011", 4), new("1100", 5),
        new("1110", 6), new("1111", 7), new("10011", 8), new("10100", 9), new("00111", 10), new("01000", 11),
        new("001000", 12), new("000011", 13), new("110100", 14), new("110101", 15), new("101010", 16),
        new("101011", 17), new("0100111", 18), new("0001100", 19), new("0001000", 20), new("0010111", 21),
        new("0000011", 22), new("0000100", 23), new("0101000", 24), new("0101011", 25), new("0010011", 26),
        new("0100100", 27), new("0011000", 28), new("00000010", 29), new("00000011", 30), new("00011010", 31),
        new("00011011", 32), new("00010010", 33), new("00010011", 34), new("00010100", 35), new("00010101", 36),
        new("00010110", 37), new("00010111", 38), new("00101000", 39), new("00101001", 40), new("00101010", 41),
        new("00101011", 42), new("00101100", 43), new("00101101", 44), new("00000100", 45), new("00000101", 46),
        new("00001010", 47), new("00001011", 48), new("01010010", 49), new("01010011", 50), new("01010100", 51),
        new("01010101", 52), new("00100100", 53), new("00100101", 54), new("01011000", 55), new("01011001", 56),
        new("01011010", 57), new("01011011", 58), new("01001010", 59), new("01001011", 60), new("00110010", 61),
        new("00110011", 62), new("00110100", 63),
        new("11011", 64), new("10010", 128), new("010111", 192), new("0110111", 256), new("00110110", 320),
        new("00110111", 384), new("01100100", 448), new("01100101", 512), new("01101000", 576), new("01100111", 640),
        new("011001100", 704), new("011001101", 768), new("011010010", 832), new("011010011", 896), new("011010100", 960),
        new("011010101", 1024), new("011010110", 1088), new("011010111", 1152), new("011011000", 1216),
        new("011011001", 1280), new("011011010", 1344), new("011011011", 1408), new("010011000", 1472),
        new("010011001", 1536), new("010011010", 1600), new("011000", 1664), new("010011011", 1728),
    ];

    private static readonly RunCode[] BlackCodes =
    [
        new("0000110111", 0), new("010", 1), new("11", 2), new("10", 3), new("011", 4), new("0011", 5),
        new("0010", 6), new("00011", 7), new("000101", 8), new("000100", 9), new("0000100", 10),
        new("0000101", 11), new("0000111", 12), new("00000100", 13), new("00000111", 14), new("000011000", 15),
        new("0000010111", 16), new("0000011000", 17), new("0000001000", 18), new("00001100111", 19),
        new("00001101000", 20), new("00001101100", 21), new("00000110111", 22), new("00000101000", 23),
        new("00000010111", 24), new("00000011000", 25), new("000011001010", 26), new("000011001011", 27),
        new("000011001100", 28), new("000011001101", 29), new("000001101000", 30), new("000001101001", 31),
        new("000001101010", 32), new("000001101011", 33), new("000011010010", 34), new("000011010011", 35),
        new("000011010100", 36), new("000011010101", 37), new("000011010110", 38), new("000011010111", 39),
        new("000001101100", 40), new("000001101101", 41), new("000011011010", 42), new("000011011011", 43),
        new("000001010100", 44), new("000001010101", 45), new("000001010110", 46), new("000001010111", 47),
        new("000001100100", 48), new("000001100101", 49), new("000001010010", 50), new("000001010011", 51),
        new("000000100100", 52), new("000000110111", 53), new("000000111000", 54), new("000000100111", 55),
        new("000000101000", 56), new("000001011000", 57), new("000001011001", 58), new("000000101011", 59),
        new("000000101100", 60), new("000001011010", 61), new("000001100110", 62), new("000001100111", 63),
        new("0000001111", 64), new("000011001000", 128), new("000011001001", 192), new("000001011011", 256),
        new("000000110011", 320), new("000000110100", 384), new("000000110101", 448), new("0000001101100", 512),
        new("0000001101101", 576), new("0000001001010", 640), new("0000001001011", 704), new("0000001001100", 768),
        new("0000001001101", 832), new("0000001110010", 896), new("0000001110011", 960), new("0000001110100", 1024),
        new("0000001110101", 1088), new("0000001110110", 1152), new("0000001110111", 1216), new("0000001010010", 1280),
        new("0000001010011", 1344), new("0000001010100", 1408), new("0000001010101", 1472), new("0000001011010", 1536),
        new("0000001011011", 1600), new("0000001100100", 1664), new("0000001100101", 1728),
    ];

    // 码表必须先于查表初始化，静态字段按声明顺序执行
    private static readonly Dictionary<Int32, Int32> _white = Build(WhiteCodes);
    private static readonly Dictionary<Int32, Int32> _black = Build(BlackCodes);
}
