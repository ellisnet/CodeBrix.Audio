using System.Collections.Generic;
using System.Linq;

namespace CodeBrix.Audio.Sofa.Internal.Hdf5;

/// <summary>An object in the file (group, dataset or committed datatype) and its attributes.</summary>
internal abstract class Hdf5Object
{
    private List<Hdf5Attribute> _attributes;

    protected Hdf5Object(Hdf5File file, ulong address, string path)
    {
        File = file;
        Address = address;
        Path = path;
        Header = file.ReadObjectHeader(address, path);
    }

    internal Hdf5File File { get; }

    internal ulong Address { get; }

    internal string Path { get; }

    internal Hdf5ObjectHeader Header { get; }

    /// <summary>All attributes: compact ones (attribute messages) and dense ones (fractal heap + v2 B-tree name index).</summary>
    internal IReadOnlyList<Hdf5Attribute> Attributes
    {
        get
        {
            if (_attributes == null)
            {
                _attributes = ReadAttributes();
            }
            return _attributes;
        }
    }

    /// <summary>The attribute named <paramref name="name"/> (exact match), or null.</summary>
    internal Hdf5Attribute FindAttribute(string name)
    {
        foreach (Hdf5Attribute attribute in Attributes)
        {
            if (attribute.Name == name)
            {
                return attribute;
            }
        }
        return null;
    }

    private List<Hdf5Attribute> ReadAttributes()
    {
        List<Hdf5Attribute> list = new List<Hdf5Attribute>();
        foreach (Hdf5Message message in Header.FindAll(Hdf5MessageType.Attribute))
        {
            byte[] data = File.ResolveMessageData(message, "attribute on " + Path);
            list.Add(Hdf5Attribute.Parse(File, data, Path));
        }
        Hdf5Message info = Header.Find(Hdf5MessageType.AttributeInfo);
        if (info != null)
        {
            Hdf5ByteReader r = File.Reader(File.ResolveMessageData(info, "attribute info on " + Path), "attribute info message on " + Path);
            int version = r.U8();
            if (version != 0)
            {
                throw new SofaHdf5NotSupportedException("attribute info message version " + version + " on " + Path);
            }
            int flags = r.U8();
            if ((flags & 1) != 0)
            {
                r.U16();
            }
            ulong heapAddress = r.Offset();
            ulong nameIndex = r.Offset();
            if (heapAddress != Hdf5File.UndefinedAddress)
            {
                if (nameIndex == Hdf5File.UndefinedAddress)
                {
                    throw new SofaHdf5FormatException("HDF5 dense attribute storage without a name index on " + Path);
                }
                Hdf5FractalHeap heap = File.FractalHeap(heapAddress, "dense attributes of " + Path);
                Hdf5BTreeV2 tree = new Hdf5BTreeV2(File, nameIndex, "attribute name index of " + Path);
                if (tree.Type != 8)
                {
                    throw new SofaHdf5FormatException("HDF5 attribute name index has B-tree type " + tree.Type + " on " + Path);
                }
                List<(uint Order, Hdf5Attribute Attribute)> dense = new List<(uint, Hdf5Attribute)>();
                foreach (byte[] record in tree.Records())
                {
                    Hdf5ByteReader rec = File.Reader(record, "attribute name record on " + Path);
                    byte[] heapId = rec.Bytes(8);
                    int messageFlags = rec.U8();
                    uint order = rec.U32();
                    if ((messageFlags & 0x02) != 0)
                    {
                        throw new SofaHdf5NotSupportedException("shared attribute message in dense attribute storage (SOHM) on " + Path);
                    }
                    byte[] message = heap.Read(heapId);
                    dense.Add((order, Hdf5Attribute.Parse(File, message, Path)));
                    if (list.Count + dense.Count > Hdf5Limits.MaxEntries)
                    {
                        throw new SofaHdf5FormatException("HDF5 object has too many attributes: " + Path);
                    }
                }
                foreach ((uint _, Hdf5Attribute attribute) in dense.OrderBy(entry => entry.Order))
                {
                    list.Add(attribute);
                }
            }
        }
        return list;
    }
}

/// <summary>A committed (named) datatype object; only its attributes are ever read.</summary>
internal sealed class Hdf5CommittedDatatype : Hdf5Object
{
    internal Hdf5CommittedDatatype(Hdf5File file, ulong address, string path) : base(file, address, path)
    {
    }
}
