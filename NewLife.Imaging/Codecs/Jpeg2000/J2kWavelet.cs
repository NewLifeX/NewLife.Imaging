namespace NewLife.Imaging.Codecs.Jpeg2000;

/// <summary>JPEG 2000 一维小波变换</summary>
/// <remarks>
/// 5/3 可逆提升与 9/7 不可逆提升；输入输出布局对齐 OpenJPEG：
/// 正变换输入交织样本、输出 [低通 | 高通] 紧凑布局；反变换反之。
/// </remarks>
internal static class J2kWavelet
{
    private const Double Alpha = 1.586134342;
    private const Double Beta = 0.052980118;
    private const Double Gamma = 0.882911075;
    private const Double Delta = 0.443506852;
    private const Double K = 1.230174105;
    private const Double C13318 = 1.625732422;

    /// <summary>正向 5/3 变换</summary>
    public static void Forward53(Int32[] a, Int32 sn, Int32 dn, Int32 cas)
    {
        var work = new Int32[sn + dn];
        Array.Copy(a, work, sn + dn);

        Int32 Low(Int32 i) => work[2 * i + cas];
        Int32 High(Int32 i) => work[2 * i + 1 - cas];
        Int32 LowAt(Int32 i) => i < 0 ? Low(0) : i >= sn ? Low(sn - 1) : Low(i);
        Int32 HighAt(Int32 i) => i < 0 ? High(0) : i >= dn ? High(dn - 1) : High(i);
        void SetLow(Int32 i, Int32 value) => work[2 * i + cas] = value;
        void SetHigh(Int32 i, Int32 value) => work[2 * i + 1 - cas] = value;

        if (cas == 0)
        {
            if (!(dn > 0 || sn > 1))
            {
                Array.Copy(work, a, sn + dn);
                return;
            }
            for (var i = 0; i < dn; i++) SetHigh(i, High(i) - ((LowAt(i) + LowAt(i + 1)) >> 1));
            for (var i = 0; i < sn; i++) SetLow(i, Low(i) + ((HighAt(i - 1) + HighAt(i) + 2) >> 2));
        }
        else
        {
            if (sn == 0 && dn == 1)
            {
                a[0] = work[0] * 2;
                return;
            }

            if (!(sn > 0 || dn > 1))
            {
                Array.Copy(work, a, sn + dn);
                return;
            }
            for (var i = 0; i < dn; i++) SetHigh(i, High(i) - ((LowAt(i) + LowAt(i - 1)) >> 1));
            for (var i = 0; i < sn; i++) SetLow(i, Low(i) + ((HighAt(i) + HighAt(i + 1) + 2) >> 2));
        }

        for (var i = 0; i < sn; i++) a[i] = work[2 * i + cas];
        for (var i = 0; i < dn; i++) a[sn + i] = work[2 * i + 1 - cas];
    }

    /// <summary>反向 5/3 变换</summary>
    public static void Inverse53(Int32[] a, Int32 sn, Int32 dn, Int32 cas)
    {
        var work = new Int32[sn + dn];
        for (var i = 0; i < sn; i++) work[2 * i + cas] = a[i];
        for (var i = 0; i < dn; i++) work[2 * i + 1 - cas] = a[sn + i];

        Int32 Low(Int32 i) => work[2 * i + cas];
        Int32 High(Int32 i) => work[2 * i + 1 - cas];
        Int32 LowAt(Int32 i) => i < 0 ? Low(0) : i >= sn ? Low(sn - 1) : Low(i);
        Int32 HighAt(Int32 i) => i < 0 ? High(0) : i >= dn ? High(dn - 1) : High(i);
        void SetLow(Int32 i, Int32 value) => work[2 * i + cas] = value;
        void SetHigh(Int32 i, Int32 value) => work[2 * i + 1 - cas] = value;

        if (cas == 0)
        {
            if (dn > 0 || sn > 1)
            {
                for (var i = 0; i < sn; i++) SetLow(i, Low(i) - ((HighAt(i - 1) + HighAt(i) + 2) >> 2));
                for (var i = 0; i < dn; i++) SetHigh(i, High(i) + ((LowAt(i) + LowAt(i + 1)) >> 1));
            }
        }
        else
        {
            if (sn == 0 && dn == 1)
            {
                SetHigh(0, High(0) / 2);
            }
            else if (sn > 0 || dn > 1)
            {
                for (var i = 0; i < sn; i++) SetLow(i, Low(i) - ((HighAt(i) + HighAt(i + 1) + 2) >> 2));
                for (var i = 0; i < dn; i++) SetHigh(i, High(i) + ((LowAt(i) + LowAt(i - 1)) >> 1));
            }
        }

        Array.Copy(work, a, sn + dn);
    }

    /// <summary>正向 9/7 变换</summary>
    public static void Forward97(Double[] a, Int32 sn, Int32 dn, Int32 cas)
    {
        var work = new Double[sn + dn];
        Array.Copy(a, work, sn + dn);

        Double Low(Int32 i) => work[2 * i + cas];
        Double High(Int32 i) => work[2 * i + 1 - cas];
        Double LowAt(Int32 i) => i < 0 ? Low(0) : i >= sn ? Low(sn - 1) : Low(i);
        Double HighAt(Int32 i) => i < 0 ? High(0) : i >= dn ? High(dn - 1) : High(i);
        void SetLow(Int32 i, Double value) => work[2 * i + cas] = value;
        void SetHigh(Int32 i, Double value) => work[2 * i + 1 - cas] = value;

        if (cas == 0)
        {
            if (!(dn > 0 || sn > 1))
            {
                Array.Copy(work, a, sn + dn);
                return;
            }
            for (var i = 0; i < dn; i++) SetHigh(i, High(i) - Alpha * (LowAt(i) + LowAt(i + 1)));
            for (var i = 0; i < sn; i++) SetLow(i, Low(i) - Beta * (HighAt(i - 1) + HighAt(i)));
            for (var i = 0; i < dn; i++) SetHigh(i, High(i) + Gamma * (LowAt(i) + LowAt(i + 1)));
            for (var i = 0; i < sn; i++) SetLow(i, Low(i) + Delta * (HighAt(i - 1) + HighAt(i)));
            for (var i = 0; i < dn; i++) SetHigh(i, High(i) * 0.615087052457);
            for (var i = 0; i < sn; i++) SetLow(i, Low(i) * 0.812893066116);
        }
        else
        {
            if (!(sn > 0 || dn > 1))
            {
                Array.Copy(work, a, sn + dn);
                return;
            }
            for (var i = 0; i < dn; i++) SetHigh(i, High(i) - Alpha * (LowAt(i) + LowAt(i - 1)));
            for (var i = 0; i < sn; i++) SetLow(i, Low(i) - Beta * (HighAt(i) + HighAt(i + 1)));
            for (var i = 0; i < dn; i++) SetHigh(i, High(i) + Gamma * (LowAt(i) + LowAt(i - 1)));
            for (var i = 0; i < sn; i++) SetLow(i, Low(i) + Delta * (HighAt(i) + HighAt(i + 1)));
            for (var i = 0; i < dn; i++) SetHigh(i, High(i) * 0.615087052457);
            for (var i = 0; i < sn; i++) SetLow(i, Low(i) * 0.812893066116);
        }

        for (var i = 0; i < sn; i++) a[i] = work[2 * i + cas];
        for (var i = 0; i < dn; i++) a[sn + i] = work[2 * i + 1 - cas];
    }

    /// <summary>反向 9/7 变换</summary>
    public static void Inverse97(Double[] a, Int32 sn, Int32 dn, Int32 cas)
    {
        if (cas == 0)
        {
            if (!(dn > 0 || sn > 1)) return;
        }
        else if (!(sn > 0 || dn > 1)) return;

        var aIndex = cas;
        var bIndex = 1 - cas;

        var work = new Double[sn + dn];
        for (var i = 0; i < sn; i++) work[2 * i + aIndex] = a[i];
        for (var i = 0; i < dn; i++) work[2 * i + bIndex] = a[sn + i];

        for (var i = 0; i < sn; i++) work[aIndex + 2 * i] *= K;
        for (var i = 0; i < dn; i++) work[bIndex + 2 * i] *= C13318;

        Lift97(work, bIndex, aIndex + 1, sn, Math.Min(sn, dn - aIndex), -Delta);
        Lift97(work, aIndex, bIndex + 1, dn, Math.Min(dn, sn - bIndex), -Gamma);
        Lift97(work, bIndex, aIndex + 1, sn, Math.Min(sn, dn - aIndex), Beta);
        Lift97(work, aIndex, bIndex + 1, dn, Math.Min(dn, sn - bIndex), Alpha);

        Array.Copy(work, a, sn + dn);
    }

    private static void Lift97(Double[] a, Int32 lIndex, Int32 wStart, Int32 k, Int32 m, Double c)
    {
        var prev = a[lIndex];
        var w = wStart;
        for (var i = 0; i < m; i++)
        {
            a[w - 1] += (prev + a[w]) * c;
            prev = a[w];
            w += 2;
        }

        if (m < k)
        {
            var value = 2 * c * prev;
            while (m < k)
            {
                a[w - 1] += value;
                w += 2;
                m++;
            }
        }
    }
}
