using System;
using System.Buffers.Binary;

namespace CodeBrix.Audio.Sofa.Internal.Hdf5;

/// <summary>The datatype classes of the HDF5 datatype message.</summary>
internal enum Hdf5TypeClass
{
    FixedPoint = 0,
    FloatingPoint = 1,
    Time = 2,
    String = 3,
    BitField = 4,
    Opaque = 5,
    Compound = 6,
    Reference = 7,
    Enumerated = 8,
    VariableLength = 9,
    Array = 10,
    Complex = 11,
}

/// <summary>
/// A decoded datatype message. Fixed-point, floating-point, fixed-length strings and
/// variable-length strings are decoded fully; every other class is recorded with its class and
/// size only, which is enough to skip it (netCDF's DIMENSION_LIST / REFERENCE_LIST attributes)
/// without failing. Converting values of such a type throws <see cref="SofaHdf5NotSupportedException"/>.
/// </summary>
internal sealed class Hdf5Datatype
{
    internal Hdf5TypeClass Class { get; private set; }

    internal int Version { get; private set; }

    internal int Size { get; private set; }

    internal bool BigEndian { get; private set; }

    internal bool Signed { get; private set; }

    /// <summary>Fixed-point / floating-point bit offset and precision.</summary>
    internal int BitOffset { get; private set; }

    internal int BitPrecision { get; private set; }

    /// <summary>True for IEEE-754 binary32/binary64 with the standard field layout.</summary>
    internal bool IsStandardIeee { get; private set; }

    /// <summary>String padding: 0 null-terminated, 1 null-padded, 2 space-padded.</summary>
    internal int StringPadding { get; private set; }

    /// <summary>Character set: 0 ASCII, 1 UTF-8.</summary>
    internal int CharacterSet { get; private set; }

    /// <summary>True for a variable-length string (class 9, type 1).</summary>
    internal bool IsVariableLengthString { get; private set; }

    internal string Describe()
    {
        switch (Class)
        {
            case Hdf5TypeClass.FixedPoint:
                return (Signed ? "int" : "uint") + (Size * 8) + (BigEndian ? "BE" : "LE");
            case Hdf5TypeClass.FloatingPoint:
                return "float" + (Size * 8) + (BigEndian ? "BE" : "LE");
            case Hdf5TypeClass.String:
                return "fixed string[" + Size + "]";
            case Hdf5TypeClass.VariableLength:
                return IsVariableLengthString ? "variable-length string" : "variable-length sequence";
            default:
                return Class.ToString() + " (" + Size + " bytes)";
        }
    }

    internal bool IsNumeric => (Class == Hdf5TypeClass.FixedPoint || Class == Hdf5TypeClass.FloatingPoint);

    internal bool IsString => Class == Hdf5TypeClass.String || IsVariableLengthString;

    internal static Hdf5Datatype Parse(Hdf5ByteReader reader, string where)
    {
        byte classAndVersion = reader.U8();
        int bits0 = reader.U8();
        int bits1 = reader.U8();
        int bits2 = reader.U8();
        int classBits = bits0 | (bits1 << 8) | (bits2 << 16);
        uint size = reader.U32();
        Hdf5Datatype type = new Hdf5Datatype
        {
            Class = (Hdf5TypeClass)(classAndVersion & 0x0F),
            Version = classAndVersion >> 4,
        };
        if (type.Version < 1 || type.Version > 5)
        {
            throw new SofaHdf5NotSupportedException("datatype message version " + type.Version + " on " + where);
        }
        if (size == 0 || size > 1024 * 1024)
        {
            throw new SofaHdf5FormatException("HDF5 datatype has an impossible element size " + size + " on " + where);
        }
        type.Size = (int)size;
        switch (type.Class)
        {
            case Hdf5TypeClass.FixedPoint:
                type.BigEndian = (classBits & 1) != 0;
                type.Signed = (classBits & 8) != 0;
                type.BitOffset = reader.U16();
                type.BitPrecision = reader.U16();
                break;
            case Hdf5TypeClass.FloatingPoint:
            {
                bool bit0 = (classBits & 1) != 0;
                bool bit6 = (classBits & 0x40) != 0;
                if (bit6)
                {
                    throw new SofaHdf5NotSupportedException("VAX byte-ordered floating point on " + where);
                }
                type.BigEndian = bit0;
                type.BitOffset = reader.U16();
                type.BitPrecision = reader.U16();
                int exponentLocation = reader.U8();
                int exponentSize = reader.U8();
                int mantissaLocation = reader.U8();
                int mantissaSize = reader.U8();
                uint exponentBias = reader.U32();
                int signLocation = (classBits >> 8) & 0xFF;
                int normalization = (classBits >> 4) & 3;
                type.IsStandardIeee =
                    (size == 4 && type.BitOffset == 0 && type.BitPrecision == 32 && exponentLocation == 23 && exponentSize == 8
                        && mantissaLocation == 0 && mantissaSize == 23 && exponentBias == 127 && signLocation == 31 && normalization == 2)
                    || (size == 8 && type.BitOffset == 0 && type.BitPrecision == 64 && exponentLocation == 52 && exponentSize == 11
                        && mantissaLocation == 0 && mantissaSize == 52 && exponentBias == 1023 && signLocation == 63 && normalization == 2);
                break;
            }
            case Hdf5TypeClass.String:
                type.StringPadding = classBits & 0x0F;
                type.CharacterSet = (classBits >> 4) & 0x0F;
                break;
            case Hdf5TypeClass.VariableLength:
            {
                int vlType = classBits & 0x0F;
                type.IsVariableLengthString = vlType == 1;
                type.StringPadding = (classBits >> 4) & 0x0F;
                type.CharacterSet = (classBits >> 8) & 0x0F;
                // The base type follows; it is not needed for strings, and other sequences are only skipped.
                break;
            }
            default:
                // Compound, reference, enumeration, array, opaque, bit field, time, complex:
                // recorded by class and size only, so attributes of these types can be skipped.
                break;
        }
        return type;
    }

    /// <summary>Throws unless values of this type can be converted to numbers.</summary>
    internal void RequireNumeric(string where)
    {
        if (Class == Hdf5TypeClass.FixedPoint)
        {
            if (Size != 1 && Size != 2 && Size != 4 && Size != 8)
            {
                throw new SofaHdf5NotSupportedException("fixed-point datatype of " + Size + " bytes on " + where);
            }
            if (BitOffset != 0 || BitPrecision != Size * 8)
            {
                throw new SofaHdf5NotSupportedException("fixed-point datatype with bit offset " + BitOffset + " and precision " + BitPrecision + " on " + where);
            }
            return;
        }
        if (Class == Hdf5TypeClass.FloatingPoint)
        {
            if (!IsStandardIeee)
            {
                throw new SofaHdf5NotSupportedException("non-IEEE floating-point datatype (" + Size + " bytes, precision " + BitPrecision + ") on " + where);
            }
            return;
        }
        throw new SofaHdf5NotSupportedException("conversion of datatype " + Describe() + " to numbers on " + where);
    }

    /// <summary>Reads element <paramref name="index"/> of <paramref name="raw"/> as a double.</summary>
    internal double ReadDouble(ReadOnlySpan<byte> raw, long index)
    {
        ReadOnlySpan<byte> e = raw.Slice((int)(index * Size), Size);
        if (Class == Hdf5TypeClass.FloatingPoint)
        {
            if (Size == 8)
            {
                long bits = BigEndian ? BinaryPrimitives.ReadInt64BigEndian(e) : BinaryPrimitives.ReadInt64LittleEndian(e);
                return BitConverter.Int64BitsToDouble(bits);
            }
            int b = BigEndian ? BinaryPrimitives.ReadInt32BigEndian(e) : BinaryPrimitives.ReadInt32LittleEndian(e);
            return BitConverter.Int32BitsToSingle(b);
        }
        ulong u = 0;
        for (int i = 0; i < Size; i++)
        {
            int byteIndex = BigEndian ? Size - 1 - i : i;
            u |= (ulong)e[byteIndex] << (8 * i);
        }
        if (Signed)
        {
            int shift = 64 - 8 * Size;
            return (double)((long)(u << shift) >> shift);
        }
        return u;
    }

    /// <summary>Reads element <paramref name="index"/> of <paramref name="raw"/> as a float (doubles are rounded once).</summary>
    internal float ReadSingle(ReadOnlySpan<byte> raw, long index)
    {
        if (Class == Hdf5TypeClass.FloatingPoint && Size == 4)
        {
            ReadOnlySpan<byte> e = raw.Slice((int)(index * 4), 4);
            int b = BigEndian ? BinaryPrimitives.ReadInt32BigEndian(e) : BinaryPrimitives.ReadInt32LittleEndian(e);
            return BitConverter.Int32BitsToSingle(b);
        }
        return (float)ReadDouble(raw, index);
    }
}
