using System.Collections.Generic;

namespace CodeBrix.Audio.Sofa.Internal.Hdf5;

/// <summary>The kinds of link a group can hold.</summary>
internal enum Hdf5LinkKind
{
    Hard,
    Soft,
    External,
}

/// <summary>One link of a group.</summary>
internal sealed class Hdf5Link
{
    internal Hdf5Link(string name, Hdf5LinkKind kind, ulong address, string target)
    {
        Name = name;
        Kind = kind;
        Address = address;
        Target = target;
    }

    internal string Name { get; }

    internal Hdf5LinkKind Kind { get; }

    /// <summary>Object header address of a hard link's target.</summary>
    internal ulong Address { get; }

    /// <summary>The path a soft link points at (or the file and path of an external link).</summary>
    internal string Target { get; }
}

/// <summary>
/// A group. Its links come from any of the three storage forms: an old-style symbol table
/// (v1 B-tree + local heap + symbol table nodes), compact link messages in the object header,
/// or dense storage (fractal heap + v2 B-tree name index).
/// </summary>
internal sealed class Hdf5Group : Hdf5Object
{
    private List<Hdf5Link> _links;

    internal Hdf5Group(Hdf5File file, ulong address, string path) : base(file, address, path)
    {
    }

    internal IReadOnlyList<Hdf5Link> Links
    {
        get
        {
            if (_links == null)
            {
                _links = ReadLinks();
            }
            return _links;
        }
    }

    internal Hdf5Link FindLink(string name)
    {
        foreach (Hdf5Link link in Links)
        {
            if (link.Name == name)
            {
                return link;
            }
        }
        return null;
    }

    /// <summary>Opens the member named <paramref name="name"/> (hard links only), or returns null when there is none.</summary>
    internal Hdf5Object Open(string name)
    {
        Hdf5Link link = FindLink(name);
        if (link == null)
        {
            return null;
        }
        string childPath = (Path == "/" ? "/" : Path + "/") + name;
        if (link.Kind == Hdf5LinkKind.Soft)
        {
            throw new SofaHdf5NotSupportedException("soft link " + childPath + " -> " + link.Target);
        }
        if (link.Kind == Hdf5LinkKind.External)
        {
            throw new SofaHdf5NotSupportedException("external link " + childPath + " -> " + link.Target);
        }
        return File.OpenObject(link.Address, childPath);
    }

    /// <summary>
    /// Visits every object reachable from this group through hard links, each object once (hard
    /// links may legally form cycles), and returns the paths in visiting order.
    /// </summary>
    internal List<string> Walk()
    {
        List<string> paths = new List<string>();
        HashSet<ulong> visited = new HashSet<ulong> { Address };
        Stack<Hdf5Group> pending = new Stack<Hdf5Group>();
        pending.Push(this);
        paths.Add(Path);
        while (pending.Count > 0)
        {
            Hdf5Group group = pending.Pop();
            foreach (Hdf5Link link in group.Links)
            {
                if (link.Kind != Hdf5LinkKind.Hard || !visited.Add(link.Address))
                {
                    continue;
                }
                if (visited.Count > Hdf5Limits.MaxWalkObjects)
                {
                    throw new SofaHdf5FormatException("HDF5 file holds too many objects to walk");
                }
                string childPath = (group.Path == "/" ? "/" : group.Path + "/") + link.Name;
                paths.Add(childPath);
                if (File.OpenObject(link.Address, childPath) is Hdf5Group child)
                {
                    pending.Push(child);
                }
            }
        }
        return paths;
    }

    private List<Hdf5Link> ReadLinks()
    {
        List<Hdf5Link> links = new List<Hdf5Link>();
        Hdf5Message symbolTable = Header.Find(Hdf5MessageType.SymbolTable);
        if (symbolTable != null)
        {
            Hdf5ByteReader r = File.Reader(symbolTable.Data, "symbol table message of " + Path);
            ulong btree = r.Offset();
            ulong heap = r.Offset();
            Hdf5SymbolTable.ReadLinks(File, btree, heap, Path, links);
        }
        foreach (Hdf5Message message in Header.FindAll(Hdf5MessageType.Link))
        {
            links.Add(ParseLink(File, message.Data, Path));
            CheckCount(links);
        }
        Hdf5Message info = Header.Find(Hdf5MessageType.LinkInfo);
        if (info != null)
        {
            Hdf5ByteReader r = File.Reader(info.Data, "link info message of " + Path);
            int version = r.U8();
            if (version != 0)
            {
                throw new SofaHdf5NotSupportedException("link info message version " + version + " on " + Path);
            }
            int flags = r.U8();
            if ((flags & 1) != 0)
            {
                r.U64();
            }
            ulong heapAddress = r.Offset();
            ulong nameIndex = r.Offset();
            if (heapAddress != Hdf5File.UndefinedAddress)
            {
                if (nameIndex == Hdf5File.UndefinedAddress)
                {
                    throw new SofaHdf5FormatException("HDF5 dense link storage without a name index on " + Path);
                }
                Hdf5FractalHeap heap = File.FractalHeap(heapAddress, "dense links of " + Path);
                Hdf5BTreeV2 tree = new Hdf5BTreeV2(File, nameIndex, "link name index of " + Path);
                if (tree.Type != 5)
                {
                    throw new SofaHdf5FormatException("HDF5 link name index has B-tree type " + tree.Type + " on " + Path);
                }
                foreach (byte[] record in tree.Records())
                {
                    if (record.Length <= 4)
                    {
                        throw new SofaHdf5FormatException("HDF5 link name record is too short on " + Path);
                    }
                    byte[] heapId = new byte[record.Length - 4];
                    System.Buffer.BlockCopy(record, 4, heapId, 0, heapId.Length);
                    links.Add(ParseLink(File, heap.Read(heapId), Path));
                    CheckCount(links);
                }
            }
        }
        return links;
    }

    private void CheckCount(List<Hdf5Link> links)
    {
        if (links.Count > Hdf5Limits.MaxEntries)
        {
            throw new SofaHdf5FormatException("HDF5 group has too many links: " + Path);
        }
    }

    /// <summary>Decodes a link message.</summary>
    internal static Hdf5Link ParseLink(Hdf5File file, byte[] data, string groupPath)
    {
        Hdf5ByteReader r = file.Reader(data, "link message in " + groupPath);
        int version = r.U8();
        if (version != 1)
        {
            throw new SofaHdf5NotSupportedException("link message version " + version + " in " + groupPath);
        }
        int flags = r.U8();
        int type = 0;
        if ((flags & 0x08) != 0)
        {
            type = r.U8();
        }
        if ((flags & 0x04) != 0)
        {
            r.U64();
        }
        if ((flags & 0x10) != 0)
        {
            r.U8();
        }
        ulong nameLength = r.UVar(1 << (flags & 3));
        if (nameLength == 0 || nameLength > (ulong)r.Remaining)
        {
            throw new SofaHdf5FormatException("HDF5 link name length is impossible in " + groupPath);
        }
        string name = Hdf5Strings.Decode(r.Bytes((long)nameLength));
        switch (type)
        {
            case 0:
                return new Hdf5Link(name, Hdf5LinkKind.Hard, r.Offset(), null);
            case 1:
            {
                int length = r.U16();
                return new Hdf5Link(name, Hdf5LinkKind.Soft, Hdf5File.UndefinedAddress, Hdf5Strings.Decode(r.Bytes(length)));
            }
            case 64:
            {
                int length = r.U16();
                byte[] info = r.Bytes(length);
                return new Hdf5Link(name, Hdf5LinkKind.External, Hdf5File.UndefinedAddress, Hdf5Strings.Decode(info).Replace('\0', ':'));
            }
            default:
                throw new SofaHdf5NotSupportedException("user-defined link type " + type + " (" + name + " in " + groupPath + ")");
        }
    }
}
