using System.Collections.Generic;

namespace CodeBrix.Audio.Sofa.Internal.Hdf5;

/// <summary>Object header message type numbers used by this reader.</summary>
internal static class Hdf5MessageType
{
    internal const int Nil = 0x00;
    internal const int Dataspace = 0x01;
    internal const int LinkInfo = 0x02;
    internal const int Datatype = 0x03;
    internal const int FillValueOld = 0x04;
    internal const int FillValue = 0x05;
    internal const int Link = 0x06;
    internal const int ExternalFiles = 0x07;
    internal const int Layout = 0x08;
    internal const int Bogus = 0x09;
    internal const int GroupInfo = 0x0A;
    internal const int FilterPipeline = 0x0B;
    internal const int Attribute = 0x0C;
    internal const int Comment = 0x0D;
    internal const int ModificationTimeOld = 0x0E;
    internal const int SharedMessageTable = 0x0F;
    internal const int Continuation = 0x10;
    internal const int SymbolTable = 0x11;
    internal const int ModificationTime = 0x12;
    internal const int BTreeK = 0x13;
    internal const int DriverInfo = 0x14;
    internal const int AttributeInfo = 0x15;
    internal const int ReferenceCount = 0x16;
    internal const int FileSpaceInfo = 0x17;
}

/// <summary>One header message: its type, flags and raw data bytes.</summary>
internal sealed class Hdf5Message
{
    internal Hdf5Message(int type, int flags, byte[] data)
    {
        Type = type;
        Flags = flags;
        Data = data;
    }

    internal int Type { get; }

    internal int Flags { get; }

    internal byte[] Data { get; }

    internal bool IsShared => (Flags & 0x02) != 0;
}

/// <summary>All messages of one object header (every chunk, continuation chunks included).</summary>
internal sealed class Hdf5ObjectHeader
{
    internal Hdf5ObjectHeader(ulong address, int version, List<Hdf5Message> messages)
    {
        Address = address;
        Version = version;
        Messages = messages;
    }

    internal ulong Address { get; }

    internal int Version { get; }

    internal List<Hdf5Message> Messages { get; }

    internal Hdf5Message Find(int type)
    {
        foreach (Hdf5Message message in Messages)
        {
            if (message.Type == type)
            {
                return message;
            }
        }
        return null;
    }

    internal IEnumerable<Hdf5Message> FindAll(int type)
    {
        foreach (Hdf5Message message in Messages)
        {
            if (message.Type == type)
            {
                yield return message;
            }
        }
    }
}
