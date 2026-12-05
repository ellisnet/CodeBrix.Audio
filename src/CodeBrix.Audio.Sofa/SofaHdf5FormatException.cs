using System;

namespace CodeBrix.Audio.Sofa;

/// <summary>
/// The file is not valid HDF5, or it is damaged: a missing or wrong signature, a truncated
/// file, an address or size pointing outside the file, a checksum that does not match,
/// a cyclic structure, or a size too large to be genuine.
/// </summary>
public class SofaHdf5FormatException : SofaException
{
    /// <summary>Creates the exception with a message.</summary>
    /// <param name="message">What is wrong with the HDF5 structure.</param>
    public SofaHdf5FormatException(string message) : base(message) { }

    /// <summary>Creates the exception with a message and the exception that caused it.</summary>
    /// <param name="message">What is wrong with the HDF5 structure.</param>
    /// <param name="innerException">The underlying exception.</param>
    public SofaHdf5FormatException(string message, Exception innerException) : base(message, innerException) { }
}
