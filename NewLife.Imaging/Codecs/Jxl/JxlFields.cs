namespace NewLife.Imaging.Codecs.Jxl;

/// <summary>JPEG XL 字段编码工具</summary>
/// <remarks>对齐 libjxl <c>fields.cc</c> 的 <c>U32Coder</c> / <c>U64Coder</c> / <c>BeginExtensions</c> 规则。</remarks>
internal static class JxlFields
{
    /// <summary>U32 编码选项：位宽为 0 时取固定值，偏移非 0 时取「偏移 + 指定位数」</summary>
    public readonly struct U32Option
    {
        /// <summary>附加位位数</summary>
        public readonly Int32 BitsCount;

        /// <summary>固定值</summary>
        public readonly Int32 FixedValue;

        /// <summary>偏移量</summary>
        public readonly Int32 OffsetValue;

        private U32Option(Int32 bits, Int32 value, Int32 offset)
        {
            BitsCount = bits;
            FixedValue = value;
            OffsetValue = offset;
        }

        /// <summary>固定值选项</summary>
        /// <param name="value">固定值</param>
        /// <returns>选项</returns>
        public static U32Option Val(Int32 value) => new(0, value, 0);

        /// <summary>定长位选项</summary>
        /// <param name="bits">位数</param>
        /// <returns>选项</returns>
        public static U32Option Bits(Int32 bits) => new(bits, 0, 0);

        /// <summary>偏移 + 定长位选项</summary>
        /// <param name="bits">位数</param>
        /// <param name="offset">偏移量</param>
        /// <returns>选项</returns>
        public static U32Option BitsOffset(Int32 bits, Int32 offset) => new(bits, 0, offset);
    }

    /// <summary>读取四选一的 U32 编码</summary>
    /// <param name="reader">位读取器</param>
    /// <param name="option0">第 0 个选项</param>
    /// <param name="option1">第 1 个选项</param>
    /// <param name="option2">第 2 个选项</param>
    /// <param name="option3">第 3 个选项</param>
    /// <returns>读到的值</returns>
    public static Int32 ReadU32(JxlBitReader reader, U32Option option0, U32Option option1, U32Option option2, U32Option option3)
    {
        if (reader == null) throw new ArgumentNullException(nameof(reader));

        var select = (Int32)reader.ReadBits(2);
        var option = select switch
        {
            0 => option0,
            1 => option1,
            2 => option2,
            _ => option3,
        };

        if (option.OffsetValue != 0) return option.OffsetValue + (Int32)reader.ReadBits(option.BitsCount);
        if (option.BitsCount == 0) return option.FixedValue;

        return (Int32)reader.ReadBits(option.BitsCount);
    }

    /// <summary>读取 U64 变长整数</summary>
    /// <param name="reader">位读取器</param>
    /// <returns>读到的值</returns>
    public static UInt64 ReadU64(JxlBitReader reader)
    {
        if (reader == null) throw new ArgumentNullException(nameof(reader));

        var selector = reader.ReadBits(2);
        if (selector == 0) return 0;
        if (selector == 1) return 1 + reader.ReadBits(4);
        if (selector == 2) return 17 + reader.ReadBits(8);

        var result = (UInt64)reader.ReadBits(12);
        var shift = 12;
        while (reader.ReadBit())
        {
            if (shift == 60)
            {
                result |= (UInt64)reader.ReadBits(4) << shift;
                break;
            }

            result |= (UInt64)reader.ReadBits(8) << shift;
            shift += 8;
        }

        return result;
    }

    /// <summary>读取扩展段起始（扩展位掩码 + 逐个跳过未知扩展）</summary>
    /// <param name="reader">位读取器</param>
    /// <returns>扩展位掩码</returns>
    public static UInt64 ReadExtensions(JxlBitReader reader)
    {
        var extensions = ReadU64(reader);
        var remaining = extensions;
        while (remaining != 0)
        {
            var index = 0;
            while ((remaining & 1) == 0)
            {
                remaining >>= 1;
                index++;
            }

            remaining &= remaining - 1;

            var bits = ReadU64(reader);
            for (var i = 0UL; i < bits; i++) reader.ReadBit();
        }

        return extensions;
    }
}
