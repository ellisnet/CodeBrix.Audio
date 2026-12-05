using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;

namespace CodeBrix.Audio.Sofa.Internal.Hdf5;

/// <summary>One filter of a filter pipeline.</summary>
internal sealed class Hdf5Filter
{
    internal Hdf5Filter(int id, int flags, string name, uint[] clientData)
    {
        Id = id;
        Flags = flags;
        Name = name;
        ClientData = clientData;
    }

    internal int Id { get; }

    internal int Flags { get; }

    internal string Name { get; }

    internal uint[] ClientData { get; }

    internal bool IsOptional => (Flags & 1) != 0;
}

/// <summary>
/// The filter pipeline message (versions 1 and 2) and the three filters this reader undoes:
/// deflate (through .NET's own <see cref="ZLibStream"/>), shuffle, and Fletcher32 (verified,
/// then stripped). Any other filter throws <see cref="SofaHdf5NotSupportedException"/> naming it.
/// </summary>
internal static class Hdf5Filters
{
    internal const int Deflate = 1;
    internal const int Shuffle = 2;
    internal const int Fletcher32 = 3;

    internal static List<Hdf5Filter> Parse(Hdf5File file, byte[] data, string where)
    {
        Hdf5ByteReader r = file.Reader(data, "filter pipeline message on " + where);
        int version = r.U8();
        int count = r.U8();
        if (version != 1 && version != 2)
        {
            throw new SofaHdf5NotSupportedException("filter pipeline message version " + version + " on " + where);
        }
        if (count > Hdf5Limits.MaxFilters)
        {
            throw new SofaHdf5FormatException("HDF5 filter pipeline lists " + count + " filters (the format allows 32) on " + where);
        }
        if (version == 1)
        {
            r.Skip(6);
        }
        List<Hdf5Filter> filters = new List<Hdf5Filter>(count);
        for (int i = 0; i < count; i++)
        {
            int id = r.U16();
            int nameLength = 0;
            if (version == 1 || id >= 256)
            {
                nameLength = r.U16();
            }
            int flags = r.U16();
            int valueCount = r.U16();
            string name = null;
            if (nameLength > 0)
            {
                byte[] nameBytes = r.Bytes(nameLength);
                name = Hdf5Strings.DecodeFixed(nameBytes, 0);
                if (version == 1)
                {
                    r.Skip((8 - (nameLength % 8)) % 8);
                }
            }
            uint[] values = new uint[valueCount];
            for (int v = 0; v < valueCount; v++)
            {
                values[v] = r.U32();
            }
            if (version == 1 && (valueCount % 2) != 0)
            {
                r.Skip(4);
            }
            filters.Add(new Hdf5Filter(id, flags, name, values));
        }
        return filters;
    }

    /// <summary>A readable name for a filter id, used in unsupported-filter messages.</summary>
    internal static string Describe(Hdf5Filter filter)
    {
        string known = filter.Id switch
        {
            Deflate => "deflate",
            Shuffle => "shuffle",
            Fletcher32 => "Fletcher32",
            4 => "SZIP",
            5 => "N-bit",
            6 => "scale-offset",
            305 => "LZO",
            307 => "bzip2",
            32000 => "LZF",
            32001 => "Blosc",
            32004 => "LZ4",
            32008 => "bitshuffle",
            32013 => "ZFP",
            32015 => "Zstandard",
            32017 => "SZ",
            32026 => "Blosc2",
            _ => null,
        };
        if (known == null)
        {
            known = string.IsNullOrEmpty(filter.Name) ? "unknown" : filter.Name;
        }
        return "filter " + filter.Id + " (" + known + ")";
    }

    /// <summary>Throws unless every filter of the pipeline is one this reader can undo.</summary>
    internal static void RequireSupported(List<Hdf5Filter> filters, string where)
    {
        foreach (Hdf5Filter filter in filters)
        {
            if (filter.Id != Deflate && filter.Id != Shuffle && filter.Id != Fletcher32)
            {
                throw new SofaHdf5NotSupportedException(Describe(filter) + " on " + where);
            }
        }
    }

    /// <summary>
    /// Undoes the pipeline on one stored chunk: filters run in reverse order, any filter whose
    /// bit is set in <paramref name="mask"/> is skipped. The result must be exactly
    /// <paramref name="expectedSize"/> bytes.
    /// </summary>
    internal static byte[] Decode(List<Hdf5Filter> filters, byte[] stored, uint mask, int expectedSize, int elementSize, string where)
    {
        byte[] data = stored;
        for (int i = filters.Count - 1; i >= 0; i--)
        {
            if (i < 32 && (mask & (1u << i)) != 0)
            {
                continue;
            }
            Hdf5Filter filter = filters[i];
            // The size this stage must produce: the final size plus 4 for every Fletcher32
            // stage still to be undone before it (those run earlier in the write order).
            int sizeAfter = expectedSize;
            for (int j = 0; j < i; j++)
            {
                if (filters[j].Id == Fletcher32 && !(j < 32 && (mask & (1u << j)) != 0))
                {
                    sizeAfter += 4;
                }
            }
            switch (filter.Id)
            {
                case Deflate:
                    data = Inflate(data, sizeAfter, where);
                    break;
                case Shuffle:
                {
                    int size = filter.ClientData.Length > 0 ? (int)filter.ClientData[0] : elementSize;
                    data = Unshuffle(data, size);
                    break;
                }
                case Fletcher32:
                    data = VerifyFletcher32(data, where);
                    break;
                default:
                    throw new SofaHdf5NotSupportedException(Describe(filter) + " on " + where);
            }
        }
        if (data.Length != expectedSize)
        {
            throw new SofaHdf5FormatException("HDF5 chunk decodes to " + data.Length + " bytes where " + expectedSize + " were expected on " + where);
        }
        return data;
    }

    private static byte[] Inflate(byte[] compressed, int maxSize, string where)
    {
        byte[] output = new byte[maxSize];
        int total = 0;
        try
        {
            using MemoryStream input = new MemoryStream(compressed, false);
            using ZLibStream zlib = new ZLibStream(input, CompressionMode.Decompress);
            while (total < maxSize)
            {
                int read = zlib.Read(output, total, maxSize - total);
                if (read == 0)
                {
                    break;
                }
                total += read;
            }
            if (total == maxSize)
            {
                Span<byte> probe = stackalloc byte[1];
                if (zlib.Read(probe) != 0)
                {
                    throw new SofaHdf5FormatException("HDF5 deflate-compressed chunk inflates to more than the chunk size on " + where);
                }
            }
        }
        catch (InvalidDataException exception)
        {
            throw new SofaHdf5FormatException("HDF5 deflate-compressed chunk is corrupt on " + where, exception);
        }
        if (total == maxSize)
        {
            return output;
        }
        byte[] trimmed = new byte[total];
        Buffer.BlockCopy(output, 0, trimmed, 0, total);
        return trimmed;
    }

    /// <summary>Undoes the shuffle filter: byte plane b of every element is stored contiguously.</summary>
    internal static byte[] Unshuffle(byte[] data, int elementSize)
    {
        if (elementSize <= 1 || data.Length < elementSize)
        {
            return data;
        }
        int count = data.Length / elementSize;
        byte[] output = new byte[data.Length];
        for (int b = 0; b < elementSize; b++)
        {
            int planeStart = b * count;
            for (int e = 0; e < count; e++)
            {
                output[e * elementSize + b] = data[planeStart + e];
            }
        }
        int tail = count * elementSize;
        Buffer.BlockCopy(data, tail, output, tail, data.Length - tail);
        return output;
    }

    private static byte[] VerifyFletcher32(byte[] data, string where)
    {
        if (data.Length < 4)
        {
            throw new SofaHdf5FormatException("HDF5 Fletcher32-protected chunk is shorter than its checksum on " + where);
        }
        int length = data.Length - 4;
        uint computed = Hdf5Checksum.Fletcher32(new ReadOnlySpan<byte>(data, 0, length));
        uint stored = (uint)(data[length] | (data[length + 1] << 8) | (data[length + 2] << 16) | (data[length + 3] << 24));
        uint swapped = (stored >> 24) | ((stored >> 8) & 0xFF00) | ((stored << 8) & 0xFF0000) | (stored << 24);
        if (computed != stored && computed != swapped)
        {
            throw new SofaHdf5FormatException("HDF5 Fletcher32 checksum mismatch (the data is damaged) on " + where);
        }
        byte[] result = new byte[length];
        Buffer.BlockCopy(data, 0, result, 0, length);
        return result;
    }
}
