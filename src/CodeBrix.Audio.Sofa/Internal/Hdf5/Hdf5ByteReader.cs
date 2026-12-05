using System;

namespace CodeBrix.Audio.Sofa.Internal.Hdf5;

/// <summary>
/// A bounds-checked little-endian cursor over a block of metadata bytes. Every read checks the
/// remaining length first and throws <see cref="SofaHdf5FormatException"/> naming the structure
/// being decoded, so a truncated or corrupt structure can never read past its block.
/// </summary>
internal sealed class Hdf5ByteReader
{
    private readonly byte[] _data;
    private readonly int _start;
    private readonly int _end;
    private readonly string _context;
    private readonly int _offsetSize;
    private readonly int _lengthSize;

    internal Hdf5ByteReader(byte[] data, int offsetSize, int lengthSize, string context)
        : this(data, 0, data.Length, offsetSize, lengthSize, context)
    {
    }

    internal Hdf5ByteReader(byte[] data, int start, int length, int offsetSize, int lengthSize, string context)
    {
        if (start < 0 || length < 0 || start > data.Length - length)
        {
            throw new SofaHdf5FormatException("HDF5 structure is truncated: " + context);
        }
        _data = data;
        _start = start;
        _end = start + length;
        _offsetSize = offsetSize;
        _lengthSize = lengthSize;
        _context = context;
        Position = start;
    }

    /// <summary>Absolute index into the underlying array.</summary>
    internal int Position { get; set; }

    /// <summary>Bytes consumed since the start of this reader's window.</summary>
    internal int Consumed => Position - _start;

    internal int Remaining => _end - Position;

    internal byte[] Data => _data;

    internal string Context => _context;

    internal int OffsetSize => _offsetSize;

    internal int LengthSize => _lengthSize;

    internal void Require(long count)
    {
        if (count < 0 || count > Remaining)
        {
            throw new SofaHdf5FormatException("HDF5 structure is truncated: " + _context);
        }
    }

    internal void Skip(long count)
    {
        Require(count);
        Position += (int)count;
    }

    internal byte U8()
    {
        Require(1);
        return _data[Position++];
    }

    internal ushort U16()
    {
        Require(2);
        ushort value = (ushort)(_data[Position] | (_data[Position + 1] << 8));
        Position += 2;
        return value;
    }

    internal uint U32()
    {
        Require(4);
        uint value = (uint)(_data[Position] | (_data[Position + 1] << 8) | (_data[Position + 2] << 16) | (_data[Position + 3] << 24));
        Position += 4;
        return value;
    }

    internal ulong U64()
    {
        return UVar(8);
    }

    /// <summary>Reads an unsigned little-endian integer of 1 to 8 bytes.</summary>
    internal ulong UVar(int size)
    {
        if (size < 1 || size > 8)
        {
            throw new SofaHdf5FormatException("HDF5 structure has an invalid integer width " + size + ": " + _context);
        }
        Require(size);
        ulong value = 0;
        for (int i = 0; i < size; i++)
        {
            value |= (ulong)_data[Position + i] << (8 * i);
        }
        Position += size;
        return value;
    }

    /// <summary>Reads an address ("Size of Offsets" bytes); the undefined address comes back as <see cref="Hdf5File.UndefinedAddress"/>.</summary>
    internal ulong Offset()
    {
        ulong value = UVar(_offsetSize);
        if (IsUndefined(value, _offsetSize))
        {
            return Hdf5File.UndefinedAddress;
        }
        return value;
    }

    /// <summary>Reads a length ("Size of Lengths" bytes).</summary>
    internal ulong Length()
    {
        ulong value = UVar(_lengthSize);
        if (IsUndefined(value, _lengthSize))
        {
            return Hdf5File.UndefinedAddress;
        }
        return value;
    }

    internal byte[] Bytes(long count)
    {
        Require(count);
        byte[] result = new byte[count];
        Buffer.BlockCopy(_data, Position, result, 0, (int)count);
        Position += (int)count;
        return result;
    }

    internal bool Signature(string signature)
    {
        Require(signature.Length);
        for (int i = 0; i < signature.Length; i++)
        {
            if (_data[Position + i] != (byte)signature[i])
            {
                return false;
            }
        }
        Position += signature.Length;
        return true;
    }

    internal void ExpectSignature(string signature)
    {
        if (!Signature(signature))
        {
            throw new SofaHdf5FormatException("HDF5 structure does not start with the expected signature \"" + signature + "\": " + _context);
        }
    }

    /// <summary>Moves to the next multiple of <paramref name="alignment"/>, measured from the window start.</summary>
    internal void AlignFromStart(int alignment)
    {
        int consumed = Consumed;
        int padded = (consumed + alignment - 1) / alignment * alignment;
        Skip(padded - consumed);
    }

    internal static bool IsUndefined(ulong value, int size)
    {
        ulong allOnes = size >= 8 ? ulong.MaxValue : (1UL << (8 * size)) - 1;
        return value == allOnes;
    }

    /// <summary>The fewest bytes that can hold <paramref name="value"/> (at least 1).</summary>
    internal static int BytesNeeded(ulong value)
    {
        int bytes = 1;
        while (bytes < 8 && (value >> (8 * bytes)) != 0)
        {
            bytes++;
        }
        return bytes;
    }
}
