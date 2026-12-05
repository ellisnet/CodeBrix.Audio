using System;
using System.Numerics;
using System.Runtime.InteropServices;

namespace CodeBrix.Audio.Sofa.Internal.Rendering;

/// <summary>
/// The vectorised inner loops (System.Numerics.Vector of float). Every length passed here is a
/// multiple of <see cref="PreparedHrirSet.Padding"/> (16), which is a multiple of every
/// <see cref="Vector{T}.Count"/> the runtime uses for float, so there are no scalar tails.
/// </summary>
internal static class Kernels
{
    /// <summary><c>target += scale * source</c>.</summary>
    internal static void AddScaled(ReadOnlySpan<float> source, float scale, Span<float> target)
    {
        ReadOnlySpan<Vector<float>> s = MemoryMarshal.Cast<float, Vector<float>>(source);
        Span<Vector<float>> t = MemoryMarshal.Cast<float, Vector<float>>(target);
        Vector<float> k = new Vector<float>(scale);
        for (int i = 0; i < s.Length; i++)
        {
            t[i] += s[i] * k;
        }
        for (int i = s.Length * Vector<float>.Count; i < source.Length; i++)
        {
            target[i] += scale * source[i];
        }
    }

    /// <summary>The dot products of one signal window with two filters.</summary>
    internal static void Dot2(ReadOnlySpan<float> window, ReadOnlySpan<float> a, ReadOnlySpan<float> b, out float da, out float db)
    {
        int width = Vector<float>.Count;
        Vector<float> sa = Vector<float>.Zero;
        Vector<float> sb = Vector<float>.Zero;
        ReadOnlySpan<Vector<float>> va = MemoryMarshal.Cast<float, Vector<float>>(a);
        ReadOnlySpan<Vector<float>> vb = MemoryMarshal.Cast<float, Vector<float>>(b);
        for (int i = 0; i < va.Length; i++)
        {
            Vector<float> x = new Vector<float>(window.Slice(i * width, width));
            sa += x * va[i];
            sb += x * vb[i];
        }
        da = Vector.Sum(sa);
        db = Vector.Sum(sb);
    }

    /// <summary>The dot products of one signal window with four filters.</summary>
    internal static void Dot4(ReadOnlySpan<float> window, ReadOnlySpan<float> a, ReadOnlySpan<float> b, ReadOnlySpan<float> c, ReadOnlySpan<float> d,
        out float da, out float db, out float dc, out float dd)
    {
        int width = Vector<float>.Count;
        Vector<float> sa = Vector<float>.Zero;
        Vector<float> sb = Vector<float>.Zero;
        Vector<float> sc = Vector<float>.Zero;
        Vector<float> sd = Vector<float>.Zero;
        ReadOnlySpan<Vector<float>> va = MemoryMarshal.Cast<float, Vector<float>>(a);
        ReadOnlySpan<Vector<float>> vb = MemoryMarshal.Cast<float, Vector<float>>(b);
        ReadOnlySpan<Vector<float>> vc = MemoryMarshal.Cast<float, Vector<float>>(c);
        ReadOnlySpan<Vector<float>> vd = MemoryMarshal.Cast<float, Vector<float>>(d);
        for (int i = 0; i < va.Length; i++)
        {
            Vector<float> x = new Vector<float>(window.Slice(i * width, width));
            sa += x * va[i];
            sb += x * vb[i];
            sc += x * vc[i];
            sd += x * vd[i];
        }
        da = Vector.Sum(sa);
        db = Vector.Sum(sb);
        dc = Vector.Sum(sc);
        dd = Vector.Sum(sd);
    }

    /// <summary>Planar complex multiply-accumulate: <c>(accRe + i accIm) += (xRe + i xIm) * (hRe + i hIm)</c>.</summary>
    internal static void ComplexMultiplyAdd(ReadOnlySpan<float> xRe, ReadOnlySpan<float> xIm, ReadOnlySpan<float> hRe, ReadOnlySpan<float> hIm,
        Span<float> accRe, Span<float> accIm)
    {
        ReadOnlySpan<Vector<float>> xr = MemoryMarshal.Cast<float, Vector<float>>(xRe);
        ReadOnlySpan<Vector<float>> xi = MemoryMarshal.Cast<float, Vector<float>>(xIm);
        ReadOnlySpan<Vector<float>> hr = MemoryMarshal.Cast<float, Vector<float>>(hRe);
        ReadOnlySpan<Vector<float>> hi = MemoryMarshal.Cast<float, Vector<float>>(hIm);
        Span<Vector<float>> ar = MemoryMarshal.Cast<float, Vector<float>>(accRe);
        Span<Vector<float>> ai = MemoryMarshal.Cast<float, Vector<float>>(accIm);
        for (int i = 0; i < xr.Length; i++)
        {
            ar[i] += xr[i] * hr[i] - xi[i] * hi[i];
            ai[i] += xr[i] * hi[i] + xi[i] * hr[i];
        }
    }
}
