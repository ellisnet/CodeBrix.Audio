using System;

namespace CodeBrix.Audio.Sofa;

/// <summary>
/// Base class of every exception the SOFA reader throws on purpose. Catch this type to handle
/// any problem with a SOFA file in one place; catch the derived types to tell an unusable SOFA
/// file, a damaged HDF5 file and an HDF5 feature outside the supported subset apart.
/// </summary>
public class SofaException : Exception
{
    /// <summary>Creates the exception with a message.</summary>
    /// <param name="message">What went wrong.</param>
    public SofaException(string message) : base(message) { }

    /// <summary>Creates the exception with a message and the exception that caused it.</summary>
    /// <param name="message">What went wrong.</param>
    /// <param name="innerException">The underlying exception.</param>
    public SofaException(string message, Exception innerException) : base(message, innerException) { }
}
