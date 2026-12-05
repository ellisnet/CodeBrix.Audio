using System;
using System.Text;

namespace CodeBrix.Audio.Sofa.Internal.Hdf5;

/// <summary>Decoding of HDF5 string values (fixed-length and variable-length).</summary>
internal static class Hdf5Strings
{
    private static readonly UTF8Encoding StrictUtf8 = new UTF8Encoding(false, true);

    /// <summary>
    /// Decodes bytes as text: strict UTF-8 first (which covers ASCII); when the bytes are not
    /// valid UTF-8 (older writers stored Latin-1 text in strings flagged ASCII) as Latin-1.
    /// </summary>
    internal static string Decode(ReadOnlySpan<byte> bytes)
    {
        try
        {
            return StrictUtf8.GetString(bytes);
        }
        catch (DecoderFallbackException)
        {
            return Encoding.Latin1.GetString(bytes);
        }
    }

    /// <summary>Decodes one fixed-length string element according to its padding.</summary>
    internal static string DecodeFixed(ReadOnlySpan<byte> element, int padding)
    {
        int length = element.Length;
        if (padding == 0 || padding == 1)
        {
            int nul = element.IndexOf((byte)0);
            if (nul >= 0)
            {
                length = nul;
            }
        }
        else if (padding == 2)
        {
            while (length > 0 && (element[length - 1] == (byte)' ' || element[length - 1] == 0))
            {
                length--;
            }
        }
        return Decode(element.Slice(0, length));
    }

    /// <summary>Decodes element <paramref name="index"/> of a variable-length string array through the global heap.</summary>
    internal static string DecodeVariable(Hdf5File file, Hdf5Datatype type, byte[] raw, long index, string where)
    {
        Hdf5ByteReader r = new Hdf5ByteReader(raw, (int)(index * type.Size), type.Size, file.OffsetSize, file.LengthSize, "variable-length string on " + where);
        uint length = r.U32();
        ulong collection = r.Offset();
        uint objectIndex = r.U32();
        if (length == 0 || collection == Hdf5File.UndefinedAddress || collection == 0)
        {
            return string.Empty;
        }
        byte[] value = file.GlobalHeapObject(collection, (int)Math.Min(objectIndex, int.MaxValue), where);
        if (length > value.Length)
        {
            throw new SofaHdf5FormatException("HDF5 variable-length string is longer than its global heap object on " + where);
        }
        return DecodeFixed(new ReadOnlySpan<byte>(value, 0, (int)length), type.StringPadding);
    }
}
