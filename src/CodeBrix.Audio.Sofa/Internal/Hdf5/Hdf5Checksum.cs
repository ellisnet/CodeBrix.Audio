using System;

namespace CodeBrix.Audio.Sofa.Internal.Hdf5;

/// <summary>
/// The two checksums the HDF5 format uses: Bob Jenkins' lookup3 "hashlittle" (a public-domain
/// algorithm) for version-2 metadata structures and link/attribute name hashes, and the
/// Fletcher-32 checksum the Fletcher32 filter stores at the end of each chunk.
/// </summary>
internal static class Hdf5Checksum
{
    /// <summary>Jenkins lookup3 hashlittle over <paramref name="data"/>, initial value 0.</summary>
    internal static uint Lookup3(ReadOnlySpan<byte> data, uint initialValue = 0)
    {
        int length = data.Length;
        uint a = 0xDEADBEEFu + (uint)length + initialValue;
        uint b = a;
        uint c = a;
        int k = 0;
        while (length > 12)
        {
            a += (uint)(data[k] | (data[k + 1] << 8) | (data[k + 2] << 16) | (data[k + 3] << 24));
            b += (uint)(data[k + 4] | (data[k + 5] << 8) | (data[k + 6] << 16) | (data[k + 7] << 24));
            c += (uint)(data[k + 8] | (data[k + 9] << 8) | (data[k + 10] << 16) | (data[k + 11] << 24));
            Mix(ref a, ref b, ref c);
            length -= 12;
            k += 12;
        }
        switch (length)
        {
            case 12: c += (uint)data[k + 11] << 24; goto case 11;
            case 11: c += (uint)data[k + 10] << 16; goto case 10;
            case 10: c += (uint)data[k + 9] << 8; goto case 9;
            case 9: c += data[k + 8]; goto case 8;
            case 8: b += (uint)data[k + 7] << 24; goto case 7;
            case 7: b += (uint)data[k + 6] << 16; goto case 6;
            case 6: b += (uint)data[k + 5] << 8; goto case 5;
            case 5: b += data[k + 4]; goto case 4;
            case 4: a += (uint)data[k + 3] << 24; goto case 3;
            case 3: a += (uint)data[k + 2] << 16; goto case 2;
            case 2: a += (uint)data[k + 1] << 8; goto case 1;
            case 1: a += data[k]; break;
            case 0: return c;
        }
        Final(ref a, ref b, ref c);
        return c;
    }

    private static uint Rot(uint x, int k) => (x << k) | (x >> (32 - k));

    private static void Mix(ref uint a, ref uint b, ref uint c)
    {
        a -= c; a ^= Rot(c, 4); c += b;
        b -= a; b ^= Rot(a, 6); a += c;
        c -= b; c ^= Rot(b, 8); b += a;
        a -= c; a ^= Rot(c, 16); c += b;
        b -= a; b ^= Rot(a, 19); a += c;
        c -= b; c ^= Rot(b, 4); b += a;
    }

    private static void Final(ref uint a, ref uint b, ref uint c)
    {
        c ^= b; c -= Rot(b, 14);
        a ^= c; a -= Rot(c, 11);
        b ^= a; b -= Rot(a, 25);
        c ^= b; c -= Rot(b, 16);
        a ^= c; a -= Rot(c, 4);
        b ^= a; b -= Rot(a, 14);
        c ^= b; c -= Rot(b, 24);
    }

    /// <summary>
    /// Fletcher-32 over the data read as big-endian 16-bit words (an odd final byte is the high
    /// byte of a last word), sums kept modulo 65535; the result is (sum2 &lt;&lt; 16) | sum1.
    /// </summary>
    internal static uint Fletcher32(ReadOnlySpan<byte> data)
    {
        ulong sum1 = 0;
        ulong sum2 = 0;
        int words = data.Length / 2;
        int i = 0;
        while (words > 0)
        {
            int block = Math.Min(words, 360);
            words -= block;
            for (int w = 0; w < block; w++)
            {
                sum1 += (ulong)((data[i] << 8) | data[i + 1]);
                sum2 += sum1;
                i += 2;
            }
            sum1 = (sum1 & 0xFFFF) + (sum1 >> 16);
            sum2 = (sum2 & 0xFFFF) + (sum2 >> 16);
        }
        if ((data.Length & 1) != 0)
        {
            sum1 += (ulong)(data[i] << 8);
            sum2 += sum1;
            sum1 = (sum1 & 0xFFFF) + (sum1 >> 16);
            sum2 = (sum2 & 0xFFFF) + (sum2 >> 16);
        }
        sum1 = (sum1 & 0xFFFF) + (sum1 >> 16);
        sum2 = (sum2 & 0xFFFF) + (sum2 >> 16);
        return (uint)((sum2 << 16) | sum1);
    }

    /// <summary>Checks a stored little-endian lookup3 checksum that follows <paramref name="length"/> bytes at <paramref name="start"/>.</summary>
    internal static void Verify(byte[] data, int start, int length, string context)
    {
        if (start < 0 || length < 0 || (long)start + length + 4 > data.Length)
        {
            throw new SofaHdf5FormatException("HDF5 structure is truncated before its checksum: " + context);
        }
        uint computed = Lookup3(new ReadOnlySpan<byte>(data, start, length));
        int p = start + length;
        uint stored = (uint)(data[p] | (data[p + 1] << 8) | (data[p + 2] << 16) | (data[p + 3] << 24));
        if (computed != stored)
        {
            throw new SofaHdf5FormatException("HDF5 checksum mismatch (the file is damaged): " + context);
        }
    }
}
