using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;

namespace CodeBrix.Audio.Sofa.Tests.Fixtures;

/// <summary>How the test writer stores a group's links.</summary>
public enum TestLinkStorage
{
    /// <summary>Old-style symbol table: v1 B-tree + local heap + symbol table node.</summary>
    SymbolTable,

    /// <summary>Link messages in the object header.</summary>
    Compact,

    /// <summary>Fractal heap + v2 B-tree name index.</summary>
    Dense,
}

/// <summary>How the test writer stores the root group's attributes.</summary>
public enum TestAttributeStorage
{
    Compact,
    Dense,
}

/// <summary>Dataset storage layouts the test writer produces.</summary>
public enum TestLayout
{
    Contiguous,
    Compact,
    Chunked,
}

/// <summary>Element types the test writer produces.</summary>
public enum TestNumberType
{
    Float64LE,
    Float64BE,
    Float32LE,
    Float32BE,
    Int32LE,
    Int16BE,
}

/// <summary>An attribute for the test writer: text (fixed or variable length), numbers, or a value-less (null dataspace) attribute.</summary>
internal sealed class TestAttribute
{
    internal string Name { get; init; }

    internal string Text { get; init; }

    internal bool VariableLength { get; init; }

    /// <summary>String padding: 0 null-terminated, 1 null-padded, 2 space-padded.</summary>
    internal int Padding { get; init; } = 1;

    internal double[] Numbers { get; init; }

    internal TestNumberType NumberType { get; init; } = TestNumberType.Float64LE;

    internal bool NullDataspace { get; init; }

    internal static TestAttribute Of(string name, string text, bool variableLength = false) => new TestAttribute { Name = name, Text = text, VariableLength = variableLength };
}

/// <summary>A dataset for the test writer.</summary>
internal sealed class TestDataset
{
    internal string Name { get; init; }

    internal double[] Values { get; init; }

    internal ulong[] Dimensions { get; init; }

    /// <summary>Dimensions written into the dataspace message when they must differ from the data (for malformed fixtures).</summary>
    internal ulong[] DeclaredDimensions { get; init; }

    internal TestNumberType Type { get; init; } = TestNumberType.Float64LE;

    internal TestLayout Layout { get; init; } = TestLayout.Contiguous;

    internal ulong[] ChunkDimensions { get; init; }

    internal bool Shuffle { get; init; }

    internal int? Deflate { get; init; }

    internal bool Fletcher32 { get; init; }

    /// <summary>Extra filter ids listed (after the others) in the pipeline but never applied; for unsupported-filter fixtures.</summary>
    internal int[] ExtraFilterIds { get; init; } = Array.Empty<int>();

    /// <summary>Linear indices of chunks that are not written (left unallocated).</summary>
    internal int[] SkippedChunks { get; init; } = Array.Empty<int>();

    /// <summary>A fill value written into a fill value message, or null for none.</summary>
    internal double? FillValue { get; init; }

    internal List<TestAttribute> Attributes { get; init; } = new();
}

/// <summary>
/// A small HDF5 writer for the tests, written from the HDF5 File Format Specification 3.0. It
/// produces files covering the feature combinations the reader supports (superblock 0/1/2/3,
/// object header v1/v2, symbol-table / compact / dense groups, compact / dense attributes,
/// contiguous / compact / chunked datasets with deflate, shuffle and Fletcher32, fixed and
/// variable-length strings, float32/float64 in both byte orders). Sizes of offsets and lengths
/// are always 8. Everything is built in memory; nothing is written to disk.
/// </summary>
internal sealed class Hdf5TestWriter
{
    private const ulong Undefined = ulong.MaxValue;

    private TestByteBuffer _buffer;
    private long _base;
    private readonly Dictionary<string, (ulong Collection, int Index)> _globalHeapStrings = new();

    internal int SuperblockVersion { get; init; } = 2;

    internal int ObjectHeaderVersion { get; init; } = 2;

    internal TestLinkStorage Links { get; init; } = TestLinkStorage.Compact;

    internal TestAttributeStorage RootAttributeStorage { get; init; } = TestAttributeStorage.Compact;

    /// <summary>Bytes of user block before the superblock (0, or a power of two from 512).</summary>
    internal int UserBlock { get; init; }

    internal bool ChecksumHeapDirectBlocks { get; init; } = true;

    /// <summary>Adds a sub-group "loop" whose only link points back at the root group (a legal cycle).</summary>
    internal bool AddCyclicSubgroup { get; init; }

    /// <summary>Gives the root object header a continuation chunk that continues into itself (a corrupt cycle; object header v2 only).</summary>
    internal bool CyclicContinuation { get; init; }

    internal List<TestAttribute> RootAttributes { get; } = new();

    internal List<TestDataset> Datasets { get; } = new();

    /// <summary>File-relative addresses of the objects written, by name ("/" is the root), filled by <see cref="Build"/>.</summary>
    internal Dictionary<string, ulong> Addresses { get; } = new();

    internal byte[] Build()
    {
        _buffer = new TestByteBuffer();
        _buffer.Zeros(UserBlock);
        _base = UserBlock;
        _buffer.Zeros(128); // superblock, patched at the end

        WriteGlobalHeap();

        List<(string Name, ulong Address)> members = new List<(string, ulong)>();
        foreach (TestDataset dataset in Datasets)
        {
            ulong address = WriteDataset(dataset);
            Addresses[dataset.Name] = address;
            members.Add((dataset.Name, address));
        }
        long loopPlaceholder = -1;
        ulong loopAddress = 0;
        if (AddCyclicSubgroup)
        {
            // A compact group whose single hard link "back" points at the root (patched below).
            List<byte[]> messages = new List<byte[]> { LinkInfoMessage(Undefined, Undefined), GroupInfoMessage(), LinkMessage("back", 0) };
            loopAddress = WriteObjectHeader(messages, out long[] messageStarts);
            loopPlaceholder = messageStarts[2] + 8; // version, flags, character set, name length, "back"
            Addresses["loop"] = loopAddress;
            members.Add(("loop", loopAddress));
        }

        List<byte[]> rootMessages = new List<byte[]>();
        switch (Links)
        {
            case TestLinkStorage.SymbolTable:
                rootMessages.Add(WriteSymbolTable(members));
                break;
            case TestLinkStorage.Compact:
                rootMessages.Add(LinkInfoMessage(Undefined, Undefined));
                rootMessages.Add(GroupInfoMessage());
                foreach ((string name, ulong address) in members)
                {
                    rootMessages.Add(LinkMessage(name, address));
                }
                break;
            case TestLinkStorage.Dense:
            {
                (ulong heap, ulong tree) = WriteDense(members.Select(m => (m.Name, LinkMessage(m.Name, m.Address))).ToList(), 5);
                rootMessages.Add(LinkInfoMessage(heap, tree));
                rootMessages.Add(GroupInfoMessage());
                break;
            }
        }
        if (RootAttributeStorage == TestAttributeStorage.Compact)
        {
            foreach (TestAttribute attribute in RootAttributes)
            {
                rootMessages.Add(AttributeMessage(attribute));
            }
        }
        else
        {
            (ulong heap, ulong tree) = WriteDense(RootAttributes.Select(a => (a.Name, AttributeMessage(a))).ToList(), 8);
            rootMessages.Add(AttributeInfoMessage(heap, tree));
        }
        ulong root = WriteObjectHeader(rootMessages, out _, CyclicContinuation);
        Addresses["/"] = root;

        if (loopPlaceholder >= 0)
        {
            _buffer.PatchU64(loopPlaceholder, root);
            if (ObjectHeaderVersion == 2)
            {
                RechecksumObjectHeader(loopAddress);
            }
        }

        WriteSuperblock(root);
        return _buffer.ToArray();
    }

    private ulong Here => (ulong)(_buffer.Length - _base);

    // ------------------------------------------------------------------ superblock

    private void WriteSuperblock(ulong root)
    {
        TestByteBuffer sb = new TestByteBuffer();
        sb.Bytes(new byte[] { 0x89, 0x48, 0x44, 0x46, 0x0D, 0x0A, 0x1A, 0x0A });
        ulong endOfFile = (ulong)_buffer.Length;
        if (SuperblockVersion <= 1)
        {
            sb.U8(SuperblockVersion);
            sb.U8(0); // free-space version
            sb.U8(0); // root symbol table entry version
            sb.U8(0);
            sb.U8(0); // shared header version
            sb.U8(8);
            sb.U8(8);
            sb.U8(0);
            sb.U16(4); // group leaf node K
            sb.U16(16); // group internal node K
            sb.U32(0); // consistency flags
            if (SuperblockVersion == 1)
            {
                sb.U16(32); // indexed storage internal node K
                sb.U16(0);
            }
            sb.U64((ulong)_base);
            sb.U64(Undefined); // free space info
            sb.U64(endOfFile);
            sb.U64(Undefined); // driver info
            // Root group symbol table entry.
            sb.U64(0);
            sb.U64(root);
            sb.U32(0); // cache type
            sb.U32(0);
            sb.Zeros(16);
        }
        else
        {
            sb.U8(SuperblockVersion);
            sb.U8(8);
            sb.U8(8);
            sb.U8(0);
            sb.U64((ulong)_base);
            sb.U64(Undefined); // superblock extension
            sb.U64(endOfFile);
            sb.U64(root);
            sb.Checksum(0);
        }
        _buffer.PatchBytes(_base, sb.ToArray());
    }

    // ------------------------------------------------------------------ object headers

    private ulong WriteObjectHeader(List<byte[]> messages, out long[] messageStarts, bool cyclicContinuation = false)
    {
        // messages[i] = [type(2 bytes LE)] + data; the writer adds the prefix for each version.
        messageStarts = new long[messages.Count];
        ulong address = Here;
        long start = _buffer.Length;
        if (ObjectHeaderVersion == 1)
        {
            long size = 0;
            foreach (byte[] message in messages)
            {
                size += 8 + Pad8(message.Length - 2);
            }
            _buffer.U8(1);
            _buffer.U8(0);
            _buffer.U16(messages.Count);
            _buffer.U32(1);
            _buffer.U32((uint)size);
            _buffer.U32(0); // alignment to 16
            for (int i = 0; i < messages.Count; i++)
            {
                byte[] message = messages[i];
                int dataLength = message.Length - 2;
                _buffer.U16(message[0] | (message[1] << 8));
                _buffer.U16(Pad8(dataLength));
                _buffer.U8(0);
                _buffer.Zeros(3);
                messageStarts[i] = _buffer.Length;
                _buffer.Bytes(message.Skip(2).ToArray());
                _buffer.Zeros(Pad8(dataLength) - dataLength);
            }
            return address;
        }
        long body = 0;
        foreach (byte[] message in messages)
        {
            body += 4 + message.Length - 2;
        }
        if (cyclicContinuation)
        {
            body += 4 + 16;
        }
        _buffer.Ascii("OHDR");
        _buffer.U8(2);
        _buffer.U8(2); // 4-byte chunk size
        _buffer.U32((uint)body);
        for (int i = 0; i < messages.Count; i++)
        {
            byte[] message = messages[i];
            _buffer.U8(message[0]);
            _buffer.U16(message.Length - 2);
            _buffer.U8(0);
            messageStarts[i] = _buffer.Length;
            _buffer.Bytes(message.Skip(2).ToArray());
        }
        long continuationAt = -1;
        if (cyclicContinuation)
        {
            _buffer.U8(0x10);
            _buffer.U16(16);
            _buffer.U8(0);
            continuationAt = _buffer.Length;
            _buffer.U64(0);
            _buffer.U64(0);
        }
        _buffer.Checksum(start);
        if (cyclicContinuation)
        {
            // A continuation chunk whose only message continues into the chunk itself.
            ulong chunk = Here;
            long chunkStart = _buffer.Length;
            _buffer.Ascii("OCHK");
            _buffer.U8(0x10);
            _buffer.U16(16);
            _buffer.U8(0);
            _buffer.U64(chunk);
            _buffer.U64(4 + 4 + 16 + 4);
            _buffer.Checksum(chunkStart);
            _buffer.PatchU64(continuationAt, chunk);
            _buffer.PatchU64(continuationAt + 8, 4 + 4 + 16 + 4);
            RechecksumObjectHeader(address);
        }
        return address;
    }

    private void RechecksumObjectHeader(ulong address)
    {
        long start = (long)address + _base;
        byte[] all = _buffer.ToArray();
        uint chunkSize = BitConverter.ToUInt32(all, (int)start + 6);
        long length = 10 + chunkSize;
        uint sum = TestByteBuffer.TestChecksum(all.AsSpan((int)start, (int)length).ToArray());
        _buffer.PatchU32(start + length, sum);
    }

    private static int Pad8(int length) => (length + 7) / 8 * 8;

    private static TestByteBuffer Message(int type)
    {
        TestByteBuffer m = new TestByteBuffer();
        m.U16(type);
        return m;
    }

    // ------------------------------------------------------------------ messages

    private byte[] DataspaceMessage(ulong[] dims, bool nullSpace = false)
    {
        TestByteBuffer m = Message(0x01);
        if (ObjectHeaderVersion == 1 && !nullSpace)
        {
            m.U8(1);
            m.U8(dims.Length);
            m.U8(0);
            m.U8(0);
            m.U32(0);
        }
        else
        {
            m.U8(2);
            m.U8(nullSpace ? 0 : dims.Length);
            m.U8(0);
            m.U8(nullSpace ? 2 : dims.Length == 0 ? 0 : 1);
        }
        if (!nullSpace)
        {
            foreach (ulong d in dims)
            {
                m.U64(d);
            }
        }
        return m.ToArray();
    }

    private static byte[] NumberTypeBytes(TestNumberType type)
    {
        TestByteBuffer t = new TestByteBuffer();
        switch (type)
        {
            case TestNumberType.Float64LE:
            case TestNumberType.Float64BE:
            {
                bool be = type == TestNumberType.Float64BE;
                t.U8(0x11);
                t.U8((be ? 1 : 0) | 0x20);
                t.U8(63);
                t.U8(0);
                t.U32(8);
                t.U16(0);
                t.U16(64);
                t.U8(52);
                t.U8(11);
                t.U8(0);
                t.U8(52);
                t.U32(1023);
                break;
            }
            case TestNumberType.Float32LE:
            case TestNumberType.Float32BE:
            {
                bool be = type == TestNumberType.Float32BE;
                t.U8(0x11);
                t.U8((be ? 1 : 0) | 0x20);
                t.U8(31);
                t.U8(0);
                t.U32(4);
                t.U16(0);
                t.U16(32);
                t.U8(23);
                t.U8(8);
                t.U8(0);
                t.U8(23);
                t.U32(127);
                break;
            }
            case TestNumberType.Int32LE:
                t.U8(0x10);
                t.U8(0x08);
                t.U8(0);
                t.U8(0);
                t.U32(4);
                t.U16(0);
                t.U16(32);
                break;
            case TestNumberType.Int16BE:
                t.U8(0x10);
                t.U8(0x09);
                t.U8(0);
                t.U8(0);
                t.U32(2);
                t.U16(0);
                t.U16(16);
                break;
        }
        return t.ToArray();
    }

    internal static int SizeOf(TestNumberType type) => type switch
    {
        TestNumberType.Float64LE or TestNumberType.Float64BE => 8,
        TestNumberType.Float32LE or TestNumberType.Float32BE or TestNumberType.Int32LE => 4,
        _ => 2,
    };

    internal static byte[] Encode(TestNumberType type, double value)
    {
        byte[] bytes = type switch
        {
            TestNumberType.Float64LE or TestNumberType.Float64BE => BitConverter.GetBytes(value),
            TestNumberType.Float32LE or TestNumberType.Float32BE => BitConverter.GetBytes((float)value),
            TestNumberType.Int32LE => BitConverter.GetBytes((int)value),
            _ => BitConverter.GetBytes((short)value),
        };
        if (!BitConverter.IsLittleEndian)
        {
            Array.Reverse(bytes);
        }
        if (type == TestNumberType.Float64BE || type == TestNumberType.Float32BE || type == TestNumberType.Int16BE)
        {
            Array.Reverse(bytes);
        }
        return bytes;
    }

    private static byte[] FixedStringType(int size, int padding)
    {
        TestByteBuffer t = new TestByteBuffer();
        t.U8(0x13);
        t.U8(padding & 0x0F);
        t.U8(0);
        t.U8(0);
        t.U32((uint)size);
        return t.ToArray();
    }

    private static byte[] VariableStringType()
    {
        TestByteBuffer t = new TestByteBuffer();
        t.U8(0x19);
        t.U8(0x01); // string, null-terminated padding
        t.U8(0x01); // UTF-8
        t.U8(0);
        t.U32(16);
        // Base type: unsigned 8-bit integer.
        t.U8(0x10);
        t.U8(0);
        t.U8(0);
        t.U8(0);
        t.U32(1);
        t.U16(0);
        t.U16(8);
        return t.ToArray();
    }

    private byte[] AttributeMessage(TestAttribute attribute)
    {
        byte[] name = Encoding.UTF8.GetBytes(attribute.Name + "\0");
        byte[] type;
        byte[] space;
        byte[] data;
        if (attribute.Text != null)
        {
            if (attribute.VariableLength)
            {
                type = VariableStringType();
                (ulong collection, int index) = _globalHeapStrings[attribute.Text];
                TestByteBuffer d = new TestByteBuffer();
                d.U32((uint)Encoding.UTF8.GetByteCount(attribute.Text));
                d.U64(collection);
                d.U32((uint)index);
                data = d.ToArray();
            }
            else
            {
                byte[] text = Encoding.UTF8.GetBytes(attribute.Text);
                int size = Math.Max(1, text.Length);
                type = FixedStringType(size, attribute.Padding);
                data = new byte[size];
                Array.Copy(text, data, text.Length);
            }
            space = attribute.NullDataspace ? DataspaceMessage(Array.Empty<ulong>(), true) : DataspaceMessage(Array.Empty<ulong>());
            if (attribute.NullDataspace)
            {
                data = Array.Empty<byte>();
            }
        }
        else
        {
            type = NumberTypeBytes(attribute.NumberType);
            space = DataspaceMessage(new[] { (ulong)attribute.Numbers.Length });
            data = attribute.Numbers.SelectMany(v => Encode(attribute.NumberType, v)).ToArray();
        }
        space = space.Skip(2).ToArray();
        TestByteBuffer m = Message(0x0C);
        if (ObjectHeaderVersion == 1)
        {
            m.U8(1);
            m.U8(0);
            m.U16(name.Length);
            m.U16(type.Length);
            m.U16(space.Length);
            m.Bytes(name);
            m.Zeros(Pad8(name.Length) - name.Length);
            m.Bytes(type);
            m.Zeros(Pad8(type.Length) - type.Length);
            m.Bytes(space);
            m.Zeros(Pad8(space.Length) - space.Length);
        }
        else
        {
            m.U8(3);
            m.U8(0);
            m.U16(name.Length);
            m.U16(type.Length);
            m.U16(space.Length);
            m.U8(1); // UTF-8 name
            m.Bytes(name);
            m.Bytes(type);
            m.Bytes(space);
        }
        m.Bytes(data);
        return m.ToArray();
    }

    private static byte[] LinkInfoMessage(ulong heap, ulong tree)
    {
        TestByteBuffer m = Message(0x02);
        m.U8(0);
        m.U8(0);
        m.U64(heap);
        m.U64(tree);
        return m.ToArray();
    }

    private static byte[] GroupInfoMessage()
    {
        TestByteBuffer m = Message(0x0A);
        m.U8(0);
        m.U8(0);
        return m.ToArray();
    }

    private static byte[] AttributeInfoMessage(ulong heap, ulong tree)
    {
        TestByteBuffer m = Message(0x15);
        m.U8(0);
        m.U8(0);
        m.U64(heap);
        m.U64(tree);
        return m.ToArray();
    }

    private static byte[] LinkMessage(string name, ulong address)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(name);
        TestByteBuffer m = Message(0x06);
        m.U8(1);
        m.U8(0x10); // character set present, 1-byte name length, hard link
        m.U8(1); // UTF-8
        m.U8(bytes.Length);
        m.Bytes(bytes);
        m.U64(address);
        return m.ToArray();
    }

    // ------------------------------------------------------------------ global heap

    private void WriteGlobalHeap()
    {
        List<string> strings = RootAttributes.Concat(Datasets.SelectMany(d => d.Attributes))
            .Where(a => a.Text != null && a.VariableLength)
            .Select(a => a.Text)
            .Distinct()
            .ToList();
        if (strings.Count == 0)
        {
            return;
        }
        ulong collection = Here;
        long start = _buffer.Length;
        _buffer.Ascii("GCOL");
        _buffer.U8(1);
        _buffer.Zeros(3);
        long sizeAt = _buffer.Length;
        _buffer.U64(0);
        for (int i = 0; i < strings.Count; i++)
        {
            byte[] bytes = Encoding.UTF8.GetBytes(strings[i]);
            _buffer.U16(i + 1);
            _buffer.U16(1);
            _buffer.U32(0);
            _buffer.U64((ulong)bytes.Length);
            _buffer.Bytes(bytes);
            _buffer.Zeros(Pad8(bytes.Length) - bytes.Length);
            _globalHeapStrings[strings[i]] = (collection, i + 1);
        }
        // Free-space object (index 0) filling the rest of a 4096-byte minimum collection.
        long used = _buffer.Length - start;
        long total = Math.Max(4096, Pad8((int)used) + 16);
        _buffer.U16(0);
        _buffer.U16(0);
        _buffer.U32(0);
        _buffer.U64((ulong)(total - used));
        _buffer.Zeros(total - used - 16);
        _buffer.PatchU64(sizeAt, (ulong)total);
    }

    // ------------------------------------------------------------------ datasets

    private ulong WriteDataset(TestDataset dataset)
    {
        int elementSize = SizeOf(dataset.Type);
        byte[] raw = dataset.Values.SelectMany(v => Encode(dataset.Type, v)).ToArray();
        List<byte[]> messages = new List<byte[]>
        {
            DataspaceMessage(dataset.DeclaredDimensions ?? dataset.Dimensions),
        };
        TestByteBuffer type = Message(0x03);
        type.Bytes(NumberTypeBytes(dataset.Type));
        messages.Add(type.ToArray());
        if (dataset.FillValue.HasValue)
        {
            TestByteBuffer fill = Message(0x05);
            fill.U8(3);
            fill.U8(0x20 | 0x02); // fill value defined, incremental allocation
            byte[] value = Encode(dataset.Type, dataset.FillValue.Value);
            fill.U32((uint)value.Length);
            fill.Bytes(value);
            messages.Add(fill.ToArray());
        }
        TestByteBuffer layout = Message(0x08);
        layout.U8(3);
        switch (dataset.Layout)
        {
            case TestLayout.Compact:
                layout.U8(0);
                layout.U16(raw.Length);
                layout.Bytes(raw);
                break;
            case TestLayout.Contiguous:
            {
                ulong address = Here;
                _buffer.Bytes(raw);
                layout.U8(1);
                layout.U64(address);
                layout.U64((ulong)raw.Length);
                break;
            }
            case TestLayout.Chunked:
            {
                ulong tree = WriteChunks(dataset, raw, elementSize);
                layout.U8(2);
                layout.U8(dataset.Dimensions.Length + 1);
                layout.U64(tree);
                foreach (ulong c in dataset.ChunkDimensions)
                {
                    layout.U32((uint)c);
                }
                layout.U32((uint)elementSize);
                break;
            }
        }
        messages.Add(layout.ToArray());
        List<(int Id, uint[] ClientData, string Name)> filters = Filters(dataset, elementSize);
        if (filters.Count > 0)
        {
            TestByteBuffer pipeline = Message(0x0B);
            if (ObjectHeaderVersion == 1)
            {
                pipeline.U8(1);
                pipeline.U8(filters.Count);
                pipeline.Zeros(6);
                foreach ((int id, uint[] cd, string name) in filters)
                {
                    byte[] nameBytes = Encoding.ASCII.GetBytes(name + "\0");
                    int padded = Pad8(nameBytes.Length);
                    pipeline.U16(id);
                    pipeline.U16(padded);
                    pipeline.U16(0);
                    pipeline.U16(cd.Length);
                    pipeline.Bytes(nameBytes);
                    pipeline.Zeros(padded - nameBytes.Length);
                    foreach (uint v in cd)
                    {
                        pipeline.U32(v);
                    }
                    if (cd.Length % 2 == 1)
                    {
                        pipeline.U32(0);
                    }
                }
            }
            else
            {
                pipeline.U8(2);
                pipeline.U8(filters.Count);
                foreach ((int id, uint[] cd, string name) in filters)
                {
                    pipeline.U16(id);
                    if (id >= 256)
                    {
                        byte[] nameBytes = Encoding.ASCII.GetBytes(name + "\0");
                        pipeline.U16(nameBytes.Length);
                        pipeline.U16(0);
                        pipeline.U16(cd.Length);
                        pipeline.Bytes(nameBytes);
                    }
                    else
                    {
                        pipeline.U16(0);
                        pipeline.U16(cd.Length);
                    }
                    foreach (uint v in cd)
                    {
                        pipeline.U32(v);
                    }
                }
            }
            messages.Add(pipeline.ToArray());
        }
        foreach (TestAttribute attribute in dataset.Attributes)
        {
            messages.Add(AttributeMessage(attribute));
        }
        return WriteObjectHeader(messages, out _);
    }

    private static List<(int Id, uint[] ClientData, string Name)> Filters(TestDataset dataset, int elementSize)
    {
        List<(int, uint[], string)> filters = new List<(int, uint[], string)>();
        if (dataset.Layout != TestLayout.Chunked)
        {
            return filters;
        }
        if (dataset.Shuffle)
        {
            filters.Add((2, new[] { (uint)elementSize }, "shuffle"));
        }
        if (dataset.Deflate.HasValue)
        {
            filters.Add((1, new[] { (uint)dataset.Deflate.Value }, "deflate"));
        }
        if (dataset.Fletcher32)
        {
            filters.Add((3, Array.Empty<uint>(), "fletcher32"));
        }
        foreach (int id in dataset.ExtraFilterIds)
        {
            filters.Add((id, Array.Empty<uint>(), "test filter " + id));
        }
        return filters;
    }

    private ulong WriteChunks(TestDataset dataset, byte[] raw, int elementSize)
    {
        ulong[] dims = dataset.Dimensions;
        ulong[] chunk = dataset.ChunkDimensions;
        int rank = dims.Length;
        int[] counts = new int[rank];
        int total = 1;
        for (int d = 0; d < rank; d++)
        {
            counts[d] = (int)((dims[d] + chunk[d] - 1) / chunk[d]);
            total *= counts[d];
        }
        int chunkElements = 1;
        foreach (ulong c in chunk)
        {
            chunkElements *= (int)c;
        }
        byte[] fillElement = Encode(dataset.Type, dataset.FillValue ?? 0.0);
        List<(ulong[] Offset, ulong Address, uint Size)> written = new List<(ulong[], ulong, uint)>();
        for (int linear = 0; linear < total; linear++)
        {
            ulong[] origin = new ulong[rank];
            int rest = linear;
            for (int d = rank - 1; d >= 0; d--)
            {
                origin[d] = (ulong)(rest % counts[d]) * chunk[d];
                rest /= counts[d];
            }
            if (dataset.SkippedChunks.Contains(linear))
            {
                continue;
            }
            byte[] data = new byte[chunkElements * elementSize];
            int[] index = new int[rank];
            for (int e = 0; e < chunkElements; e++)
            {
                int r2 = e;
                for (int d = rank - 1; d >= 0; d--)
                {
                    index[d] = r2 % (int)chunk[d];
                    r2 /= (int)chunk[d];
                }
                bool inside = true;
                long target = 0;
                for (int d = 0; d < rank; d++)
                {
                    ulong p = origin[d] + (ulong)index[d];
                    if (p >= dims[d])
                    {
                        inside = false;
                        break;
                    }
                    target = target * (long)dims[d] + (long)p;
                }
                if (inside)
                {
                    Array.Copy(raw, target * elementSize, data, e * elementSize, elementSize);
                }
                else
                {
                    Array.Copy(fillElement, 0, data, e * elementSize, elementSize);
                }
            }
            if (dataset.Shuffle)
            {
                data = ShuffleBytes(data, elementSize);
            }
            if (dataset.Deflate.HasValue)
            {
                data = DeflateBytes(data, dataset.Deflate.Value);
            }
            if (dataset.Fletcher32)
            {
                data = AppendFletcher32(data);
            }
            ulong address = Here;
            _buffer.Bytes(data);
            written.Add((origin, address, (uint)data.Length));
        }
        // One leaf node of a version 1 B-tree (node type 1) indexing every chunk.
        ulong node = Here;
        _buffer.Ascii("TREE");
        _buffer.U8(1);
        _buffer.U8(0);
        _buffer.U16(written.Count);
        _buffer.U64(Undefined);
        _buffer.U64(Undefined);
        foreach ((ulong[] offset, ulong address, uint size) in written)
        {
            _buffer.U32(size);
            _buffer.U32(0);
            foreach (ulong o in offset)
            {
                _buffer.U64(o);
            }
            _buffer.U64(0);
            _buffer.U64(address);
        }
        _buffer.U32(0);
        _buffer.U32(0);
        foreach (ulong d in dims)
        {
            _buffer.U64(d);
        }
        _buffer.U64(0);
        return node;
    }

    internal static byte[] ShuffleBytes(byte[] data, int elementSize)
    {
        int count = data.Length / elementSize;
        byte[] result = new byte[data.Length];
        for (int b = 0; b < elementSize; b++)
        {
            for (int e = 0; e < count; e++)
            {
                result[b * count + e] = data[e * elementSize + b];
            }
        }
        Array.Copy(data, count * elementSize, result, count * elementSize, data.Length - count * elementSize);
        return result;
    }

    internal static byte[] DeflateBytes(byte[] data, int level)
    {
        using MemoryStream output = new MemoryStream();
        CompressionLevel compression = level == 0 ? CompressionLevel.NoCompression : level <= 3 ? CompressionLevel.Fastest : level >= 8 ? CompressionLevel.SmallestSize : CompressionLevel.Optimal;
        using (ZLibStream zlib = new ZLibStream(output, compression, true))
        {
            zlib.Write(data, 0, data.Length);
        }
        return output.ToArray();
    }

    internal static byte[] AppendFletcher32(byte[] data)
    {
        // Fletcher-32 over big-endian 16-bit words, sums modulo 65535, stored little-endian.
        ulong sum1 = 0;
        ulong sum2 = 0;
        int i = 0;
        for (; i + 1 < data.Length; i += 2)
        {
            sum1 = (sum1 + (ulong)((data[i] << 8) | data[i + 1])) % 65535;
            sum2 = (sum2 + sum1) % 65535;
        }
        if (i < data.Length)
        {
            sum1 = (sum1 + (ulong)(data[i] << 8)) % 65535;
            sum2 = (sum2 + sum1) % 65535;
        }
        uint checksum = (uint)((sum2 << 16) | sum1);
        byte[] result = new byte[data.Length + 4];
        Array.Copy(data, result, data.Length);
        result[data.Length] = (byte)checksum;
        result[data.Length + 1] = (byte)(checksum >> 8);
        result[data.Length + 2] = (byte)(checksum >> 16);
        result[data.Length + 3] = (byte)(checksum >> 24);
        return result;
    }

    // ------------------------------------------------------------------ groups

    private byte[] WriteSymbolTable(List<(string Name, ulong Address)> members)
    {
        // Local heap: empty string at offset 0, then each name null-terminated and padded to 8.
        TestByteBuffer names = new TestByteBuffer();
        names.Zeros(8);
        List<ulong> offsets = new List<ulong>();
        foreach ((string name, ulong _) in members)
        {
            offsets.Add((ulong)names.Length);
            names.Bytes(Encoding.UTF8.GetBytes(name + "\0"));
            names.PadFrom(0, 8);
        }
        ulong data = Here;
        _buffer.Bytes(names.ToArray());
        ulong heap = Here;
        _buffer.Ascii("HEAP");
        _buffer.U8(0);
        _buffer.Zeros(3);
        _buffer.U64((ulong)names.Length);
        _buffer.U64(Undefined);
        _buffer.U64(data);

        ulong snod = Here;
        _buffer.Ascii("SNOD");
        _buffer.U8(1);
        _buffer.U8(0);
        _buffer.U16(members.Count);
        for (int i = 0; i < members.Count; i++)
        {
            _buffer.U64(offsets[i]);
            _buffer.U64(members[i].Address);
            _buffer.U32(0);
            _buffer.U32(0);
            _buffer.Zeros(16);
        }

        ulong tree = Here;
        _buffer.Ascii("TREE");
        _buffer.U8(0);
        _buffer.U8(0);
        _buffer.U16(1);
        _buffer.U64(Undefined);
        _buffer.U64(Undefined);
        _buffer.U64(0);
        _buffer.U64(snod);
        _buffer.U64(offsets.Count > 0 ? offsets[^1] : 0);

        TestByteBuffer m = Message(0x11);
        m.U64(tree);
        m.U64(heap);
        return m.ToArray();
    }

    /// <summary>
    /// Writes a fractal heap holding <paramref name="objects"/> (one root direct block) and a v2
    /// B-tree of type 5 (link names) or 8 (attribute names) indexing them; returns both addresses.
    /// </summary>
    private (ulong Heap, ulong Tree) WriteDense(List<(string Name, byte[] Message)> objects, int treeType)
    {
        int headerSize = 4 + 1 + 8 + 4 + (ChecksumHeapDirectBlocks ? 4 : 0);
        int needed = headerSize + objects.Sum(o => o.Message.Length - 2);
        ulong blockSize = 512;
        while ((int)blockSize < needed)
        {
            blockSize *= 2;
        }
        if (blockSize > 65536)
        {
            throw new InvalidOperationException("The test writer keeps dense storage in one direct block of at most 64 KiB.");
        }
        int idLength = treeType == 5 ? 7 : 8;

        // Header first, so the direct block can name it.
        ulong heap = Here;
        long heapStart = _buffer.Length;
        _buffer.Ascii("FRHP");
        _buffer.U8(0);
        _buffer.U16(idLength);
        _buffer.U16(0);
        _buffer.U8(ChecksumHeapDirectBlocks ? 2 : 0);
        _buffer.U32(4096);
        _buffer.U64(0);
        _buffer.U64(Undefined);
        _buffer.U64(0);
        _buffer.U64(Undefined);
        _buffer.U64(blockSize);
        _buffer.U64(blockSize);
        _buffer.U64(blockSize);
        _buffer.U64((ulong)objects.Count);
        _buffer.U64(0);
        _buffer.U64(0);
        _buffer.U64(0);
        _buffer.U64(0);
        _buffer.U16(4);
        _buffer.U64(blockSize);
        _buffer.U64(65536);
        _buffer.U16(32);
        _buffer.U16(0);
        long rootAt = _buffer.Length;
        _buffer.U64(0);
        _buffer.U16(0);
        _buffer.Checksum(heapStart);

        ulong block = Here;
        long blockStart = _buffer.Length;
        _buffer.Ascii("FHDB");
        _buffer.U8(0);
        _buffer.U64(heap);
        _buffer.U32(0); // block offset (4 bytes for a 32-bit heap)
        long checksumAt = _buffer.Length;
        if (ChecksumHeapDirectBlocks)
        {
            _buffer.U32(0);
        }
        List<(string Name, byte[] Id)> ids = new List<(string, byte[])>();
        foreach ((string name, byte[] message) in objects)
        {
            ulong offset = (ulong)(_buffer.Length - blockStart);
            byte[] body = message.Skip(2).ToArray();
            _buffer.Bytes(body);
            byte[] id = new byte[idLength];
            id[0] = 0;
            for (int i = 0; i < 4; i++)
            {
                id[1 + i] = (byte)(offset >> (8 * i));
            }
            id[5] = (byte)body.Length;
            id[6] = (byte)(body.Length >> 8);
            ids.Add((name, id));
        }
        _buffer.Zeros((long)blockSize - (_buffer.Length - blockStart));
        if (ChecksumHeapDirectBlocks)
        {
            uint sum = TestByteBuffer.TestChecksum(_buffer.Slice(blockStart, (long)blockSize));
            _buffer.PatchU32(checksumAt, sum);
        }
        _buffer.PatchU64(rootAt, block);
        // Re-checksum the header now that the root block address is known.
        uint headerSum = TestByteBuffer.TestChecksum(_buffer.Slice(heapStart, rootAt + 10 - heapStart));
        _buffer.PatchU32(rootAt + 10, headerSum);

        // v2 B-tree: one leaf with the records sorted by name hash.
        int recordSize = treeType == 5 ? 4 + 7 : 8 + 1 + 4 + 4;
        List<byte[]> records = new List<byte[]>();
        int order = 0;
        foreach ((string name, byte[] id) in ids)
        {
            uint hash = TestByteBuffer.TestChecksum(Encoding.UTF8.GetBytes(name));
            TestByteBuffer record = new TestByteBuffer();
            if (treeType == 5)
            {
                record.U32(hash);
                record.Bytes(id);
            }
            else
            {
                record.Bytes(id);
                record.U8(0);
                record.U32((uint)order);
                record.U32(hash);
            }
            order++;
            records.Add(record.ToArray());
        }
        records.Sort((a, b) =>
        {
            uint ha = treeType == 5 ? BitConverter.ToUInt32(a, 0) : BitConverter.ToUInt32(a, 13);
            uint hb = treeType == 5 ? BitConverter.ToUInt32(b, 0) : BitConverter.ToUInt32(b, 13);
            return ha.CompareTo(hb);
        });
        uint nodeSize = 4096;
        while ((records.Count * recordSize) + 10 > nodeSize)
        {
            nodeSize *= 2;
        }
        ulong leaf = Here;
        long leafStart = _buffer.Length;
        _buffer.Ascii("BTLF");
        _buffer.U8(0);
        _buffer.U8(treeType);
        foreach (byte[] record in records)
        {
            _buffer.Bytes(record);
        }
        _buffer.Checksum(leafStart);
        _buffer.Zeros(nodeSize - (_buffer.Length - leafStart));

        ulong tree = Here;
        long treeStart = _buffer.Length;
        _buffer.Ascii("BTHD");
        _buffer.U8(0);
        _buffer.U8(treeType);
        _buffer.U32(nodeSize);
        _buffer.U16(recordSize);
        _buffer.U16(0);
        _buffer.U8(100);
        _buffer.U8(40);
        _buffer.U64(records.Count == 0 ? Undefined : leaf);
        _buffer.U16(records.Count);
        _buffer.U64((ulong)records.Count);
        _buffer.Checksum(treeStart);
        return (heap, tree);
    }
}
