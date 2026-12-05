using System;
using System.Collections.Generic;

namespace CodeBrix.Audio.Sofa.Internal.Hdf5;

/// <summary>
/// A version 2 B-tree, read only to enumerate all of its records in order (dense link and
/// attribute name indexes, huge fractal heap objects, and dataset chunk indexes of types 10/11).
/// Every node's checksum is verified.
/// </summary>
internal sealed class Hdf5BTreeV2
{
    private readonly Hdf5File _file;
    private readonly string _where;
    private readonly uint _nodeSize;
    private readonly int _recordSize;
    private readonly int _depth;
    private readonly ulong _rootAddress;
    private readonly int _rootRecords;
    private readonly ulong _totalRecords;
    private readonly ulong[] _maxRecords;
    private readonly ulong[] _cumulativeMaxRecords;

    internal Hdf5BTreeV2(Hdf5File file, ulong address, string where)
    {
        _file = file;
        _where = where;
        string context = "v2 B-tree header of " + where;
        byte[] head = file.ReadAt(address, 4 + 1 + 1 + 4 + 2 + 2 + 1 + 1 + file.OffsetSize + 2 + file.LengthSize + 4, context);
        Hdf5ByteReader r = file.Reader(head, context);
        r.ExpectSignature("BTHD");
        int version = r.U8();
        if (version != 0)
        {
            throw new SofaHdf5NotSupportedException("v2 B-tree version " + version + " (" + where + ")");
        }
        Type = r.U8();
        _nodeSize = r.U32();
        _recordSize = r.U16();
        _depth = r.U16();
        r.U8(); // split percent
        r.U8(); // merge percent
        _rootAddress = r.Offset();
        _rootRecords = r.U16();
        _totalRecords = r.Length();
        Hdf5Checksum.Verify(head, 0, r.Position, context);
        if (_nodeSize < 16 || _nodeSize > Hdf5Limits.MaxMetadataBlockBytes || _recordSize == 0 || _recordSize > _nodeSize - 10 || _depth > Hdf5Limits.MaxBTreeDepth)
        {
            throw new SofaHdf5FormatException("HDF5 v2 B-tree header has impossible parameters (" + where + ")");
        }
        _maxRecords = new ulong[_depth + 1];
        _cumulativeMaxRecords = new ulong[_depth + 1];
        _maxRecords[0] = (_nodeSize - 10) / (uint)_recordSize;
        _cumulativeMaxRecords[0] = _maxRecords[0];
        for (int d = 1; d <= _depth; d++)
        {
            int pointerSize = PointerSize(d);
            long usable = (long)_nodeSize - 10 - pointerSize;
            if (usable <= 0)
            {
                throw new SofaHdf5FormatException("HDF5 v2 B-tree nodes are too small for their depth (" + where + ")");
            }
            _maxRecords[d] = (ulong)(usable / (_recordSize + pointerSize));
            ulong cumulative = (_maxRecords[d] + 1) * _cumulativeMaxRecords[d - 1] + _maxRecords[d];
            _cumulativeMaxRecords[d] = cumulative < _cumulativeMaxRecords[d - 1] ? ulong.MaxValue : cumulative;
        }
    }

    /// <summary>The B-tree type (5 link names, 8 attribute names, 1 huge objects, 10/11 chunks, ...).</summary>
    internal int Type { get; }

    internal int RecordSize => _recordSize;

    /// <summary>Size of one child pointer entry in an internal node at depth <paramref name="depth"/>.</summary>
    private int PointerSize(int depth)
    {
        int size = _file.OffsetSize + Hdf5ByteReader.BytesNeeded(_maxRecords[depth - 1]);
        if (depth > 1)
        {
            size += Hdf5ByteReader.BytesNeeded(_cumulativeMaxRecords[depth - 1]);
        }
        return size;
    }

    /// <summary>All records, in key order, each as a copy of its bytes.</summary>
    internal List<byte[]> Records()
    {
        List<byte[]> records = new List<byte[]>();
        if (_rootAddress == Hdf5File.UndefinedAddress || _totalRecords == 0)
        {
            return records;
        }
        if (_totalRecords > Hdf5Limits.MaxChunks)
        {
            throw new SofaHdf5FormatException("HDF5 v2 B-tree claims an impossible number of records (" + _where + ")");
        }
        HashSet<ulong> visited = new HashSet<ulong>();
        ReadNode(_rootAddress, _depth, _rootRecords, records, visited);
        return records;
    }

    private void ReadNode(ulong address, int depth, int recordCount, List<byte[]> records, HashSet<ulong> visited)
    {
        if (!visited.Add(address))
        {
            throw new SofaHdf5FormatException("HDF5 v2 B-tree nodes form a cycle (" + _where + ")");
        }
        if ((ulong)recordCount > _maxRecords[depth])
        {
            throw new SofaHdf5FormatException("HDF5 v2 B-tree node holds more records than fit (" + _where + ")");
        }
        string context = "v2 B-tree node of " + _where;
        byte[] node = _file.ReadAt(address, _nodeSize, context);
        Hdf5ByteReader r = _file.Reader(node, context);
        r.ExpectSignature(depth == 0 ? "BTLF" : "BTIN");
        int version = r.U8();
        int type = r.U8();
        if (version != 0 || type != Type)
        {
            throw new SofaHdf5FormatException("HDF5 v2 B-tree node has the wrong version or type (" + _where + ")");
        }
        int recordsStart = r.Position;
        r.Skip((long)recordCount * _recordSize);
        if (depth == 0)
        {
            Hdf5Checksum.Verify(node, 0, r.Position, context);
            for (int i = 0; i < recordCount; i++)
            {
                AddRecord(records, node, recordsStart + i * _recordSize);
            }
            return;
        }
        int countBytes = Hdf5ByteReader.BytesNeeded(_maxRecords[depth - 1]);
        int totalBytes = depth > 1 ? Hdf5ByteReader.BytesNeeded(_cumulativeMaxRecords[depth - 1]) : 0;
        ulong[] children = new ulong[recordCount + 1];
        int[] childCounts = new int[recordCount + 1];
        for (int i = 0; i <= recordCount; i++)
        {
            children[i] = r.Offset();
            ulong count = r.UVar(countBytes);
            if (count > _maxRecords[depth - 1])
            {
                throw new SofaHdf5FormatException("HDF5 v2 B-tree child holds more records than fit (" + _where + ")");
            }
            childCounts[i] = (int)count;
            if (totalBytes > 0)
            {
                r.UVar(totalBytes);
            }
        }
        Hdf5Checksum.Verify(node, 0, r.Position, context);
        for (int i = 0; i <= recordCount; i++)
        {
            ReadNode(children[i], depth - 1, childCounts[i], records, visited);
            if (i < recordCount)
            {
                AddRecord(records, node, recordsStart + i * _recordSize);
            }
        }
    }

    private void AddRecord(List<byte[]> records, byte[] node, int start)
    {
        if (records.Count >= Hdf5Limits.MaxChunks)
        {
            throw new SofaHdf5FormatException("HDF5 v2 B-tree has too many records (" + _where + ")");
        }
        byte[] record = new byte[_recordSize];
        Buffer.BlockCopy(node, start, record, 0, _recordSize);
        records.Add(record);
    }
}
