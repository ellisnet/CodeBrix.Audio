using System;
using System.Collections.Generic;

namespace CodeBrix.Audio.Sofa.Internal.Hdf5;

/// <summary>
/// A dataset: dataspace, datatype, layout, filter pipeline and fill value, and the code that
/// reads the whole dataset into one row-major byte array (contiguous, compact and chunked
/// storage; unallocated storage and chunks read as the fill value).
/// </summary>
internal sealed class Hdf5Dataset : Hdf5Object
{
    private readonly struct ChunkRecord
    {
        internal ChunkRecord(ulong[] offset, ulong address, ulong size, uint mask)
        {
            Offset = offset;
            Address = address;
            Size = size;
            Mask = mask;
        }

        /// <summary>Chunk origin in elements, one per dimension.</summary>
        internal ulong[] Offset { get; }

        internal ulong Address { get; }

        /// <summary>Stored (possibly filtered) size in bytes.</summary>
        internal ulong Size { get; }

        internal uint Mask { get; }
    }

    internal Hdf5Dataset(Hdf5File file, ulong address, string path) : base(file, address, path)
    {
        string where = "dataset " + path;
        Hdf5Message space = Header.Find(Hdf5MessageType.Dataspace);
        Hdf5Message type = Header.Find(Hdf5MessageType.Datatype);
        Hdf5Message layout = Header.Find(Hdf5MessageType.Layout);
        if (space == null || type == null || layout == null)
        {
            throw new SofaHdf5FormatException("HDF5 dataset lacks a dataspace, datatype or layout message: " + path);
        }
        Space = Hdf5Dataspace.Parse(file.Reader(file.ResolveMessageData(space, where), "dataspace of " + where), where);
        Type = Hdf5Datatype.Parse(file.Reader(file.ResolveMessageData(type, where), "datatype of " + where), where);
        Layout = Hdf5Layout.Parse(file, layout.Data, Space.Rank, where);
        Hdf5Message pipeline = Header.Find(Hdf5MessageType.FilterPipeline);
        Filters = pipeline == null ? new List<Hdf5Filter>() : Hdf5Filters.Parse(file, file.ResolveMessageData(pipeline, where), where);
        FillValue = ReadFillValue(where);
        HasExternalStorage = Header.Find(Hdf5MessageType.ExternalFiles) != null;
    }

    internal Hdf5Dataspace Space { get; }

    internal Hdf5Datatype Type { get; }

    internal Hdf5Layout Layout { get; }

    internal List<Hdf5Filter> Filters { get; }

    /// <summary>The fill value bytes (one element), or null for all-zero fill.</summary>
    internal byte[] FillValue { get; }

    internal bool HasExternalStorage { get; }

    private string Where => "dataset " + Path;

    private byte[] ReadFillValue(string where)
    {
        Hdf5Message message = Header.Find(Hdf5MessageType.FillValue);
        byte[] value = null;
        if (message != null)
        {
            Hdf5ByteReader r = File.Reader(File.ResolveMessageData(message, where), "fill value message on " + where);
            int version = r.U8();
            if (version == 1 || version == 2)
            {
                r.U8(); // allocation time
                r.U8(); // fill write time
                int defined = r.U8();
                if (version == 1 || defined != 0)
                {
                    uint size = r.U32();
                    if (size > 0)
                    {
                        value = r.Bytes(size);
                    }
                }
            }
            else if (version == 3)
            {
                int flags = r.U8();
                if ((flags & 0x20) != 0)
                {
                    uint size = r.U32();
                    if (size > 0)
                    {
                        value = r.Bytes(size);
                    }
                }
            }
            else
            {
                throw new SofaHdf5NotSupportedException("fill value message version " + version + " on " + where);
            }
        }
        else
        {
            Hdf5Message old = Header.Find(Hdf5MessageType.FillValueOld);
            if (old != null)
            {
                Hdf5ByteReader r = File.Reader(old.Data, "old fill value message on " + where);
                uint size = r.U32();
                if (size > 0)
                {
                    value = r.Bytes(size);
                }
            }
        }
        if (value == null || value.Length != Type.Size || Type.Class == Hdf5TypeClass.VariableLength)
        {
            return null;
        }
        foreach (byte b in value)
        {
            if (b != 0)
            {
                return value;
            }
        }
        return null;
    }

    /// <summary>Reads every element as double.</summary>
    internal double[] ReadDoubles()
    {
        Type.RequireNumeric(Where);
        byte[] raw = ReadRaw();
        long count = (long)Space.ElementCount;
        double[] result = new double[count];
        for (long i = 0; i < count; i++)
        {
            result[i] = Type.ReadDouble(raw, i);
        }
        return result;
    }

    /// <summary>Reads every element as float (float64 values rounded once).</summary>
    internal float[] ReadSingles()
    {
        Type.RequireNumeric(Where);
        byte[] raw = ReadRaw();
        long count = (long)Space.ElementCount;
        float[] result = new float[count];
        for (long i = 0; i < count; i++)
        {
            result[i] = Type.ReadSingle(raw, i);
        }
        return result;
    }

    /// <summary>Reads every element as text.</summary>
    internal string[] ReadStrings()
    {
        if (!Type.IsString)
        {
            throw new SofaHdf5NotSupportedException("reading datatype " + Type.Describe() + " as text on " + Where);
        }
        byte[] raw = ReadRaw();
        long count = (long)Space.ElementCount;
        string[] result = new string[count];
        for (long i = 0; i < count; i++)
        {
            result[i] = Type.Class == Hdf5TypeClass.String
                ? Hdf5Strings.DecodeFixed(new ReadOnlySpan<byte>(raw, (int)(i * Type.Size), Type.Size), Type.StringPadding)
                : Hdf5Strings.DecodeVariable(File, Type, raw, i, Where);
        }
        return result;
    }

    /// <summary>Reads the whole dataset as row-major raw element bytes in the file's byte order.</summary>
    internal byte[] ReadRaw()
    {
        if (HasExternalStorage)
        {
            throw new SofaHdf5NotSupportedException("external raw data storage on " + Where);
        }
        ulong totalBytes = Space.ElementCount * (ulong)Type.Size;
        if (Space.ElementCount != 0 && totalBytes / Space.ElementCount != (ulong)Type.Size)
        {
            throw new SofaHdf5FormatException("HDF5 dataset size overflows on " + Where);
        }
        if (totalBytes > Hdf5Limits.MaxDataBytes)
        {
            throw new SofaHdf5NotSupportedException("dataset of " + totalBytes + " bytes (larger than the reader's limit of " + Hdf5Limits.MaxDataBytes + " bytes) on " + Where);
        }
        int total = (int)totalBytes;
        switch (Layout.Class)
        {
            case Hdf5LayoutClass.Compact:
                if (Layout.CompactData.Length < total)
                {
                    throw new SofaHdf5FormatException("HDF5 compact dataset holds fewer bytes than its dataspace needs on " + Where);
                }
                RequireNoFilters();
                byte[] compact = new byte[total];
                Buffer.BlockCopy(Layout.CompactData, 0, compact, 0, total);
                return compact;
            case Hdf5LayoutClass.Contiguous:
                RequireNoFilters();
                if (Layout.Address == Hdf5File.UndefinedAddress || total == 0)
                {
                    return Filled(total);
                }
                if (Layout.Size < totalBytes)
                {
                    throw new SofaHdf5FormatException("HDF5 contiguous dataset storage is smaller than its dataspace needs on " + Where);
                }
                return File.ReadAt(Layout.Address, total, "raw data of " + Where, Hdf5Limits.MaxDataBytes);
            case Hdf5LayoutClass.Chunked:
                return ReadChunked(total);
            default:
                throw new SofaHdf5NotSupportedException("data layout class " + Layout.Class + " on " + Where);
        }
    }

    private void RequireNoFilters()
    {
        if (Filters.Count > 0)
        {
            throw new SofaHdf5FormatException("HDF5 filter pipeline on a dataset that is not chunked: " + Where);
        }
    }

    private byte[] Filled(int total)
    {
        byte[] output = new byte[total];
        if (FillValue != null)
        {
            for (int i = 0; i + FillValue.Length <= total; i += FillValue.Length)
            {
                Buffer.BlockCopy(FillValue, 0, output, i, FillValue.Length);
            }
        }
        return output;
    }

    private byte[] ReadChunked(int total)
    {
        int rank = Space.Rank;
        ulong[] chunkDims = Layout.ChunkDimensions;
        if (Layout.LayoutElementSize != 0 && Layout.LayoutElementSize != (uint)Type.Size)
        {
            throw new SofaHdf5FormatException("HDF5 chunked layout element size " + Layout.LayoutElementSize + " differs from the datatype size " + Type.Size + " on " + Where);
        }
        ulong chunkElements = 1;
        foreach (ulong d in chunkDims)
        {
            if (chunkElements > ulong.MaxValue / d)
            {
                throw new SofaHdf5FormatException("HDF5 chunk size overflows on " + Where);
            }
            chunkElements *= d;
        }
        if (chunkElements > (ulong)Hdf5Limits.MaxDataBytes / (ulong)Type.Size)
        {
            throw new SofaHdf5NotSupportedException("chunk of " + chunkElements + " elements (larger than the reader's limit) on " + Where);
        }
        int chunkBytes = (int)chunkElements * Type.Size;
        Hdf5Filters.RequireSupported(Filters, Where);
        byte[] output = Filled(total);
        if (total == 0 || Layout.Address == Hdf5File.UndefinedAddress)
        {
            return output;
        }
        List<ChunkRecord> chunks = Layout.Index switch
        {
            Hdf5ChunkIndex.BTreeV1 => ChunksFromBTreeV1(rank),
            Hdf5ChunkIndex.SingleChunk => ChunksSingle(rank, chunkBytes),
            Hdf5ChunkIndex.Implicit => ChunksImplicit(rank, chunkBytes),
            Hdf5ChunkIndex.FixedArray => ChunksFixedArray(rank, chunkBytes),
            Hdf5ChunkIndex.BTreeV2 => ChunksBTreeV2(rank),
            Hdf5ChunkIndex.ExtensibleArray => throw new SofaHdf5NotSupportedException("extensible array chunk index (a dataset with one unlimited dimension written with the latest file format) on " + Where),
            _ => throw new SofaHdf5NotSupportedException("chunk index " + Layout.Index + " on " + Where),
        };
        ulong[] dims = Space.Dimensions;
        ulong maxStored = (ulong)chunkBytes + (ulong)chunkBytes / 2 + 65536;
        foreach (ChunkRecord chunk in chunks)
        {
            bool outside = false;
            bool partial = false;
            for (int d = 0; d < rank; d++)
            {
                if (chunk.Offset[d] % chunkDims[d] != 0)
                {
                    throw new SofaHdf5FormatException("HDF5 chunk offset is not a multiple of the chunk size on " + Where);
                }
                if (chunk.Offset[d] >= dims[d])
                {
                    outside = true;
                }
                else if (chunk.Offset[d] + chunkDims[d] > dims[d])
                {
                    partial = true;
                }
            }
            if (outside || chunk.Address == Hdf5File.UndefinedAddress)
            {
                continue;
            }
            if (chunk.Size == 0 || chunk.Size > maxStored)
            {
                throw new SofaHdf5FormatException("HDF5 chunk claims an impossible stored size of " + chunk.Size + " bytes on " + Where);
            }
            byte[] stored = File.ReadAt(chunk.Address, (long)chunk.Size, "chunk of " + Where, Hdf5Limits.MaxDataBytes);
            byte[] decoded;
            bool skipFilters = partial && (Layout.ChunkFlags & 0x01) != 0;
            if (Filters.Count == 0 || skipFilters)
            {
                if (stored.Length < chunkBytes)
                {
                    throw new SofaHdf5FormatException("HDF5 unfiltered chunk is smaller than the chunk size on " + Where);
                }
                decoded = stored;
            }
            else
            {
                decoded = Hdf5Filters.Decode(Filters, stored, chunk.Mask, chunkBytes, Type.Size, Where);
            }
            CopyChunk(decoded, chunk.Offset, chunkDims, output, dims, Type.Size);
        }
        return output;
    }

    /// <summary>Copies the part of a decoded chunk that lies inside the dataset into the row-major output.</summary>
    private static void CopyChunk(byte[] chunk, ulong[] origin, ulong[] chunkDims, byte[] output, ulong[] dims, int elementSize)
    {
        int rank = dims.Length;
        if (rank == 0)
        {
            Buffer.BlockCopy(chunk, 0, output, 0, Math.Min(elementSize, output.Length));
            return;
        }
        int last = rank - 1;
        long rowElements = (long)Math.Min(chunkDims[last], dims[last] - origin[last]);
        int[] index = new int[rank];
        while (true)
        {
            bool inside = true;
            long source = 0;
            long target = 0;
            for (int d = 0; d < rank; d++)
            {
                ulong position = origin[d] + (ulong)index[d];
                if (d < last && position >= dims[d])
                {
                    inside = false;
                    break;
                }
                source = source * (long)chunkDims[d] + index[d];
                target = target * (long)dims[d] + (long)position;
            }
            if (inside)
            {
                Buffer.BlockCopy(chunk, (int)(source * elementSize), output, (int)(target * elementSize), (int)(rowElements * elementSize));
            }
            int dim = last - 1;
            while (dim >= 0)
            {
                index[dim]++;
                if ((ulong)index[dim] < chunkDims[dim])
                {
                    break;
                }
                index[dim] = 0;
                dim--;
            }
            if (dim < 0)
            {
                return;
            }
        }
    }

    private List<ChunkRecord> ChunksFromBTreeV1(int rank)
    {
        int keySize = 8 + 8 * (rank + 1);
        List<Hdf5BTreeV1.Entry> leaves = Hdf5BTreeV1.ReadLeaves(File, Layout.Address, 1, keySize, "chunk index of " + Where);
        List<ChunkRecord> chunks = new List<ChunkRecord>(leaves.Count);
        foreach (Hdf5BTreeV1.Entry leaf in leaves)
        {
            Hdf5ByteReader k = File.Reader(leaf.Key, "chunk key of " + Where);
            uint size = k.U32();
            uint mask = k.U32();
            ulong[] offset = new ulong[rank];
            for (int d = 0; d < rank; d++)
            {
                offset[d] = k.U64();
            }
            chunks.Add(new ChunkRecord(offset, leaf.Child, size, mask));
        }
        return chunks;
    }

    private List<ChunkRecord> ChunksSingle(int rank, int chunkBytes)
    {
        bool filtered = (Layout.ChunkFlags & 0x02) != 0;
        ulong size = filtered ? Layout.SingleChunkFilteredSize : (ulong)chunkBytes;
        if (!filtered && Filters.Count > 0)
        {
            throw new SofaHdf5FormatException("HDF5 single-chunk index without filter information on a filtered dataset: " + Where);
        }
        return new List<ChunkRecord> { new ChunkRecord(new ulong[rank], Layout.Address, size, filtered ? Layout.SingleChunkFilterMask : 0) };
    }

    /// <summary>Number of chunks along each dimension, for <paramref name="extent"/> (current or maximum dimensions).</summary>
    private ulong[] ChunkCounts(ulong[] extent)
    {
        ulong[] counts = new ulong[extent.Length];
        for (int d = 0; d < extent.Length; d++)
        {
            ulong e = extent[d] == Hdf5File.UndefinedAddress ? Space.Dimensions[d] : extent[d];
            counts[d] = (e + Layout.ChunkDimensions[d] - 1) / Layout.ChunkDimensions[d];
        }
        return counts;
    }

    private ulong[] OffsetOfLinearChunk(ulong linear, ulong[] counts)
    {
        int rank = counts.Length;
        ulong[] offset = new ulong[rank];
        for (int d = rank - 1; d >= 0; d--)
        {
            ulong c = counts[d] == 0 ? 1 : counts[d];
            offset[d] = (linear % c) * Layout.ChunkDimensions[d];
            linear /= c;
        }
        return offset;
    }

    private ulong TotalChunks(ulong[] counts)
    {
        ulong total = 1;
        foreach (ulong c in counts)
        {
            if (c != 0 && total > Hdf5Limits.MaxChunks / c)
            {
                throw new SofaHdf5FormatException("HDF5 dataset has an impossible number of chunks: " + Where);
            }
            total *= c;
        }
        return total;
    }

    private List<ChunkRecord> ChunksImplicit(int rank, int chunkBytes)
    {
        if (Filters.Count > 0)
        {
            throw new SofaHdf5FormatException("HDF5 implicit chunk index on a filtered dataset: " + Where);
        }
        ulong[] counts = ChunkCounts(Space.MaxDimensions);
        ulong total = TotalChunks(counts);
        List<ChunkRecord> chunks = new List<ChunkRecord>((int)total);
        for (ulong i = 0; i < total; i++)
        {
            chunks.Add(new ChunkRecord(OffsetOfLinearChunk(i, counts), Layout.Address + i * (ulong)chunkBytes, (ulong)chunkBytes, 0));
        }
        return chunks;
    }

    private List<ChunkRecord> ChunksFixedArray(int rank, int chunkBytes)
    {
        string context = "fixed array chunk index of " + Where;
        byte[] head = File.ReadAt(Layout.Address, 4 + 4 + File.LengthSize + File.OffsetSize + 4, context);
        Hdf5ByteReader r = File.Reader(head, context);
        r.ExpectSignature("FAHD");
        int version = r.U8();
        if (version != 0)
        {
            throw new SofaHdf5NotSupportedException("fixed array version " + version + " on " + Where);
        }
        int client = r.U8();
        int entrySize = r.U8();
        int pageBits = r.U8();
        ulong entries = r.Length();
        ulong dataBlock = r.Offset();
        Hdf5Checksum.Verify(head, 0, r.Position, context);
        bool filtered = client == 1;
        if (client > 1 || filtered != (Filters.Count > 0))
        {
            throw new SofaHdf5FormatException("HDF5 fixed array client type does not match the dataset's filters: " + Where);
        }
        int sizeBytes = entrySize - File.OffsetSize - 4;
        if ((!filtered && entrySize != File.OffsetSize) || (filtered && (sizeBytes < 1 || sizeBytes > 8)) || pageBits > 31)
        {
            throw new SofaHdf5FormatException("HDF5 fixed array has an impossible entry size or page size: " + Where);
        }
        ulong[] counts = ChunkCounts(Space.MaxDimensions);
        ulong total = TotalChunks(counts);
        if (entries != total)
        {
            throw new SofaHdf5FormatException("HDF5 fixed array holds " + entries + " entries where the dataset has " + total + " chunks: " + Where);
        }
        List<ChunkRecord> chunks = new List<ChunkRecord>();
        if (dataBlock == Hdf5File.UndefinedAddress || total == 0)
        {
            return chunks;
        }
        ulong pageEntries = 1UL << pageBits;
        bool paged = entries > pageEntries;
        int prefix = 4 + 1 + 1 + File.OffsetSize;
        if (!paged)
        {
            long size = prefix + (long)entries * entrySize + 4;
            byte[] block = File.ReadAt(dataBlock, size, context);
            CheckFixedArrayBlockPrefix(block, client, context);
            Hdf5Checksum.Verify(block, 0, (int)size - 4, context);
            ReadFixedArrayEntries(block, prefix, 0, entries, filtered, sizeBytes, counts, chunks);
            return chunks;
        }
        ulong pages = (entries + pageEntries - 1) / pageEntries;
        long bitmapBytes = (long)((pages + 7) / 8);
        long blockSize = prefix + bitmapBytes + 4;
        byte[] header = File.ReadAt(dataBlock, blockSize, context);
        CheckFixedArrayBlockPrefix(header, client, context);
        Hdf5Checksum.Verify(header, 0, (int)blockSize - 4, context);
        ulong pageAddress = dataBlock + (ulong)blockSize;
        for (ulong page = 0; page < pages; page++)
        {
            ulong first = page * pageEntries;
            ulong count = Math.Min(pageEntries, entries - first);
            long pageSize = (long)count * entrySize + 4;
            bool initialized = (header[prefix + (int)(page / 8)] & (0x80 >> (int)(page % 8))) != 0;
            if (initialized)
            {
                byte[] pageData = File.ReadAt(pageAddress, pageSize, context + " (page " + page + ")");
                Hdf5Checksum.Verify(pageData, 0, (int)pageSize - 4, context + " (page " + page + ")");
                ReadFixedArrayEntries(pageData, 0, first, count, filtered, sizeBytes, counts, chunks);
            }
            pageAddress += (ulong)pageSize;
        }
        return chunks;
    }

    private void CheckFixedArrayBlockPrefix(byte[] block, int client, string context)
    {
        Hdf5ByteReader r = File.Reader(block, context);
        r.ExpectSignature("FADB");
        int version = r.U8();
        int blockClient = r.U8();
        if (version != 0 || blockClient != client)
        {
            throw new SofaHdf5FormatException("HDF5 fixed array data block does not match its header: " + Where);
        }
    }

    private void ReadFixedArrayEntries(byte[] block, int start, ulong firstIndex, ulong count, bool filtered, int sizeBytes, ulong[] counts, List<ChunkRecord> chunks)
    {
        Hdf5ByteReader r = new Hdf5ByteReader(block, start, block.Length - start, File.OffsetSize, File.LengthSize, "fixed array entries of " + Where);
        for (ulong i = 0; i < count; i++)
        {
            ulong address = r.Offset();
            ulong size = 0;
            uint mask = 0;
            if (filtered)
            {
                size = r.UVar(sizeBytes);
                mask = r.U32();
            }
            if (address == Hdf5File.UndefinedAddress)
            {
                continue;
            }
            if (!filtered)
            {
                size = ChunkBytes();
            }
            chunks.Add(new ChunkRecord(OffsetOfLinearChunk(firstIndex + i, counts), address, size, mask));
        }
    }

    private ulong ChunkBytes()
    {
        ulong elements = 1;
        foreach (ulong d in Layout.ChunkDimensions)
        {
            elements *= d;
        }
        return elements * (ulong)Type.Size;
    }

    private List<ChunkRecord> ChunksBTreeV2(int rank)
    {
        Hdf5BTreeV2 tree = new Hdf5BTreeV2(File, Layout.Address, "chunk index of " + Where);
        bool filtered = tree.Type == 11;
        if ((tree.Type != 10 && tree.Type != 11) || filtered != (Filters.Count > 0))
        {
            throw new SofaHdf5FormatException("HDF5 v2 B-tree chunk index has type " + tree.Type + ", which does not match the dataset's filters: " + Where);
        }
        int sizeBytes = tree.RecordSize - File.OffsetSize - 4 - 8 * rank;
        if ((!filtered && tree.RecordSize != File.OffsetSize + 8 * rank) || (filtered && (sizeBytes < 1 || sizeBytes > 8)))
        {
            throw new SofaHdf5FormatException("HDF5 v2 B-tree chunk records have an impossible size: " + Where);
        }
        List<ChunkRecord> chunks = new List<ChunkRecord>();
        foreach (byte[] record in tree.Records())
        {
            Hdf5ByteReader r = File.Reader(record, "chunk record of " + Where);
            ulong address = r.Offset();
            ulong size = ChunkBytes();
            uint mask = 0;
            if (filtered)
            {
                size = r.UVar(sizeBytes);
                mask = r.U32();
            }
            ulong[] offset = new ulong[rank];
            for (int d = 0; d < rank; d++)
            {
                ulong scaled = r.U64();
                if (scaled > ulong.MaxValue / Layout.ChunkDimensions[d])
                {
                    throw new SofaHdf5FormatException("HDF5 chunk record has an impossible offset: " + Where);
                }
                offset[d] = scaled * Layout.ChunkDimensions[d];
            }
            chunks.Add(new ChunkRecord(offset, address, size, mask));
        }
        return chunks;
    }
}
