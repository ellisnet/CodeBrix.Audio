using System;
using System.Collections.Generic;

namespace CodeBrix.Audio.Sofa.Internal.Hdf5;

/// <summary>
/// A version 1 B-tree, read only to enumerate its leaf entries in order. Node type 0 indexes
/// group symbol-table nodes (keys are local-heap offsets); node type 1 indexes raw data chunks
/// (keys hold the chunk size, filter mask and chunk offsets).
/// </summary>
internal static class Hdf5BTreeV1
{
    /// <summary>One leaf entry: the key bytes that precede the child, and the child address.</summary>
    internal readonly struct Entry
    {
        internal Entry(byte[] key, ulong child)
        {
            Key = key;
            Child = child;
        }

        internal byte[] Key { get; }

        internal ulong Child { get; }
    }

    /// <summary>Enumerates every leaf-level (key, child) pair of the tree rooted at <paramref name="root"/>.</summary>
    internal static List<Entry> ReadLeaves(Hdf5File file, ulong root, int nodeType, int keySize, string where)
    {
        List<Entry> entries = new List<Entry>();
        HashSet<ulong> visited = new HashSet<ulong>();
        ReadNode(file, root, nodeType, keySize, where, entries, visited, -1, 0);
        return entries;
    }

    private static void ReadNode(Hdf5File file, ulong address, int nodeType, int keySize, string where, List<Entry> entries, HashSet<ulong> visited, int expectedLevel, int depth)
    {
        if (!visited.Add(address))
        {
            throw new SofaHdf5FormatException("HDF5 v1 B-tree nodes form a cycle (" + where + ")");
        }
        if (depth > Hdf5Limits.MaxBTreeDepth)
        {
            throw new SofaHdf5FormatException("HDF5 v1 B-tree is impossibly deep (" + where + ")");
        }
        string context = "v1 B-tree node of " + where;
        int prefixSize = 8 + 2 * file.OffsetSize;
        byte[] prefix = file.ReadAt(address, prefixSize, context);
        Hdf5ByteReader p = file.Reader(prefix, context);
        p.ExpectSignature("TREE");
        int type = p.U8();
        int level = p.U8();
        int used = p.U16();
        if (type != nodeType)
        {
            throw new SofaHdf5FormatException("HDF5 v1 B-tree node has type " + type + " where type " + nodeType + " was expected (" + where + ")");
        }
        if (expectedLevel >= 0 && level != expectedLevel)
        {
            throw new SofaHdf5FormatException("HDF5 v1 B-tree node is at the wrong level (" + where + ")");
        }
        long size = prefixSize + (long)used * (keySize + file.OffsetSize) + keySize;
        byte[] node = file.ReadAt(address, size, context);
        Hdf5ByteReader r = file.Reader(node, context);
        r.Skip(prefixSize);
        for (int i = 0; i < used; i++)
        {
            byte[] key = r.Bytes(keySize);
            ulong child = r.Offset();
            if (level == 0)
            {
                if (entries.Count >= Hdf5Limits.MaxChunks)
                {
                    throw new SofaHdf5FormatException("HDF5 v1 B-tree has too many entries (" + where + ")");
                }
                entries.Add(new Entry(key, child));
            }
            else
            {
                ReadNode(file, child, nodeType, keySize, where, entries, visited, level - 1, depth + 1);
            }
        }
    }
}

/// <summary>Old-style groups: symbol table (v1 B-tree of symbol table nodes) + local heap of names.</summary>
internal static class Hdf5SymbolTable
{
    internal static void ReadLinks(Hdf5File file, ulong btree, ulong heapAddress, string groupPath, List<Hdf5Link> links)
    {
        string where = "symbol table of " + groupPath;
        byte[] heap = ReadLocalHeap(file, heapAddress, where);
        List<Hdf5BTreeV1.Entry> nodes = Hdf5BTreeV1.ReadLeaves(file, btree, 0, file.LengthSize, where);
        int entrySize = 2 * file.OffsetSize + 24;
        foreach (Hdf5BTreeV1.Entry node in nodes)
        {
            string context = "symbol table node of " + groupPath;
            byte[] prefix = file.ReadAt(node.Child, 8, context);
            Hdf5ByteReader p = file.Reader(prefix, context);
            p.ExpectSignature("SNOD");
            int version = p.U8();
            if (version != 1)
            {
                throw new SofaHdf5NotSupportedException("symbol table node version " + version + " in " + groupPath);
            }
            p.U8();
            int count = p.U16();
            byte[] block = file.ReadAt(node.Child, 8 + (long)count * entrySize, context);
            Hdf5ByteReader r = file.Reader(block, context);
            r.Skip(8);
            for (int i = 0; i < count; i++)
            {
                ulong nameOffset = r.Length();
                ulong objectAddress = r.Offset();
                uint cacheType = r.U32();
                r.Skip(4);
                byte[] scratch = r.Bytes(16);
                string name = HeapString(heap, nameOffset, where);
                if (cacheType == 2)
                {
                    Hdf5ByteReader s = file.Reader(scratch, context);
                    uint linkOffset = s.U32();
                    links.Add(new Hdf5Link(name, Hdf5LinkKind.Soft, Hdf5File.UndefinedAddress, HeapString(heap, linkOffset, where)));
                }
                else
                {
                    links.Add(new Hdf5Link(name, Hdf5LinkKind.Hard, objectAddress, null));
                }
                if (links.Count > Hdf5Limits.MaxEntries)
                {
                    throw new SofaHdf5FormatException("HDF5 group has too many links: " + groupPath);
                }
            }
        }
    }

    private static byte[] ReadLocalHeap(Hdf5File file, ulong address, string where)
    {
        string context = "local heap of " + where;
        byte[] head = file.ReadAt(address, 8 + 2 * file.LengthSize + file.OffsetSize, context);
        Hdf5ByteReader r = file.Reader(head, context);
        r.ExpectSignature("HEAP");
        int version = r.U8();
        if (version != 0)
        {
            throw new SofaHdf5NotSupportedException("local heap version " + version + " (" + where + ")");
        }
        r.Skip(3);
        ulong size = r.Length();
        r.Length(); // free list offset
        ulong dataAddress = r.Offset();
        if (size > Hdf5Limits.MaxMetadataBlockBytes)
        {
            throw new SofaHdf5FormatException("HDF5 local heap claims an impossible size (" + where + ")");
        }
        return file.ReadAt(dataAddress, (long)size, context);
    }

    private static string HeapString(byte[] heap, ulong offset, string where)
    {
        if (offset >= (ulong)heap.Length)
        {
            throw new SofaHdf5FormatException("HDF5 symbol name lies outside the local heap (" + where + ")");
        }
        int start = (int)offset;
        int end = Array.IndexOf(heap, (byte)0, start);
        if (end < 0)
        {
            throw new SofaHdf5FormatException("HDF5 symbol name in the local heap is not terminated (" + where + ")");
        }
        return Hdf5Strings.Decode(new ReadOnlySpan<byte>(heap, start, end - start));
    }
}
