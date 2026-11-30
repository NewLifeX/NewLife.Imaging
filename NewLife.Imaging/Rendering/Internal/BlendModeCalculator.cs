namespace NewLife.Imaging.Rendering.Internal;

/// <summary>混合模式计算，遵循 W3C Compositing and Blending Level 1</summary>
internal static class BlendModeCalculator
{
    #region 合成
    /// <summary>按混合模式合成源色与目标色，输入输出均为 0~1 直通 Alpha</summary>
    /// <param name="mode">混合模式</param>
    /// <param name="sr">源红</param>
    /// <param name="sg">源绿</param>
    /// <param name="sb">源蓝</param>
    /// <param name="sa">源 Alpha</param>
    /// <param name="dr">目标红</param>
    /// <param name="dg">目标绿</param>
    /// <param name="db">目标蓝</param>
    /// <param name="da">目标 Alpha</param>
    /// <param name="rr">结果红</param>
    /// <param name="rg">结果绿</param>
    /// <param name="rb">结果蓝</param>
    /// <param name="ra">结果 Alpha</param>
    public static void Blend(RenderBlendMode mode, Double sr, Double sg, Double sb, Double sa, Double dr, Double dg, Double db, Double da, out Double rr, out Double rg, out Double rb, out Double ra)
    {
        if (mode <= RenderBlendMode.Plus)
        {
            BlendPorterDuff(mode, sr, sg, sb, sa, dr, dg, db, da, out rr, out rg, out rb, out ra);

            return;
        }

        var ao = sa + da * (1 - sa);
        if (ao <= 0)
        {
            rr = rg = rb = ra = 0;

            return;
        }

        Double br, bg, bb;
        if (mode <= RenderBlendMode.Exclusion)
        {
            br = BlendChannel(mode, dr, sr);
            bg = BlendChannel(mode, dg, sg);
            bb = BlendChannel(mode, db, sb);
        }
        else
        {
            BlendNonSeparable(mode, sr, sg, sb, dr, dg, db, out br, out bg, out bb);
        }

        rr = (sa * (1 - da) * sr + sa * da * br + (1 - sa) * da * dr) / ao;
        rg = (sa * (1 - da) * sg + sa * da * bg + (1 - sa) * da * dg) / ao;
        rb = (sa * (1 - da) * sb + sa * da * bb + (1 - sa) * da * db) / ao;
        ra = ao;

        Clamp(ref rr);
        Clamp(ref rg);
        Clamp(ref rb);
    }

    private static void BlendPorterDuff(RenderBlendMode mode, Double sr, Double sg, Double sb, Double sa, Double dr, Double dg, Double db, Double da, out Double rr, out Double rg, out Double rb, out Double ra)
    {
        Double fa;
        Double fb;
        switch (mode)
        {
            case RenderBlendMode.Source:
                fa = 1;
                fb = 0;
                break;
            case RenderBlendMode.Clear:
                fa = 0;
                fb = 0;
                break;
            case RenderBlendMode.SrcIn:
                fa = da;
                fb = 0;
                break;
            case RenderBlendMode.SrcOut:
                fa = 1 - da;
                fb = 0;
                break;
            case RenderBlendMode.SrcATop:
                fa = da;
                fb = 1 - sa;
                break;
            case RenderBlendMode.Destination:
                fa = 0;
                fb = 1;
                break;
            case RenderBlendMode.DestIn:
                fa = 0;
                fb = sa;
                break;
            case RenderBlendMode.DestOut:
                fa = 0;
                fb = 1 - sa;
                break;
            case RenderBlendMode.DestATop:
                fa = 1 - da;
                fb = sa;
                break;
            case RenderBlendMode.DestOver:
                fa = 1 - da;
                fb = 1;
                break;
            case RenderBlendMode.Xor:
                fa = 1 - da;
                fb = 1 - sa;
                break;
            case RenderBlendMode.Plus:
                fa = 1;
                fb = 1;
                break;
            default:
                fa = 1;
                fb = 1 - sa;
                break;
        }

        var ao = sa * fa + da * fb;
        if (ao <= 0)
        {
            rr = rg = rb = ra = 0;

            return;
        }

        // 合成结果先按预乘颜色钳制到 1，再按钳制后的 Alpha 还原为直通颜色
        var aoOut = ao > 1 ? 1 : ao;
        rr = Math.Min(1, sr * sa * fa + dr * da * fb) / aoOut;
        rg = Math.Min(1, sg * sa * fa + dg * da * fb) / aoOut;
        rb = Math.Min(1, sb * sa * fa + db * da * fb) / aoOut;
        ra = aoOut;

        Clamp(ref rr);
        Clamp(ref rg);
        Clamp(ref rb);
        Clamp(ref ra);
    }
    #endregion

    #region 可分离通道
    private static Double BlendChannel(RenderBlendMode mode, Double cb, Double cs)
    {
        switch (mode)
        {
            case RenderBlendMode.Multiply:
                return cb * cs;

            case RenderBlendMode.Screen:
                return cb + cs - cb * cs;

            case RenderBlendMode.Overlay:
                return HardLight(cs, cb);

            case RenderBlendMode.Darken:
                return Math.Min(cb, cs);

            case RenderBlendMode.Lighten:
                return Math.Max(cb, cs);

            case RenderBlendMode.ColorDodge:
                if (cb <= 0) return 0;
                if (cs >= 1) return 1;

                return Math.Min(1, cb / (1 - cs));

            case RenderBlendMode.ColorBurn:
                if (cb >= 1) return 1;
                if (cs <= 0) return 0;

                return 1 - Math.Min(1, (1 - cb) / cs);

            case RenderBlendMode.HardLight:
                return HardLight(cb, cs);

            case RenderBlendMode.SoftLight:
                if (cs <= 0.5)
                    return cb - (1 - 2 * cs) * cb * (1 - cb);

                var d = cb <= 0.25 ? ((16 * cb - 12) * cb + 4) * cb : Math.Sqrt(cb);

                return cb + (2 * cs - 1) * (d - cb);

            case RenderBlendMode.Difference:
                return Math.Abs(cb - cs);

            case RenderBlendMode.Exclusion:
                return cb + cs - 2 * cb * cs;

            default:
                return cs;
        }
    }

    private static Double HardLight(Double cb, Double cs)
    {
        if (cs <= 0.5) return cb * 2 * cs;

        var sc = 2 * cs - 1;

        return cb + sc - cb * sc;
    }
    #endregion

    #region 不可分离通道
    private static void BlendNonSeparable(RenderBlendMode mode, Double sr, Double sg, Double sb, Double dr, Double dg, Double db, out Double br, out Double bg, out Double bb)
    {
        switch (mode)
        {
            case RenderBlendMode.Hue:
                SetSat(ref sr, ref sg, ref sb, Sat(dr, dg, db));
                SetLum(ref sr, ref sg, ref sb, Lum(dr, dg, db));
                break;

            case RenderBlendMode.Saturation:
                var lumB = Lum(dr, dg, db);
                SetSat(ref dr, ref dg, ref db, Sat(sr, sg, sb));
                SetLum(ref dr, ref dg, ref db, lumB);
                sr = dr;
                sg = dg;
                sb = db;
                break;

            case RenderBlendMode.Color:
                SetLum(ref sr, ref sg, ref sb, Lum(dr, dg, db));
                break;

            case RenderBlendMode.Luminosity:
                SetLum(ref dr, ref dg, ref db, Lum(sr, sg, sb));
                sr = dr;
                sg = dg;
                sb = db;
                break;
        }

        br = sr;
        bg = sg;
        bb = sb;
    }

    private static Double Lum(Double r, Double g, Double b) => 0.3 * r + 0.59 * g + 0.11 * b;

    private static Double Sat(Double r, Double g, Double b) => Math.Max(Math.Max(r, g), b) - Math.Min(Math.Min(r, g), b);

    private static void SetLum(ref Double r, ref Double g, ref Double b, Double lum)
    {
        var d = lum - Lum(r, g, b);
        r += d;
        g += d;
        b += d;

        var l = Lum(r, g, b);
        var n = Math.Min(Math.Min(r, g), b);
        var x = Math.Max(Math.Max(r, g), b);
        if (n < 0 && l - n > 0)
        {
            r = l + (r - l) * l / (l - n);
            g = l + (g - l) * l / (l - n);
            b = l + (b - l) * l / (l - n);
        }
        if (x > 1 && x - l > 0)
        {
            r = l + (r - l) * (1 - l) / (x - l);
            g = l + (g - l) * (1 - l) / (x - l);
            b = l + (b - l) * (1 - l) / (x - l);
        }

        Clamp(ref r);
        Clamp(ref g);
        Clamp(ref b);
    }

    private static void SetSat(ref Double r, ref Double g, ref Double b, Double sat)
    {
        var min = Math.Min(Math.Min(r, g), b);
        var max = Math.Max(Math.Max(r, g), b);
        var mid = r + g + b - min - max;

        if (max > min)
        {
            mid = (mid - min) * sat / (max - min);
            max = sat;
        }
        else
        {
            mid = 0;
            max = 0;
        }
        min = 0;

        // 按原通道的相对大小写回
        if (r <= g && r <= b)
        {
            r = min;
            if (g <= b) { g = mid; b = max; }
            else { g = max; b = mid; }
        }
        else if (g <= r && g <= b)
        {
            g = min;
            if (r <= b) { r = mid; b = max; }
            else { r = max; b = mid; }
        }
        else
        {
            b = min;
            if (r <= g) { r = mid; g = max; }
            else { r = max; g = mid; }
        }
    }

    private static void Clamp(ref Double value)
    {
        if (value < 0) value = 0;
        if (value > 1) value = 1;
    }
    #endregion
}
