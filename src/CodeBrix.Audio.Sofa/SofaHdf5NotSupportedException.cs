using System;

namespace CodeBrix.Audio.Sofa;

/// <summary>
/// The file is valid HDF5 but uses a feature outside the subset this reader implements (the
/// features used by the MATLAB/Octave, Python and netCDF-C SOFA writers). The message names the
/// exact feature, for example "HDF5 feature not supported: filter 32015 (Zstandard) on dataset
/// /Data.IR".
/// </summary>
public class SofaHdf5NotSupportedException : SofaException
{
    /// <summary>Creates the exception for a named feature.</summary>
    /// <param name="feature">The unsupported feature, including where it was met.</param>
    public SofaHdf5NotSupportedException(string feature) : base("HDF5 feature not supported: " + feature)
    {
        Feature = feature;
    }

    /// <summary>The unsupported feature, including where it was met (without the message prefix).</summary>
    public string Feature { get; }
}
