using System.ComponentModel;
using NewLife.Imaging;
using NewLife.Imaging.Codecs;
using Xunit;

namespace XUnitTest;

/// <summary>WebP 有损 Alpha 通道测试</summary>
public class WebPAlphaTests
{
    [Fact]
    [DisplayName("WebP 有损静态图解码保留 Alpha 通道")]
    public void DecodeLossyAlpha()
    {
        var data = Convert.FromBase64String(
            "UklGRroAAABXRUJQVlA4WAoAAAAQAAAADwAACwAAQUxQSDAAAAABFyAQSPL3mW+NiAgHRLFt4/pLUX6f30cUS//WRIeI/k9ADXh0" +
            "Uu0VW+e1NFA4yR9WUDggZAAAAHACAJ0BKhAADAABQCYlsAJ0TJnYxnsQeSeEqAAA/vAlqM29w4lbQ2CQX/g1+ZtcFn79Zvo1Upda" +
            "1kmX/+1/4RKP5zecqS//t/slPT8+3FP/VTmUEhNubn5jk08O9nrHbNAAAAA=");
        var expected = Convert.FromBase64String(
            "DHfn/wx36/8OdfH/C3ft/wWA5P8UcbYAR150AGVdVgBbW1AAW1tQAGBYUgBgV1YAXldaAGBWXgBlU2AAZlJiAAx36/8Ode3/DnXx" +
            "/xF16f8Xedn/KmiqAGBTbAB+UFIAdU5OAHVOTgB6S1IAc05UAGJWWABbWFwAYlRgAGVTYAAOdfH/DnXx/xFz8f8ecOH/N2zF/1hV" +
            "krSTPFy0tTZKtKk1SLSoNUy0rTJOtJg8UgBoU1YAVVxaAFtYXABgVl4AC3ft/xF16f8ccOH/NGjP/1hfs/96RYK0rjBUtMopQrTD" +
            "KEO0wyhItMYmSrSxL060g0ZSAGhTVgBiVlgAXldaAAWA5P8Vetn/N23D/1dgsf9rRZj/jzl9tLEvUrTEKz+0wylBtMMoQ7TFJ0W0" +
            "vipKtLEvTrSYPFIAc05UAGBXVgAUcbYAKmiqAFhVkrR5RoK0jzl9tKMxarS2Lkq0wSs7tMUoP7TGJ0G0xSdDtMUnSLTGJUy0rjFO" +
            "tHpLUgBgWFQAR150AGBTbACTPFy0rjBUtLEvUrS2Lkq0viw9tMMqObTJJzu0ySY9tMYnQbTFJ0W0wydKtKkzTrR2TVAAW1pSAGNd" +
            "WgB4U1YAoUBMALcyRLS+LkG0wCs9tMErObTFKTm0ySc7tMkmPbTFKEG0vStFtK4ySrSVPk4AbVJQAFpcUABaWlgAYFdWAHBQUgCK" +
            "REwArjJItMAqQ7TBKj+0wyk9tMUpPbTDKT+0wSpBtK4yRbSGRkwAbVJOAGBYUABYXFIAWFpaAFhbWABaWlYAbVFSAJU+TgCpNEq0" +
            "qTVFtKk1Q7SpNkG0qTZBtKk1RbSVP0gAbVNMAFpcUABaW1IAWltSAFtZWABbWVgAWlpWAGJXVAByT1IAekxOAHhNTAB4TUoAeE1K" +
            "AHhNSgB6TUoAclBMAGJYUABaW1IAW1pSAFtaVABdWFgAW1lYAFpaVgBbWlYAYFhUAGJXUgBgWFAAXlpOAF5aTABgWUwAYlhOAGBY" +
            "UABbWlIAWltSAFtaVABdWVQA");
        var frame = new WebPCodec().Decode(data);

        Assert.Equal(16, frame.Width);
        Assert.Equal(12, frame.Height);
        Assert.Equal(expected.Length, frame.Width * frame.Height * 4);
        Assert.Equal(expected, frame.GetPixelSpan().ToArray());
    }

    [Fact]
    [DisplayName("WebP 有损动画解码保留逐帧 Alpha 通道")]
    public void DecodeLossyAnimationAlpha()
    {
        var data = Convert.FromBase64String(
            "UklGRkYBAABXRUJQVlA4WAoAAAASAAAACQAABwAAQU5JTQYAAAAAAAAAAgBBTk1GWgAAAAAAAAAAAAUAAAUAAB4AAANBTFBIDAAA" +
            "AAEPMP8REWJ8IvofPlZQOCAuAAAAkAEAnQEqBgAGAAJAOCWgAnS6AAOYAP7vKUfxbSOhU6v/uDj/sHH/YOP3TAAAAEFOTUZYAAAA" +
            "AQAAAAAABAAABQAAMgAAAkFMUEgMAAAAAQ8weBERYj4i+h8+VlA4ICwAAADwAQCdASoFAAYAAkA4JaACdLoB+AAF9AAA2m/8WcjE" +
            "dnm/+sr+Tj8nH9swAEFOTUZYAAAAAQAAAAAABQAABQAARgAAAkFMUEgMAAAAAQ8wyBERYnwi+h8+VlA4ICwAAACQAQCdASoGAAYA" +
            "AkA4JaACdLoAA5gA/vD6K/9g7/9B3/6Dv9qv9CbHtMAAAA==");
        var expected = new[]
        {
            Convert.FromBase64String(
                "3R4hAN0eIQDdHiEA3R4hAN0eIQDdHiEAAAAAAAAAAAAAAAAAAAAAAN0eIQDdHiH/3R4h/90eIf/dHiH/3R4h/wAAAAAAAAAAAAAA" +
                "AAAAAADdHiEA3R4h/90eIf/dHiH/3R4h/90eIf8AAAAAAAAAAAAAAAAAAAAA3R4hAN0eIf/dHiH/3R4h/90eIf/dHiH/AAAAAAAA" +
                "AAAAAAAAAAAAAN0eIQDdHiH/3R4h/90eIf/dHiH/3R4h/wAAAAAAAAAAAAAAAAAAAADdHiEA3R4h/90eIf/dHiH/3R4h/90eIf8A" +
                "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA" +
                "AAAAAAAAAAAAAAAAAAAAAAAAAAA="),
            Convert.FromBase64String(
                "AAAAAAAAAAAbyTwAG8k8ABvJPAAbyTwAHcg8AAAAAAAAAAAAAAAAAAAAAAAAAAAAG8k8eBvJPHgbyTx4G8k8eB3IPHgAAAAAAAAA" +
                "AAAAAAAAAAAAAAAAABvJPHgbyTx4G8k8eBvJPHgdyDx4AAAAAAAAAAAAAAAAAAAAAAAAAAAbyTx4G8k8eBvJPHgdyDx4Hcg8eAAA" +
                "AAAAAAAAAAAAAAAAAAAAAAAAHcg8eB3IPHgdyDx4Hcg8eB/HPHgAAAAAAAAAAAAAAAAAAAAAAAAAAB3IPHgdyDx4Hcg8eB3IPHgf" +
                "xzx4AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA" +
                "AAAAAAAAAAAAAAAAAAAAAAAAAAA="),
            Convert.FromBase64String(
                "AAAAAAAAAAAnPdkAJz3ZACc92QAnPdkAKDzZACg82QAAAAAAAAAAAAAAAAAAAAAAJz3ZACc92cgnPdnIJz3ZyCg82cgoPNnIAAAA" +
                "AAAAAAAAAAAAAAAAACc92QAnPdnIJz3ZyCc92cgoPNnIKDzZyAAAAAAAAAAAAAAAAAAAAAAnPdkAJz3ZyCc92cgoPNnIKDzZyCg8" +
                "2cgAAAAAAAAAAAAAAAAAAAAAKDzZACg82cgoPNnIKDzZyCo72cgqO9nIAAAAAAAAAAAAAAAAAAAAACg82QAoPNnIKDzZyCg82cgq" +
                "O9nIKjvZyAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA" +
                "AAAAAAAAAAAAAAAAAAAAAAAAAAA="),
        };

        var codec = new WebPCodec();
        using var reader = codec.OpenFrames(data);
        Assert.Equal(3, reader.FrameCount);
        Assert.Equal(2, reader.LoopCount);

        for (var i = 0; i < expected.Length; i++)
        {
            var frame = reader.DecodeFrame(i);
            Assert.Equal(expected[i], frame.GetPixelSpan().ToArray());
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [DisplayName("WebP ALPH 原始压缩支持四种滤波还原")]
    public void ApplyAlphaFilters(Int32 filter)
    {
        var webp = Convert.FromBase64String(
            "UklGRroAAABXRUJQVlA4WAoAAAAQAAAADwAACwAAQUxQSDAAAAABFyAQSPL3mW+NiAgHRLFt4/pLUX6f30cUS//WRIeI/k9ADXh0" +
            "Uu0VW+e1NFA4yR9WUDggZAAAAHACAJ0BKhAADAABQCYlsAJ0TJnYxnsQeSeEqAAA/vAlqM29w4lbQ2CQX/g1+ZtcFn79Zvo1Upda" +
            "1kmX/+1/4RKP5zecqS//t/slPT8+3FP/VTmUEhNubn5jk08O9nrHbNAAAAA=");
        const Int32 width = 16;
        const Int32 height = 12;
        var alpha = new Byte[width * height];
        var filtered = new Byte[alpha.Length];
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                var index = y * width + x;
                alpha[index] = (Byte)((x * 13 + y * 41) & 0xFF);

                var predictor = 0;
                if (filter == 1)
                    predictor = x > 0 ? alpha[index - 1] : 0;
                else if (filter == 2)
                    predictor = y > 0 ? alpha[index - width] : 0;
                else if (filter == 3 && x > 0 && y > 0)
                    predictor = Math.Max(0, Math.Min(255, alpha[index - 1] + alpha[index - width] - alpha[index - width - 1]));
                else if (filter == 3 && x > 0)
                    predictor = alpha[index - 1];
                else if (filter == 3 && y > 0)
                    predictor = alpha[index - width];

                filtered[index] = (Byte)(alpha[index] - predictor);
            }
        }

        var payload = new Byte[filtered.Length + 1];
        payload[0] = (Byte)(filter << 2);
        filtered.CopyTo(payload, 1);

        var data = ReplaceAlpha(webp, payload);
        var frame = new WebPCodec().Decode(data);

        Assert.Equal(width, frame.Width);
        Assert.Equal(height, frame.Height);
        for (var y = 0; y < height; y++)
        {
            var row = frame.GetRowSpan(y);
            for (var x = 0; x < width; x++) Assert.Equal(alpha[y * width + x], row[x * 4 + 3]);
        }
    }

    private static Byte[] ReplaceAlpha(Byte[] webp, Byte[] alpha)
    {
        using var body = new MemoryStream();
        var position = 12;
        while (position + 8 <= webp.Length)
        {
            var length = webp[position + 4] | webp[position + 5] << 8 | webp[position + 6] << 16 | webp[position + 7] << 24;
            var total = 8 + length + (length & 1);
            var id = System.Text.Encoding.ASCII.GetString(webp, position, 4);
            if (id == "VP8 ")
            {
                body.Write("ALPH"u8);
                body.Write(BitConverter.GetBytes(alpha.Length));
                body.Write(alpha);
                if ((alpha.Length & 1) != 0) body.WriteByte(0);
            }
            if (id != "ALPH") body.Write(webp, position, total);
            position += total;
        }

        using var output = new MemoryStream();
        output.Write("RIFF"u8);
        output.Write(BitConverter.GetBytes((Int32)body.Length + 4));
        output.Write("WEBP"u8);
        body.Position = 0;
        body.CopyTo(output);

        return output.ToArray();
    }
}
