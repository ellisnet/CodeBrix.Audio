using System;

namespace CodeBrix.Audio.Sofa;

/// <summary>
/// The file is readable HDF5, but it is not a SOFA file this library can use: it is not SOFA at
/// all, it uses a SOFA convention other than SimpleFreeFieldHRIR, it lacks a required variable,
/// or a variable has an impossible shape, unit or value (for example a receiver count other
/// than 2).
/// </summary>
public class SofaFormatException : SofaException
{
    /// <summary>Creates the exception with a message.</summary>
    /// <param name="message">What is wrong with the SOFA content.</param>
    public SofaFormatException(string message) : base(message) { }

    /// <summary>Creates the exception with a message and the exception that caused it.</summary>
    /// <param name="message">What is wrong with the SOFA content.</param>
    /// <param name="innerException">The underlying exception.</param>
    public SofaFormatException(string message, Exception innerException) : base(message, innerException) { }
}
