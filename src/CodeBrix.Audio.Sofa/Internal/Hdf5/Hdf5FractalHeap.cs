using System;
using System.Collections.Generic;

namespace CodeBrix.Audio.Sofa.Internal.Hdf5;

/// <summary>
/// A fractal heap (dense link and attribute storage): the header, the doubling table of direct
/// and indirect blocks, and the three kinds of heap IDs (managed, tiny, huge). Heaps with I/O
/// filters are not supported.
/// </summary>
internal sealed class Hdf5FractalHeap
{
    private readonly Hdf5File _file;
    private readonly ulong _address;
    private readonly string _where;
    private readonly int _idLength;
    private readonly uint _maxManagedSize;
    private readonly ulong _hugeTreeAddress;
    private readonly int _tableWidth;
    private readonly ulong _startBlockSize;
    private readonly ulong _maxDirectBlockSize;
    private readonly int _maxHeapBits;
    private readonly ulong _rootAddress;
    private readonly int _rootRows;
    private readonly bool _checksummedDirectBlocks;
    private readonly int _blockOffsetBytes;
    private readonly int _maxDirectRows;
    private readonly int _idOffsetBytes;
    private readonly int _idLengthBytes;
    private readonly Dictionary<ulong, byte[]> _directBlocks = new();
    private readonly Dictionary<ulong, ulong[]> _indirectBlocks = new();
    private Dictionary<ulong, (ulong Address, ulong Length)> _hugeObjects;

    internal Hdf5FractalHeap(Hdf5File file, ulong address, string where)
    {
        _file = file;
        _address = address;
        _where = where;
        string context = "fractal heap header of " + where;
        int headerSize = 4 + 1 + 2 + 2 + 1 + 4 + file.LengthSize * 12 + file.OffsetSize * 3 + 2 + 2 + 2 + 2 + 4;
        byte[] head = file.ReadUpTo(address, headerSize + 64, context);
        Hdf5ByteReader r = file.Reader(head, context);
        r.ExpectSignature("FRHP");
        int version = r.U8();
        if (version != 0)
        {
            throw new SofaHdf5NotSupportedException("fractal heap version " + version + " (" + where + ")");
        }
        _idLength = r.U16();
        int filterLength = r.U16();
        int flags = r.U8();
        _maxManagedSize = r.U32();
        r.Length(); // next huge object ID
        _hugeTreeAddress = r.Offset();
        r.Length(); // free space in managed blocks
        r.Offset(); // free-space manager address
        r.Length(); // managed space
        r.Length(); // allocated managed space
        r.Length(); // direct block allocation iterator offset
        r.Length(); // number of managed objects
        r.Length(); // size of huge objects
        r.Length(); // number of huge objects
        r.Length(); // size of tiny objects
        r.Length(); // number of tiny objects
        _tableWidth = r.U16();
        _startBlockSize = r.Length();
        _maxDirectBlockSize = r.Length();
        _maxHeapBits = r.U16();
        r.U16(); // starting rows of the root indirect block
        _rootAddress = r.Offset();
        _rootRows = r.U16();
        if (filterLength != 0)
        {
            throw new SofaHdf5NotSupportedException("fractal heap with I/O filters (" + where + ")");
        }
        Hdf5Checksum.Verify(head, 0, r.Position, context);
        _checksummedDirectBlocks = (flags & 0x02) != 0;
        if (_tableWidth == 0 || (_tableWidth & (_tableWidth - 1)) != 0 || _tableWidth > 65536
            || !IsPowerOfTwo(_startBlockSize) || !IsPowerOfTwo(_maxDirectBlockSize) || _maxDirectBlockSize < _startBlockSize
            || _maxDirectBlockSize > Hdf5Limits.MaxMetadataBlockBytes || _maxHeapBits < 1 || _maxHeapBits > 64
            || _idLength < 2 || _idLength > 1024 || _rootRows > 64)
        {
            throw new SofaHdf5FormatException("HDF5 fractal heap header has impossible parameters (" + where + ")");
        }
        _blockOffsetBytes = (_maxHeapBits + 7) / 8;
        _maxDirectRows = Log2(_maxDirectBlockSize) - Log2(_startBlockSize) + 2;
        _idOffsetBytes = _blockOffsetBytes;
        int directOffsetBytes = (Log2(_maxDirectBlockSize) + 7) / 8;
        _idLengthBytes = Math.Min(directOffsetBytes, Hdf5ByteReader.BytesNeeded(_maxManagedSize));
    }

    private static bool IsPowerOfTwo(ulong value) => value != 0 && (value & (value - 1)) == 0;

    private static int Log2(ulong value)
    {
        int bits = 0;
        while (value > 1)
        {
            value >>= 1;
            bits++;
        }
        return bits;
    }

    private ulong RowBlockSize(int row) => row < 2 ? _startBlockSize : _startBlockSize << (row - 1);

    /// <summary>Returns the object a heap ID refers to.</summary>
    internal byte[] Read(byte[] heapId)
    {
        if (heapId.Length == 0)
        {
            throw new SofaHdf5FormatException("HDF5 empty fractal heap ID (" + _where + ")");
        }
        int first = heapId[0];
        int idVersion = first >> 6;
        int idType = (first >> 4) & 3;
        if (idVersion != 0)
        {
            throw new SofaHdf5NotSupportedException("fractal heap ID version " + idVersion + " (" + _where + ")");
        }
        string context = "fractal heap ID in " + _where;
        Hdf5ByteReader r = _file.Reader(heapId, context);
        r.U8();
        switch (idType)
        {
            case 0:
            {
                ulong offset = r.UVar(_idOffsetBytes);
                ulong length = r.UVar(_idLengthBytes);
                return ReadManaged(offset, length);
            }
            case 1:
            {
                if (_idLength >= 1 + _file.OffsetSize + _file.LengthSize)
                {
                    ulong address = r.Offset();
                    ulong length = r.Length();
                    return _file.ReadAt(address, (long)Math.Min(length, (ulong)long.MaxValue), "huge object in " + _where, Hdf5Limits.MaxDataBytes);
                }
                ulong key = r.UVar(Math.Min(_file.LengthSize, heapId.Length - 1));
                return ReadHuge(key);
            }
            case 2:
            {
                int length;
                int dataStart;
                if (_idLength <= 18)
                {
                    length = (first & 0x0F) + 1;
                    dataStart = 1;
                }
                else
                {
                    length = (((first & 0x0F) << 8) | r.U8()) + 1;
                    dataStart = 2;
                }
                if (dataStart + length > heapId.Length)
                {
                    throw new SofaHdf5FormatException("HDF5 tiny fractal heap object is longer than its ID (" + _where + ")");
                }
                byte[] tiny = new byte[length];
                Buffer.BlockCopy(heapId, dataStart, tiny, 0, length);
                return tiny;
            }
            default:
                throw new SofaHdf5FormatException("HDF5 fractal heap ID of unknown type " + idType + " (" + _where + ")");
        }
    }

    private byte[] ReadHuge(ulong key)
    {
        if (_hugeObjects == null)
        {
            if (_hugeTreeAddress == Hdf5File.UndefinedAddress)
            {
                throw new SofaHdf5FormatException("HDF5 huge fractal heap object without a huge-object index (" + _where + ")");
            }
            Hdf5BTreeV2 tree = new Hdf5BTreeV2(_file, _hugeTreeAddress, "huge objects of " + _where);
            if (tree.Type != 1)
            {
                throw new SofaHdf5NotSupportedException("huge fractal heap objects indexed by v2 B-tree type " + tree.Type + " (" + _where + ")");
            }
            Dictionary<ulong, (ulong, ulong)> map = new Dictionary<ulong, (ulong, ulong)>();
            foreach (byte[] record in tree.Records())
            {
                Hdf5ByteReader rec = _file.Reader(record, "huge object record in " + _where);
                ulong address = rec.Offset();
                ulong length = rec.Length();
                ulong id = rec.Length();
                map[id] = (address, length);
            }
            _hugeObjects = map;
        }
        if (!_hugeObjects.TryGetValue(key, out (ulong Address, ulong Length) entry))
        {
            throw new SofaHdf5FormatException("HDF5 huge fractal heap object " + key + " is missing from its index (" + _where + ")");
        }
        return _file.ReadAt(entry.Address, (long)Math.Min(entry.Length, (ulong)long.MaxValue), "huge object in " + _where, Hdf5Limits.MaxDataBytes);
    }

    private byte[] ReadManaged(ulong offset, ulong length)
    {
        if (_rootAddress == Hdf5File.UndefinedAddress)
        {
            throw new SofaHdf5FormatException("HDF5 fractal heap is empty but an object was requested (" + _where + ")");
        }
        ulong blockAddress;
        ulong blockOffset;
        ulong blockSize;
        if (_rootRows == 0)
        {
            blockAddress = _rootAddress;
            blockOffset = 0;
            blockSize = _startBlockSize;
        }
        else
        {
            (blockAddress, blockOffset, blockSize) = Locate(_rootAddress, _rootRows, 0, offset, 0);
        }
        byte[] block = DirectBlock(blockAddress, blockOffset, blockSize);
        ulong within = offset - blockOffset;
        int headerSize = 5 + _file.OffsetSize + _blockOffsetBytes + (_checksummedDirectBlocks ? 4 : 0);
        if (within < (ulong)headerSize || length == 0 || within > blockSize || length > blockSize - within)
        {
            throw new SofaHdf5FormatException("HDF5 fractal heap object lies outside its direct block (" + _where + ")");
        }
        byte[] result = new byte[length];
        Buffer.BlockCopy(block, (int)within, result, 0, (int)length);
        return result;
    }

    private (ulong Address, ulong Offset, ulong Size) Locate(ulong iblockAddress, int rows, ulong iblockOffset, ulong offset, int depth)
    {
        if (depth > 64)
        {
            throw new SofaHdf5FormatException("HDF5 fractal heap indirect blocks nest too deeply (" + _where + ")");
        }
        ulong[] entries = IndirectBlock(iblockAddress, rows, iblockOffset);
        ulong rowStart = iblockOffset;
        for (int row = 0; row < rows; row++)
        {
            ulong size = RowBlockSize(row);
            ulong rowSpan = size * (ulong)_tableWidth;
            if (offset < rowStart + rowSpan)
            {
                int column = (int)((offset - rowStart) / size);
                ulong childOffset = rowStart + (ulong)column * size;
                ulong child = entries[row * _tableWidth + column];
                if (child == Hdf5File.UndefinedAddress || child == 0)
                {
                    throw new SofaHdf5FormatException("HDF5 fractal heap object lies in an unallocated block (" + _where + ")");
                }
                if (row < _maxDirectRows)
                {
                    return (child, childOffset, size);
                }
                int childRows = Log2(size) - Log2(_startBlockSize * (ulong)_tableWidth) + 1;
                if (childRows < 1 || childRows >= rows + 64)
                {
                    throw new SofaHdf5FormatException("HDF5 fractal heap indirect block geometry is impossible (" + _where + ")");
                }
                return Locate(child, childRows, childOffset, offset, depth + 1);
            }
            rowStart += rowSpan;
        }
        throw new SofaHdf5FormatException("HDF5 fractal heap object offset " + offset + " lies past the heap's blocks (" + _where + ")");
    }

    private ulong[] IndirectBlock(ulong address, int rows, ulong expectedOffset)
    {
        if (_indirectBlocks.TryGetValue(address, out ulong[] cached))
        {
            return cached;
        }
        string context = "fractal heap indirect block of " + _where;
        long entryCount = (long)rows * _tableWidth;
        if (entryCount > 1024 * 1024)
        {
            throw new SofaHdf5FormatException("HDF5 fractal heap indirect block is impossibly large (" + _where + ")");
        }
        long size = 5 + _file.OffsetSize + _blockOffsetBytes + entryCount * _file.OffsetSize + 4;
        byte[] block = _file.ReadAt(address, size, context);
        Hdf5ByteReader r = _file.Reader(block, context);
        r.ExpectSignature("FHIB");
        r.U8();
        ulong owner = r.Offset();
        ulong blockOffset = r.UVar(_blockOffsetBytes);
        if (owner != _address || blockOffset != expectedOffset)
        {
            throw new SofaHdf5FormatException("HDF5 fractal heap indirect block does not belong where it is referenced (" + _where + ")");
        }
        ulong[] entries = new ulong[entryCount];
        for (long i = 0; i < entryCount; i++)
        {
            entries[i] = r.Offset();
        }
        Hdf5Checksum.Verify(block, 0, r.Position, context);
        _indirectBlocks[address] = entries;
        return entries;
    }

    private byte[] DirectBlock(ulong address, ulong expectedOffset, ulong size)
    {
        if (_directBlocks.TryGetValue(address, out byte[] cached))
        {
            return cached;
        }
        string context = "fractal heap direct block of " + _where;
        byte[] block = _file.ReadAt(address, (long)size, context);
        Hdf5ByteReader r = _file.Reader(block, context);
        r.ExpectSignature("FHDB");
        r.U8();
        ulong owner = r.Offset();
        ulong blockOffset = r.UVar(_blockOffsetBytes);
        if (owner != _address || blockOffset != expectedOffset)
        {
            throw new SofaHdf5FormatException("HDF5 fractal heap direct block does not belong where it is referenced (" + _where + ")");
        }
        if (_checksummedDirectBlocks)
        {
            // The checksum covers the whole block with the checksum field itself taken as zero.
            int checksumAt = r.Position;
            uint stored = r.U32();
            byte[] copy = (byte[])block.Clone();
            copy[checksumAt] = copy[checksumAt + 1] = copy[checksumAt + 2] = copy[checksumAt + 3] = 0;
            if (Hdf5Checksum.Lookup3(copy) != stored)
            {
                throw new SofaHdf5FormatException("HDF5 checksum mismatch (the file is damaged): " + context);
            }
        }
        _directBlocks[address] = block;
        return block;
    }
}
