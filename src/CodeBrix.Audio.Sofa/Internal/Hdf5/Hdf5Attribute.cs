using System;

namespace CodeBrix.Audio.Sofa.Internal.Hdf5;

/// <summary>A decoded attribute: name, datatype, dataspace and raw value bytes.</summary>
internal sealed class Hdf5Attribute
{
    private readonly Hdf5File _file;

    private Hdf5Attribute(Hdf5File file, string name, Hdf5Datatype type, Hdf5Dataspace space, byte[] raw, string where)
    {
        _file = file;
        Name = name;
        Type = type;
        Space = space;
        Raw = raw;
        Where = where;
    }

    internal string Name { get; }

    internal Hdf5Datatype Type { get; }

    internal Hdf5Dataspace Space { get; }

    internal byte[] Raw { get; }

    /// <summary>"attribute X of /path", for messages.</summary>
    internal string Where { get; }

    /// <summary>Decodes an attribute message (versions 1, 2 and 3).</summary>
    internal static Hdf5Attribute Parse(Hdf5File file, byte[] data, string ownerPath)
    {
        string context = "attribute message on " + ownerPath;
        Hdf5ByteReader r = file.Reader(data, context);
        int version = r.U8();
        if (version < 1 || version > 3)
        {
            throw new SofaHdf5NotSupportedException("attribute message version " + version + " on " + ownerPath);
        }
        int flags = r.U8();
        int nameSize = r.U16();
        int typeSize = r.U16();
        int spaceSize = r.U16();
        if (version == 3)
        {
            r.U8(); // name character set
        }
        int pad = version == 1 ? 8 : 1;
        if (nameSize == 0)
        {
            throw new SofaHdf5FormatException("HDF5 attribute without a name on " + ownerPath);
        }
        byte[] nameBytes = r.Bytes(nameSize);
        r.Skip(Padding(nameSize, pad));
        string name = Hdf5Strings.DecodeFixed(nameBytes, 0);
        string where = "attribute " + name + " of " + ownerPath;
        byte[] typeBytes = r.Bytes(typeSize);
        r.Skip(Padding(typeSize, pad));
        byte[] spaceBytes = r.Bytes(spaceSize);
        r.Skip(Padding(spaceSize, pad));
        if ((flags & 0x01) != 0)
        {
            typeBytes = file.ResolveShared(typeBytes, Hdf5MessageType.Datatype, where, 0);
        }
        if ((flags & 0x02) != 0)
        {
            spaceBytes = file.ResolveShared(spaceBytes, Hdf5MessageType.Dataspace, where, 0);
        }
        Hdf5Datatype type = Hdf5Datatype.Parse(file.Reader(typeBytes, "datatype of " + where), where);
        Hdf5Dataspace space = Hdf5Dataspace.Parse(file.Reader(spaceBytes, "dataspace of " + where), where);
        ulong byteCount = space.ElementCount * (ulong)type.Size;
        if (space.ElementCount != 0 && byteCount / space.ElementCount != (ulong)type.Size)
        {
            throw new SofaHdf5FormatException("HDF5 attribute value size overflows on " + where);
        }
        if (byteCount > (ulong)r.Remaining)
        {
            throw new SofaHdf5FormatException("HDF5 attribute value is truncated on " + where);
        }
        byte[] raw = r.Bytes((long)byteCount);
        return new Hdf5Attribute(file, name, type, space, raw, where);
    }

    private static int Padding(int size, int alignment) => (alignment - (size % alignment)) % alignment;

    /// <summary>True when the value can be read as text.</summary>
    internal bool IsString => Type.IsString;

    /// <summary>True when the attribute has no value (a null dataspace, as netCDF writes empty attributes).</summary>
    internal bool IsEmpty => Space.Kind == Hdf5DataspaceKind.Null || Space.ElementCount == 0;

    /// <summary>Reads every element as text.</summary>
    internal string[] ReadStrings()
    {
        if (!Type.IsString)
        {
            throw new SofaHdf5NotSupportedException("reading datatype " + Type.Describe() + " as text on " + Where);
        }
        long count = (long)Space.ElementCount;
        string[] result = new string[count];
        for (long i = 0; i < count; i++)
        {
            result[i] = Type.Class == Hdf5TypeClass.String
                ? Hdf5Strings.DecodeFixed(new ReadOnlySpan<byte>(Raw, (int)(i * Type.Size), Type.Size), Type.StringPadding)
                : Hdf5Strings.DecodeVariable(_file, Type, Raw, i, Where);
        }
        return result;
    }

    /// <summary>The value as one string (elements joined); empty for an attribute without a value.</summary>
    internal string ReadString()
    {
        if (IsEmpty)
        {
            return string.Empty;
        }
        return string.Concat(ReadStrings());
    }

    /// <summary>Reads every element as a number.</summary>
    internal double[] ReadDoubles()
    {
        Type.RequireNumeric(Where);
        long count = (long)Space.ElementCount;
        double[] result = new double[count];
        for (long i = 0; i < count; i++)
        {
            result[i] = Type.ReadDouble(Raw, i);
        }
        return result;
    }

    /// <summary>
    /// A readable rendering of the value: text for strings, numbers joined by spaces, empty for a
    /// value-less attribute, and null for types this reader only skips (compound, reference, ...).
    /// </summary>
    internal string ReadAsText()
    {
        if (IsEmpty)
        {
            return string.Empty;
        }
        if (Type.IsString)
        {
            return ReadString();
        }
        if (Type.IsNumeric)
        {
            try
            {
                double[] values = ReadDoubles();
                return string.Join(" ", Array.ConvertAll(values, v => v.ToString("R", System.Globalization.CultureInfo.InvariantCulture)));
            }
            catch (SofaHdf5NotSupportedException)
            {
                return null;
            }
        }
        return null;
    }
}
