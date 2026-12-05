using System;
using System.Text;

namespace CodeBrix.Audio.Sofa.Internal.Hdf5;

/// <summary>The three dataspace kinds HDF5 knows.</summary>
internal enum Hdf5DataspaceKind
{
    Scalar,
    Simple,
    Null,
}

/// <summary>A decoded dataspace message (versions 1 and 2): kind, dimensions and maximum dimensions.</summary>
internal sealed class Hdf5Dataspace
{
    private Hdf5Dataspace(Hdf5DataspaceKind kind, ulong[] dimensions, ulong[] maxDimensions)
    {
        Kind = kind;
        Dimensions = dimensions;
        MaxDimensions = maxDimensions;
        ulong count = kind == Hdf5DataspaceKind.Null ? 0UL : 1UL;
        foreach (ulong d in dimensions)
        {
            if (d != 0 && count > ulong.MaxValue / d)
            {
                throw new SofaHdf5FormatException("HDF5 dataspace has an impossibly large element count");
            }
            count *= d;
        }
        ElementCount = count;
    }

    internal Hdf5DataspaceKind Kind { get; }

    internal ulong[] Dimensions { get; }

    /// <summary>Maximum dimensions (equal to <see cref="Dimensions"/> when the file stores none); <see cref="Hdf5File.UndefinedAddress"/> marks an unlimited dimension.</summary>
    internal ulong[] MaxDimensions { get; }

    internal int Rank => Dimensions.Length;

    internal ulong ElementCount { get; }

    internal static Hdf5Dataspace Parse(Hdf5ByteReader reader, string where)
    {
        byte version = reader.U8();
        if (version != 1 && version != 2)
        {
            throw new SofaHdf5NotSupportedException("dataspace message version " + version + " on " + where);
        }
        int rank = reader.U8();
        byte flags = reader.U8();
        Hdf5DataspaceKind kind;
        if (version == 1)
        {
            reader.Skip(5);
            kind = rank == 0 ? Hdf5DataspaceKind.Scalar : Hdf5DataspaceKind.Simple;
        }
        else
        {
            byte type = reader.U8();
            kind = type switch
            {
                0 => Hdf5DataspaceKind.Scalar,
                1 => Hdf5DataspaceKind.Simple,
                2 => Hdf5DataspaceKind.Null,
                _ => throw new SofaHdf5FormatException("HDF5 dataspace has an unknown type " + type + " on " + where),
            };
        }
        if (rank > Hdf5Limits.MaxRank)
        {
            throw new SofaHdf5FormatException("HDF5 dataspace rank " + rank + " exceeds the format's limit of 32 on " + where);
        }
        if (kind != Hdf5DataspaceKind.Simple && rank != 0)
        {
            if (kind == Hdf5DataspaceKind.Null)
            {
                rank = 0;
            }
            else
            {
                throw new SofaHdf5FormatException("HDF5 scalar dataspace with dimensions on " + where);
            }
        }
        ulong[] dims = new ulong[rank];
        for (int i = 0; i < rank; i++)
        {
            dims[i] = reader.Length();
        }
        ulong[] max = (ulong[])dims.Clone();
        if ((flags & 1) != 0)
        {
            for (int i = 0; i < rank; i++)
            {
                max[i] = reader.Length();
            }
        }
        if ((flags & 2) != 0 && version == 1)
        {
            throw new SofaHdf5NotSupportedException("dataspace permutation index on " + where);
        }
        return new Hdf5Dataspace(kind, dims, max);
    }

    internal string Describe()
    {
        if (Kind != Hdf5DataspaceKind.Simple)
        {
            return Kind.ToString().ToLowerInvariant();
        }
        StringBuilder text = new StringBuilder("[");
        for (int i = 0; i < Dimensions.Length; i++)
        {
            if (i > 0)
            {
                text.Append(", ");
            }
            text.Append(Dimensions[i]);
        }
        return text.Append(']').ToString();
    }

    internal int[] DimensionsAsInt(string where)
    {
        int[] result = new int[Dimensions.Length];
        for (int i = 0; i < result.Length; i++)
        {
            if (Dimensions[i] > int.MaxValue)
            {
                throw new SofaHdf5NotSupportedException("dimension of " + Dimensions[i] + " elements (larger than the reader's limit) on " + where);
            }
            result[i] = (int)Dimensions[i];
        }
        return result;
    }

    internal static Hdf5Dataspace Empty => new Hdf5Dataspace(Hdf5DataspaceKind.Null, Array.Empty<ulong>(), Array.Empty<ulong>());
}
