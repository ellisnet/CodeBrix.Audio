namespace CodeBrix.Audio.Sofa.Internal.Hdf5;

/// <summary>
/// Hard limits that keep a malformed or hostile file from making the reader allocate huge
/// amounts of memory or walk forever. Every size and count read from a file is checked against
/// these before it is used.
/// </summary>
internal static class Hdf5Limits
{
    /// <summary>Largest decoded dataset or attribute value, in bytes.</summary>
    internal const long MaxDataBytes = 512L * 1024 * 1024;

    /// <summary>Largest single metadata structure (object header chunk, heap block, B-tree node), in bytes.</summary>
    internal const long MaxMetadataBlockBytes = 64L * 1024 * 1024;

    /// <summary>Largest dataspace rank.</summary>
    internal const int MaxRank = 32;

    /// <summary>Most messages read from one object header (all chunks together).</summary>
    internal const int MaxMessagesPerObject = 65536;

    /// <summary>Most continuation chunks followed for one object header.</summary>
    internal const int MaxObjectHeaderChunks = 4096;

    /// <summary>Deepest B-tree accepted (both versions).</summary>
    internal const int MaxBTreeDepth = 64;

    /// <summary>Most chunks read for one dataset.</summary>
    internal const long MaxChunks = 16L * 1024 * 1024;

    /// <summary>Most links or attributes read from one object.</summary>
    internal const int MaxEntries = 1024 * 1024;

    /// <summary>Most filters in one pipeline (the format's own maximum).</summary>
    internal const int MaxFilters = 32;

    /// <summary>Most objects visited by a recursive group walk.</summary>
    internal const int MaxWalkObjects = 1024 * 1024;
}
