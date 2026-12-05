using System;
using System.Collections.Generic;
using System.IO;

namespace CodeBrix.Audio.Sofa.Internal.Hdf5;

/// <summary>
/// A read-only HDF5 file opened from a seekable stream: the superblock, and the machinery every
/// other structure reader uses (bounds-checked reads, object headers, shared messages, the
/// global heap, fractal heaps). Written from the published HDF5 File Format Specification
/// version 3.0. Only the subset of the format that SOFA writers use is implemented; everything
/// else throws <see cref="SofaHdf5NotSupportedException"/> naming the feature.
/// </summary>
internal sealed class Hdf5File : IDisposable
{
    internal const ulong UndefinedAddress = ulong.MaxValue;

    private static readonly byte[] FormatSignature = { 0x89, 0x48, 0x44, 0x46, 0x0D, 0x0A, 0x1A, 0x0A };

    private readonly Stream _stream;
    private readonly bool _leaveOpen;
    private readonly long _length;
    private readonly Dictionary<ulong, Dictionary<int, byte[]>> _globalHeaps = new();
    private readonly Dictionary<ulong, Hdf5FractalHeap> _fractalHeaps = new();
    private readonly Dictionary<ulong, Hdf5ObjectHeader> _headers = new();

    private Hdf5File(Stream stream, bool leaveOpen)
    {
        _stream = stream;
        _leaveOpen = leaveOpen;
        _length = stream.Length;
    }

    internal int OffsetSize { get; private set; }

    internal int LengthSize { get; private set; }

    internal long BaseAddress { get; private set; }

    internal long SignatureOffset { get; private set; }

    internal int SuperblockVersion { get; private set; }

    internal ulong RootObjectHeaderAddress { get; private set; }

    internal long FileLength => _length;

    /// <summary>Opens the file and reads its superblock.</summary>
    internal static Hdf5File Open(Stream stream, bool leaveOpen)
    {
        if (stream == null)
        {
            throw new ArgumentNullException(nameof(stream));
        }
        if (!stream.CanRead || !stream.CanSeek)
        {
            throw new ArgumentException("The stream must be readable and seekable.", nameof(stream));
        }
        Hdf5File file = new Hdf5File(stream, leaveOpen);
        try
        {
            file.ReadSuperblock();
            return file;
        }
        catch
        {
            file.Dispose();
            throw;
        }
    }

    public void Dispose()
    {
        if (!_leaveOpen)
        {
            _stream.Dispose();
        }
    }

    // ---------------------------------------------------------------- raw reads

    /// <summary>Reads exactly <paramref name="count"/> bytes at a file-relative address, checking the bounds first.</summary>
    internal byte[] ReadAt(ulong address, long count, string context, long limit = Hdf5Limits.MaxMetadataBlockBytes)
    {
        if (address == UndefinedAddress)
        {
            throw new SofaHdf5FormatException("HDF5 structure refers to an undefined address: " + context);
        }
        if (count < 0 || count > limit)
        {
            throw new SofaHdf5FormatException("HDF5 structure claims an impossible size of " + count + " bytes: " + context);
        }
        long absolute = CheckedAbsolute(address, context);
        if (absolute > _length - count)
        {
            throw new SofaHdf5FormatException("HDF5 structure lies past the end of the file (address " + address + ", " + count + " bytes, file length " + _length + "): " + context);
        }
        byte[] buffer = new byte[count];
        _stream.Position = absolute;
        _stream.ReadExactly(buffer, 0, (int)count);
        return buffer;
    }

    /// <summary>Reads up to <paramref name="count"/> bytes (fewer at the end of the file); for structures whose size is learned while decoding them.</summary>
    internal byte[] ReadUpTo(ulong address, long count, string context)
    {
        long absolute = CheckedAbsolute(address, context);
        if (absolute >= _length)
        {
            throw new SofaHdf5FormatException("HDF5 structure lies past the end of the file (address " + address + ", file length " + _length + "): " + context);
        }
        long available = Math.Min(count, _length - absolute);
        return ReadAt(address, available, context);
    }

    private long CheckedAbsolute(ulong address, string context)
    {
        if (address == UndefinedAddress)
        {
            throw new SofaHdf5FormatException("HDF5 structure refers to an undefined address: " + context);
        }
        if (address > (ulong)long.MaxValue || (long)address > long.MaxValue - BaseAddress)
        {
            throw new SofaHdf5FormatException("HDF5 structure refers to an impossible address " + address + ": " + context);
        }
        long absolute = BaseAddress + (long)address;
        if (absolute >= _length)
        {
            throw new SofaHdf5FormatException("HDF5 structure lies past the end of the file (address " + address + ", file length " + _length + "): " + context);
        }
        return absolute;
    }

    internal Hdf5ByteReader Reader(byte[] data, string context) => new Hdf5ByteReader(data, OffsetSize, LengthSize, context);

    // ---------------------------------------------------------------- superblock

    private void ReadSuperblock()
    {
        long signatureAt = -1;
        byte[] probe = new byte[8];
        for (long at = 0; at + 8 <= _length; at = at == 0 ? 512 : at * 2)
        {
            _stream.Position = at;
            _stream.ReadExactly(probe, 0, 8);
            if (probe.AsSpan().SequenceEqual(FormatSignature))
            {
                signatureAt = at;
                break;
            }
        }
        if (signatureAt < 0)
        {
            throw new SofaHdf5FormatException("Not an HDF5 file: the HDF5 format signature was not found at offset 0, 512, 1024, 2048, ...");
        }
        SignatureOffset = signatureAt;
        _stream.Position = signatureAt + 8;
        int headerLength = (int)Math.Min(256, _length - signatureAt);
        byte[] block = new byte[headerLength];
        _stream.Position = signatureAt;
        _stream.ReadExactly(block, 0, headerLength);
        Hdf5ByteReader reader = new Hdf5ByteReader(block, 8, 8, "superblock");
        reader.Skip(8);
        int version = reader.U8();
        SuperblockVersion = version;
        ulong endOfFile;
        if (version == 0 || version == 1)
        {
            int freeSpaceVersion = reader.U8();
            int rootSymbolTableVersion = reader.U8();
            reader.Skip(1);
            int sharedHeaderVersion = reader.U8();
            OffsetSize = reader.U8();
            LengthSize = reader.U8();
            reader.Skip(1);
            CheckSizes();
            if (freeSpaceVersion != 0 || rootSymbolTableVersion != 0 || sharedHeaderVersion != 0)
            {
                throw new SofaHdf5NotSupportedException("superblock version " + version + " with free-space/symbol-table/shared-header versions " + freeSpaceVersion + "/" + rootSymbolTableVersion + "/" + sharedHeaderVersion);
            }
            reader = new Hdf5ByteReader(block, 0, block.Length, OffsetSize, LengthSize, "superblock");
            reader.Skip(16);
            reader.U16(); // group leaf node K
            reader.U16(); // group internal node K
            reader.U32(); // file consistency flags
            if (version == 1)
            {
                reader.U16(); // indexed storage internal node K
                reader.U16(); // reserved
            }
            ulong baseAddress = reader.Offset();
            reader.Offset(); // free-space info (global free-space index) address
            endOfFile = reader.Offset();
            ulong driverInfo = reader.Offset();
            reader.Offset(); // root symbol table entry: link name offset
            RootObjectHeaderAddress = reader.Offset();
            SetBase(baseAddress);
            if (driverInfo != UndefinedAddress)
            {
                throw new SofaHdf5NotSupportedException("file driver information block (multi/family file driver)");
            }
        }
        else if (version == 2 || version == 3)
        {
            OffsetSize = reader.U8();
            LengthSize = reader.U8();
            CheckSizes();
            reader = new Hdf5ByteReader(block, 0, block.Length, OffsetSize, LengthSize, "superblock");
            reader.Skip(11);
            reader.U8(); // file consistency flags
            ulong baseAddress = reader.Offset();
            reader.Offset(); // superblock extension address (holds nothing this reader needs)
            endOfFile = reader.Offset();
            RootObjectHeaderAddress = reader.Offset();
            Hdf5Checksum.Verify(block, 0, reader.Position, "superblock");
            SetBase(baseAddress);
        }
        else
        {
            throw new SofaHdf5NotSupportedException("superblock version " + version);
        }
        // The HDF5 library records the end-of-file address counting a user block too (checked
        // against files it wrote with a 512-byte user block), so it is compared with the whole
        // file length; with no user block the two readings agree.
        if (endOfFile != UndefinedAddress && endOfFile > (ulong)_length)
        {
            throw new SofaHdf5FormatException("HDF5 file is truncated: the superblock says it ends at byte " + endOfFile + ", but the file holds only " + _length + " bytes");
        }
        if (RootObjectHeaderAddress == UndefinedAddress)
        {
            throw new SofaHdf5FormatException("HDF5 superblock has no root group");
        }
    }

    private void CheckSizes()
    {
        if (!IsValidSize(OffsetSize) || !IsValidSize(LengthSize))
        {
            throw new SofaHdf5FormatException("HDF5 superblock has invalid sizes of offsets/lengths (" + OffsetSize + "/" + LengthSize + ")");
        }
    }

    private static bool IsValidSize(int size) => size == 2 || size == 4 || size == 8;

    private void SetBase(ulong baseAddress)
    {
        if (baseAddress == UndefinedAddress || baseAddress > (ulong)_length)
        {
            throw new SofaHdf5FormatException("HDF5 superblock has an impossible base address " + baseAddress);
        }
        BaseAddress = (long)baseAddress;
    }

    // ---------------------------------------------------------------- object headers

    /// <summary>Reads (and caches) the object header at <paramref name="address"/>, following every continuation chunk.</summary>
    internal Hdf5ObjectHeader ReadObjectHeader(ulong address, string path)
    {
        if (_headers.TryGetValue(address, out Hdf5ObjectHeader cached))
        {
            return cached;
        }
        string context = "object header of " + path;
        byte[] prefix = ReadUpTo(address, 4, context);
        Hdf5ObjectHeader header;
        if (prefix.Length == 4 && prefix[0] == (byte)'O' && prefix[1] == (byte)'H' && prefix[2] == (byte)'D' && prefix[3] == (byte)'R')
        {
            header = ReadObjectHeaderV2(address, context);
        }
        else if (prefix[0] == 1)
        {
            header = ReadObjectHeaderV1(address, context);
        }
        else
        {
            throw new SofaHdf5FormatException("HDF5 object header has neither the version-1 nor the version-2 layout: " + context);
        }
        _headers[address] = header;
        return header;
    }

    private Hdf5ObjectHeader ReadObjectHeaderV1(ulong address, string context)
    {
        byte[] prefix = ReadAt(address, 16, context);
        Hdf5ByteReader reader = Reader(prefix, context);
        reader.U8(); // version 1
        reader.U8();
        reader.U16(); // number of messages (the chunks are parsed to their ends instead)
        reader.U32(); // reference count
        uint size = reader.U32();
        List<Hdf5Message> messages = new List<Hdf5Message>();
        Queue<(ulong Address, ulong Length)> chunks = new Queue<(ulong, ulong)>();
        chunks.Enqueue((address + 16, size));
        HashSet<ulong> seen = new HashSet<ulong> { address + 16 };
        int chunkCount = 0;
        while (chunks.Count > 0)
        {
            (ulong chunkAddress, ulong chunkLength) = chunks.Dequeue();
            if (++chunkCount > Hdf5Limits.MaxObjectHeaderChunks)
            {
                throw new SofaHdf5FormatException("HDF5 object header has too many continuation chunks: " + context);
            }
            if (chunkLength == 0)
            {
                continue;
            }
            byte[] chunk = ReadAt(chunkAddress, (long)Math.Min(chunkLength, (ulong)long.MaxValue), context);
            Hdf5ByteReader r = Reader(chunk, context);
            while (r.Remaining >= 8)
            {
                int type = r.U16();
                int messageSize = r.U16();
                int flags = r.U8();
                r.Skip(3);
                byte[] data = r.Bytes(messageSize);
                AddMessage(messages, type, flags, data, chunks, seen, context);
            }
        }
        return new Hdf5ObjectHeader(address, 1, messages);
    }

    private Hdf5ObjectHeader ReadObjectHeaderV2(ulong address, string context)
    {
        byte[] prefix = ReadUpTo(address, 32, context);
        Hdf5ByteReader reader = Reader(prefix, context);
        reader.ExpectSignature("OHDR");
        int version = reader.U8();
        if (version != 2)
        {
            throw new SofaHdf5NotSupportedException("object header version " + version + " (" + context + ")");
        }
        int flags = reader.U8();
        if ((flags & 0x20) != 0)
        {
            reader.Skip(16);
        }
        if ((flags & 0x10) != 0)
        {
            reader.Skip(4);
        }
        bool trackOrder = (flags & 0x04) != 0;
        ulong chunkSize = reader.UVar(1 << (flags & 3));
        int prefixLength = reader.Position;
        if (chunkSize > Hdf5Limits.MaxMetadataBlockBytes)
        {
            throw new SofaHdf5FormatException("HDF5 object header chunk claims an impossible size of " + chunkSize + " bytes: " + context);
        }
        byte[] first = ReadAt(address, prefixLength + (long)chunkSize + 4, context);
        Hdf5Checksum.Verify(first, 0, prefixLength + (int)chunkSize, context);
        List<Hdf5Message> messages = new List<Hdf5Message>();
        Queue<(ulong Address, ulong Length)> chunks = new Queue<(ulong, ulong)>();
        HashSet<ulong> seen = new HashSet<ulong> { address };
        ParseV2Messages(new Hdf5ByteReader(first, prefixLength, (int)chunkSize, OffsetSize, LengthSize, context), trackOrder, messages, chunks, seen, context);
        int chunkCount = 1;
        while (chunks.Count > 0)
        {
            (ulong chunkAddress, ulong chunkLength) = chunks.Dequeue();
            if (++chunkCount > Hdf5Limits.MaxObjectHeaderChunks)
            {
                throw new SofaHdf5FormatException("HDF5 object header has too many continuation chunks: " + context);
            }
            if (chunkLength < 8)
            {
                throw new SofaHdf5FormatException("HDF5 object header continuation chunk is too small: " + context);
            }
            byte[] chunk = ReadAt(chunkAddress, (long)Math.Min(chunkLength, (ulong)long.MaxValue), context);
            Hdf5ByteReader r = Reader(chunk, context);
            r.ExpectSignature("OCHK");
            Hdf5Checksum.Verify(chunk, 0, chunk.Length - 4, context + " (continuation chunk)");
            ParseV2Messages(new Hdf5ByteReader(chunk, 4, chunk.Length - 8, OffsetSize, LengthSize, context), trackOrder, messages, chunks, seen, context);
        }
        return new Hdf5ObjectHeader(address, 2, messages);
    }

    private void ParseV2Messages(Hdf5ByteReader r, bool trackOrder, List<Hdf5Message> messages, Queue<(ulong, ulong)> chunks, HashSet<ulong> seen, string context)
    {
        int prefix = trackOrder ? 6 : 4;
        while (r.Remaining >= prefix)
        {
            int type = r.U8();
            int size = r.U16();
            int flags = r.U8();
            if (trackOrder)
            {
                r.U16();
            }
            byte[] data = r.Bytes(size);
            AddMessage(messages, type, flags, data, chunks, seen, context);
        }
    }

    private void AddMessage(List<Hdf5Message> messages, int type, int flags, byte[] data, Queue<(ulong, ulong)> chunks, HashSet<ulong> seen, string context)
    {
        if (messages.Count >= Hdf5Limits.MaxMessagesPerObject)
        {
            throw new SofaHdf5FormatException("HDF5 object header has too many messages: " + context);
        }
        if (type == Hdf5MessageType.Continuation)
        {
            Hdf5ByteReader c = Reader(data, context + " (continuation message)");
            ulong chunkAddress = c.Offset();
            ulong chunkLength = c.Length();
            if (!seen.Add(chunkAddress))
            {
                throw new SofaHdf5FormatException("HDF5 object header continuation chunks form a cycle: " + context);
            }
            chunks.Enqueue((chunkAddress, chunkLength));
            return;
        }
        if (type == Hdf5MessageType.Nil)
        {
            return;
        }
        if (type > Hdf5MessageType.FileSpaceInfo && (flags & 0x80) != 0)
        {
            throw new SofaHdf5NotSupportedException("object header message type " + type + " marked 'fail if unknown' (" + context + ")");
        }
        messages.Add(new Hdf5Message(type, flags, data));
    }

    /// <summary>
    /// Returns the data of a message, following a shared-message reference to the object header
    /// that holds the real message when the message is shared.
    /// </summary>
    internal byte[] ResolveMessageData(Hdf5Message message, string where)
    {
        return message.IsShared ? ResolveShared(message.Data, message.Type, where, 0) : message.Data;
    }

    /// <summary>Resolves the encoded shared-message reference <paramref name="shared"/> of message type <paramref name="type"/>.</summary>
    internal byte[] ResolveShared(byte[] shared, int type, string where, int depth)
    {
        if (depth > 8)
        {
            throw new SofaHdf5FormatException("HDF5 shared messages refer to each other in a cycle on " + where);
        }
        Hdf5ByteReader r = Reader(shared, "shared message on " + where);
        int version = r.U8();
        int kind = r.U8();
        ulong target;
        if (version == 1)
        {
            r.Skip(6);
            if (kind != 0)
            {
                throw new SofaHdf5NotSupportedException("shared message version 1 of kind " + kind + " on " + where);
            }
            target = r.Offset();
        }
        else if (version == 2)
        {
            if (kind != 0)
            {
                throw new SofaHdf5NotSupportedException("shared message version 2 of kind " + kind + " on " + where);
            }
            target = r.Offset();
        }
        else if (version == 3)
        {
            if (kind == 1)
            {
                throw new SofaHdf5NotSupportedException("shared object header message stored in the shared-message heap (SOHM) on " + where);
            }
            if (kind != 2)
            {
                throw new SofaHdf5FormatException("HDF5 shared message of kind " + kind + " on " + where);
            }
            target = r.Offset();
        }
        else
        {
            throw new SofaHdf5NotSupportedException("shared message version " + version + " on " + where);
        }
        Hdf5ObjectHeader header = ReadObjectHeader(target, "committed object referenced from " + where);
        Hdf5Message real = header.Find(type);
        if (real == null)
        {
            throw new SofaHdf5FormatException("HDF5 shared message points at an object without a message of type " + type + " on " + where);
        }
        return real.IsShared ? ResolveShared(real.Data, type, where, depth + 1) : real.Data;
    }

    // ---------------------------------------------------------------- objects

    /// <summary>The root group.</summary>
    internal Hdf5Group Root => new Hdf5Group(this, RootObjectHeaderAddress, "/");

    /// <summary>Opens the object at <paramref name="address"/> as a group or dataset (a dataset has a layout message).</summary>
    internal Hdf5Object OpenObject(ulong address, string path)
    {
        Hdf5ObjectHeader header = ReadObjectHeader(address, path);
        if (header.Find(Hdf5MessageType.Layout) != null)
        {
            return new Hdf5Dataset(this, address, path);
        }
        if (header.Find(Hdf5MessageType.Datatype) != null && header.Find(Hdf5MessageType.Dataspace) == null)
        {
            return new Hdf5CommittedDatatype(this, address, path);
        }
        return new Hdf5Group(this, address, path);
    }

    // ---------------------------------------------------------------- heaps

    /// <summary>Returns the fractal heap whose header is at <paramref name="address"/>.</summary>
    internal Hdf5FractalHeap FractalHeap(ulong address, string where)
    {
        if (!_fractalHeaps.TryGetValue(address, out Hdf5FractalHeap heap))
        {
            heap = new Hdf5FractalHeap(this, address, where);
            _fractalHeaps[address] = heap;
        }
        return heap;
    }

    /// <summary>Returns object <paramref name="index"/> of the global heap collection at <paramref name="collection"/>.</summary>
    internal byte[] GlobalHeapObject(ulong collection, int index, string where)
    {
        if (!_globalHeaps.TryGetValue(collection, out Dictionary<int, byte[]> objects))
        {
            objects = ReadGlobalHeap(collection, where);
            _globalHeaps[collection] = objects;
        }
        if (!objects.TryGetValue(index, out byte[] value))
        {
            throw new SofaHdf5FormatException("HDF5 global heap object " + index + " is missing from the collection at " + collection + " (" + where + ")");
        }
        return value;
    }

    private Dictionary<int, byte[]> ReadGlobalHeap(ulong address, string where)
    {
        string context = "global heap collection for " + where;
        byte[] head = ReadAt(address, 8 + LengthSize, context);
        Hdf5ByteReader h = Reader(head, context);
        h.ExpectSignature("GCOL");
        int version = h.U8();
        if (version != 1)
        {
            throw new SofaHdf5NotSupportedException("global heap collection version " + version + " (" + where + ")");
        }
        h.Skip(3);
        ulong size = h.Length();
        if (size < (ulong)(8 + LengthSize) || size > Hdf5Limits.MaxMetadataBlockBytes)
        {
            throw new SofaHdf5FormatException("HDF5 global heap collection has an impossible size " + size + " (" + where + ")");
        }
        byte[] block = ReadAt(address, (long)size, context);
        Hdf5ByteReader r = Reader(block, context);
        r.Skip(8 + LengthSize);
        Dictionary<int, byte[]> objects = new Dictionary<int, byte[]>();
        while (r.Remaining >= 8 + LengthSize)
        {
            int index = r.U16();
            r.U16(); // reference count
            r.Skip(4);
            ulong objectSize = r.Length();
            if (index == 0)
            {
                break; // free space: the rest of the collection
            }
            if (objectSize > (ulong)r.Remaining)
            {
                throw new SofaHdf5FormatException("HDF5 global heap object " + index + " runs past its collection (" + where + ")");
            }
            byte[] data = r.Bytes((long)objectSize);
            objects[index] = data;
            int pad = (int)((8 - (objectSize % 8)) % 8);
            if (pad > r.Remaining)
            {
                break;
            }
            r.Skip(pad);
        }
        return objects;
    }
}
