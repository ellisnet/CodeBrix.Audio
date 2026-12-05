using System;
using System.Collections.Generic;
using System.Text;

namespace CodeBrix.Audio.Sofa.Tests.Fixtures;

/// <summary>A growable little-endian byte buffer with in-place patching, for the test HDF5 writer.</summary>
internal sealed class TestByteBuffer
{
    private readonly List<byte> _bytes = new();

    internal long Length => _bytes.Count;

    internal void U8(int value) => _bytes.Add((byte)value);

    internal void U16(int value)
    {
        U8(value & 0xFF);
        U8((value >> 8) & 0xFF);
    }

    internal void U32(uint value)
    {
        for (int i = 0; i < 4; i++)
        {
            U8((int)((value >> (8 * i)) & 0xFF));
        }
    }

    internal void U64(ulong value)
    {
        for (int i = 0; i < 8; i++)
        {
            U8((int)((value >> (8 * i)) & 0xFF));
        }
    }

    internal void Bytes(byte[] data) => _bytes.AddRange(data);

    internal void Ascii(string text) => _bytes.AddRange(Encoding.ASCII.GetBytes(text));

    internal void Zeros(long count)
    {
        for (long i = 0; i < count; i++)
        {
            _bytes.Add(0);
        }
    }

    /// <summary>Pads with zeros to a multiple of <paramref name="alignment"/> measured from <paramref name="start"/>.</summary>
    internal void PadFrom(long start, int alignment)
    {
        while ((Length - start) % alignment != 0)
        {
            _bytes.Add(0);
        }
    }

    internal void PatchU32(long position, uint value)
    {
        for (int i = 0; i < 4; i++)
        {
            _bytes[(int)position + i] = (byte)((value >> (8 * i)) & 0xFF);
        }
    }

    internal void PatchU64(long position, ulong value)
    {
        for (int i = 0; i < 8; i++)
        {
            _bytes[(int)position + i] = (byte)((value >> (8 * i)) & 0xFF);
        }
    }

    internal void PatchBytes(long position, byte[] data)
    {
        for (int i = 0; i < data.Length; i++)
        {
            _bytes[(int)position + i] = data[i];
        }
    }

    internal byte[] Slice(long start, long length)
    {
        byte[] result = new byte[length];
        _bytes.CopyTo((int)start, result, 0, (int)length);
        return result;
    }

    internal byte[] ToArray() => _bytes.ToArray();

    /// <summary>Appends a little-endian lookup3 checksum of the bytes from <paramref name="start"/> to here.</summary>
    internal void Checksum(long start) => U32(TestChecksum(Slice(start, Length - start)));

    internal static uint TestChecksum(byte[] data) => CodeBrix.Audio.Sofa.Internal.Hdf5.Hdf5Checksum.Lookup3(data);

    /// <summary>Same as <see cref="Checksum(long)"/> but for data built elsewhere.</summary>
    internal static byte[] WithChecksum(byte[] data)
    {
        byte[] result = new byte[data.Length + 4];
        Array.Copy(data, result, data.Length);
        uint sum = TestChecksum(data);
        for (int i = 0; i < 4; i++)
        {
            result[data.Length + i] = (byte)((sum >> (8 * i)) & 0xFF);
        }
        return result;
    }
}
