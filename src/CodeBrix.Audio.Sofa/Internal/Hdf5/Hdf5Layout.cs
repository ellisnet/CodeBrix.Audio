namespace CodeBrix.Audio.Sofa.Internal.Hdf5;

/// <summary>The storage layout classes.</summary>
internal enum Hdf5LayoutClass
{
    Compact = 0,
    Contiguous = 1,
    Chunked = 2,
    Virtual = 3,
}

/// <summary>How the chunks of a chunked dataset are indexed.</summary>
internal enum Hdf5ChunkIndex
{
    /// <summary>Layout message version 3: a version 1 B-tree.</summary>
    BTreeV1 = 0,
    SingleChunk = 1,
    Implicit = 2,
    FixedArray = 3,
    ExtensibleArray = 4,
    BTreeV2 = 5,
}

/// <summary>A decoded data layout message (versions 3 and 4).</summary>
internal sealed class Hdf5Layout
{
    internal int Version { get; private set; }

    internal Hdf5LayoutClass Class { get; private set; }

    internal byte[] CompactData { get; private set; }

    /// <summary>Contiguous data address, or the chunk index address.</summary>
    internal ulong Address { get; private set; }

    /// <summary>Contiguous storage size in bytes.</summary>
    internal ulong Size { get; private set; }

    /// <summary>Chunk dimensions in elements (one per dataspace dimension).</summary>
    internal ulong[] ChunkDimensions { get; private set; }

    /// <summary>Element size recorded in the layout message (0 when the message does not record one).</summary>
    internal uint LayoutElementSize { get; private set; }

    internal Hdf5ChunkIndex Index { get; private set; }

    /// <summary>Version 4 chunked flags: bit 0 = partial edge chunks are not filtered; bit 1 = filtered single chunk.</summary>
    internal int ChunkFlags { get; private set; }

    internal ulong SingleChunkFilteredSize { get; private set; }

    internal uint SingleChunkFilterMask { get; private set; }

    internal int FixedArrayPageBits { get; private set; }

    internal static Hdf5Layout Parse(Hdf5File file, byte[] data, int rank, string where)
    {
        Hdf5ByteReader r = file.Reader(data, "data layout message on " + where);
        int version = r.U8();
        if (version == 1 || version == 2)
        {
            throw new SofaHdf5NotSupportedException("data layout message version " + version + " (HDF5 1.4/1.6-era layout) on " + where);
        }
        if (version != 3 && version != 4)
        {
            throw new SofaHdf5NotSupportedException("data layout message version " + version + " on " + where);
        }
        Hdf5Layout layout = new Hdf5Layout { Version = version };
        int layoutClass = r.U8();
        layout.Class = (Hdf5LayoutClass)layoutClass;
        switch (layoutClass)
        {
            case 0:
            {
                int size = r.U16();
                layout.CompactData = r.Bytes(size);
                break;
            }
            case 1:
                layout.Address = r.Offset();
                layout.Size = r.Length();
                break;
            case 2:
                if (version == 3)
                {
                    int dimensionality = r.U8();
                    layout.Address = r.Offset();
                    if (dimensionality != rank + 1)
                    {
                        throw new SofaHdf5FormatException("HDF5 chunked layout has " + dimensionality + " dimensions for a rank-" + rank + " dataset on " + where);
                    }
                    layout.ChunkDimensions = new ulong[rank];
                    for (int i = 0; i < rank; i++)
                    {
                        layout.ChunkDimensions[i] = r.U32();
                    }
                    layout.LayoutElementSize = r.U32();
                    layout.Index = Hdf5ChunkIndex.BTreeV1;
                }
                else
                {
                    layout.ChunkFlags = r.U8();
                    int dimensionality = r.U8();
                    int encodedLength = r.U8();
                    if (encodedLength < 1 || encodedLength > 8)
                    {
                        throw new SofaHdf5FormatException("HDF5 chunked layout has an invalid dimension size width on " + where);
                    }
                    if (dimensionality != rank + 1)
                    {
                        throw new SofaHdf5FormatException("HDF5 chunked layout has " + dimensionality + " dimensions for a rank-" + rank + " dataset on " + where);
                    }
                    layout.ChunkDimensions = new ulong[rank];
                    for (int i = 0; i < rank; i++)
                    {
                        layout.ChunkDimensions[i] = r.UVar(encodedLength);
                    }
                    layout.LayoutElementSize = (uint)r.UVar(encodedLength);
                    int indexType = r.U8();
                    switch (indexType)
                    {
                        case 1:
                            layout.Index = Hdf5ChunkIndex.SingleChunk;
                            if ((layout.ChunkFlags & 0x02) != 0)
                            {
                                layout.SingleChunkFilteredSize = r.Length();
                                layout.SingleChunkFilterMask = r.U32();
                            }
                            break;
                        case 2:
                            layout.Index = Hdf5ChunkIndex.Implicit;
                            break;
                        case 3:
                            layout.Index = Hdf5ChunkIndex.FixedArray;
                            layout.FixedArrayPageBits = r.U8();
                            break;
                        case 4:
                            layout.Index = Hdf5ChunkIndex.ExtensibleArray;
                            r.Skip(5);
                            break;
                        case 5:
                            layout.Index = Hdf5ChunkIndex.BTreeV2;
                            r.Skip(6);
                            break;
                        default:
                            throw new SofaHdf5NotSupportedException("chunk index type " + indexType + " on " + where);
                    }
                    layout.Address = r.Offset();
                }
                foreach (ulong d in layout.ChunkDimensions)
                {
                    if (d == 0)
                    {
                        throw new SofaHdf5FormatException("HDF5 chunked layout has a zero chunk dimension on " + where);
                    }
                }
                break;
            case 3:
                throw new SofaHdf5NotSupportedException("virtual dataset layout on " + where);
            default:
                throw new SofaHdf5FormatException("HDF5 data layout class " + layoutClass + " is unknown on " + where);
        }
        return layout;
    }
}
