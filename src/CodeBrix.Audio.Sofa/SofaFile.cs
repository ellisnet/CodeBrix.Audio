using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Numerics;
using CodeBrix.Audio.Sofa.Internal;

namespace CodeBrix.Audio.Sofa;

/// <summary>
/// A SOFA (AES69) file of the SimpleFreeFieldHRIR convention, read completely into memory:
/// the global attributes, the head-related impulse responses (Data.IR, M measurements x
/// R = 2 receivers x N samples), the sampling rate, the delays and the measurement positions.
/// Immutable and safe to share between threads once opened.
/// </summary>
/// <remarks>
/// Receiver 0 is the left ear and receiver 1 the right ear (<see cref="LeftReceiver"/>,
/// <see cref="RightReceiver"/>), as the convention defines. Opening throws
/// <see cref="SofaFormatException"/> when the file is not SimpleFreeFieldHRIR (other SOFA
/// conventions such as SimpleFreeFieldHRTF or GeneralFIR are rejected with a message naming the
/// convention), <see cref="SofaHdf5FormatException"/> when the HDF5 structure is damaged, and
/// <see cref="SofaHdf5NotSupportedException"/> when the file uses an HDF5 feature outside the
/// subset that SOFA writers use.
/// </remarks>
public sealed class SofaFile
{
    /// <summary>The receiver index of the left ear.</summary>
    public const int LeftReceiver = 0;

    /// <summary>The receiver index of the right ear.</summary>
    public const int RightReceiver = 1;

    /// <summary>The only SOFA convention this library reads.</summary>
    public const string SupportedConvention = "SimpleFreeFieldHRIR";

    private readonly Dictionary<string, string> _attributes;
    private readonly float[] _impulseResponses;
    private readonly double[] _delays;
    private readonly bool _delayPerMeasurement;
    private readonly SofaCartesianCoordinate[] _relativeSources;

    internal SofaFile(SofaFileContent content)
    {
        _attributes = content.Attributes;
        Attributes = new ReadOnlyDictionary<string, string>(_attributes);
        MeasurementCount = content.MeasurementCount;
        ReceiverCount = content.ReceiverCount;
        SampleCount = content.SampleCount;
        SamplingRate = content.SamplingRate;
        _impulseResponses = content.ImpulseResponses;
        _delays = content.Delays;
        _delayPerMeasurement = content.DelayPerMeasurement;
        SourcePositions = content.SourcePositions;
        ListenerPositions = content.ListenerPositions;
        ListenerViews = content.ListenerViews;
        ListenerUps = content.ListenerUps;
        ReceiverPositions = content.ReceiverPositions;
        EmitterPositions = content.EmitterPositions;
        _relativeSources = content.RelativeSources;
    }

    /// <summary>Opens and reads a SOFA file from disk.</summary>
    /// <param name="path">Path of the .sofa file.</param>
    /// <returns>The file's content.</returns>
    public static SofaFile Open(string path)
    {
        if (path == null)
        {
            throw new ArgumentNullException(nameof(path));
        }
        using FileStream stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        return Open(stream);
    }

    /// <summary>Reads a SOFA file from a readable, seekable stream. The stream is left open; nothing is read from it after this returns.</summary>
    /// <param name="stream">The stream holding the file.</param>
    /// <returns>The file's content.</returns>
    public static SofaFile Open(Stream stream)
    {
        if (stream == null)
        {
            throw new ArgumentNullException(nameof(stream));
        }
        return new SofaFile(SofaFileReader.Read(stream));
    }

    /// <summary>Every global attribute whose value is text or numbers, by name (numbers rendered with invariant culture).</summary>
    public IReadOnlyDictionary<string, string> Attributes { get; }

    /// <summary>Returns the global attribute <paramref name="name"/>, or null when the file does not have it.</summary>
    /// <param name="name">Attribute name, for example "DatabaseName".</param>
    /// <returns>The value, or null.</returns>
    public string GetAttribute(string name)
    {
        if (name == null)
        {
            throw new ArgumentNullException(nameof(name));
        }
        return _attributes.TryGetValue(name, out string value) ? value : null;
    }

    /// <summary>Global attribute Conventions ("SOFA").</summary>
    public string Conventions => GetAttribute("Conventions");

    /// <summary>Global attribute Version (the SOFA specification version, for example "1.0" or "2.1").</summary>
    public string Version => GetAttribute("Version");

    /// <summary>Global attribute SOFAConventions (always "SimpleFreeFieldHRIR" for a file that opened).</summary>
    public string SofaConventions => GetAttribute("SOFAConventions");

    /// <summary>Global attribute SOFAConventionsVersion.</summary>
    public string SofaConventionsVersion => GetAttribute("SOFAConventionsVersion");

    /// <summary>Global attribute DataType (always "FIR" for a file that opened).</summary>
    public string DataType => GetAttribute("DataType");

    /// <summary>Global attribute RoomType (for example "free field"), or null.</summary>
    public string RoomType => GetAttribute("RoomType");

    /// <summary>Global attribute Title, or null.</summary>
    public string Title => GetAttribute("Title");

    /// <summary>Global attribute License, or null. Check it: many HRTF data sets carry conditions.</summary>
    public string License => GetAttribute("License");

    /// <summary>Global attribute APIName (the software that wrote the file), or null.</summary>
    public string ApiName => GetAttribute("APIName");

    /// <summary>Global attribute APIVersion, or null.</summary>
    public string ApiVersion => GetAttribute("APIVersion");

    /// <summary>Global attribute ApplicationName, or null.</summary>
    public string ApplicationName => GetAttribute("ApplicationName");

    /// <summary>Global attribute ApplicationVersion, or null.</summary>
    public string ApplicationVersion => GetAttribute("ApplicationVersion");

    /// <summary>Global attribute Organization, or null.</summary>
    public string Organization => GetAttribute("Organization");

    /// <summary>Global attribute AuthorContact, or null.</summary>
    public string AuthorContact => GetAttribute("AuthorContact");

    /// <summary>Global attribute DatabaseName, or null.</summary>
    public string DatabaseName => GetAttribute("DatabaseName");

    /// <summary>Global attribute ListenerShortName (the subject or dummy head), or null.</summary>
    public string ListenerShortName => GetAttribute("ListenerShortName");

    /// <summary>Global attribute Comment, or null.</summary>
    public string Comment => GetAttribute("Comment");

    /// <summary>Global attribute History, or null.</summary>
    public string History => GetAttribute("History");

    /// <summary>Global attribute References, or null.</summary>
    public string References => GetAttribute("References");

    /// <summary>Global attribute Origin, or null.</summary>
    public string Origin => GetAttribute("Origin");

    /// <summary>Global attribute DateCreated, or null.</summary>
    public string DateCreated => GetAttribute("DateCreated");

    /// <summary>Global attribute DateModified, or null.</summary>
    public string DateModified => GetAttribute("DateModified");

    /// <summary>M: the number of measurements (directions/distances).</summary>
    public int MeasurementCount { get; }

    /// <summary>R: the number of receivers; always 2 (left and right ear).</summary>
    public int ReceiverCount { get; }

    /// <summary>N: the number of samples in each impulse response.</summary>
    public int SampleCount { get; }

    /// <summary>Data.SamplingRate in hertz.</summary>
    public double SamplingRate { get; }

    /// <summary>All impulse responses, flat in M x R x N order (measurement, then receiver, then sample), as 32-bit floats.</summary>
    public ReadOnlyMemory<float> ImpulseResponses => _impulseResponses;

    /// <summary>The impulse response of one measurement at one receiver (N samples).</summary>
    /// <param name="measurement">Measurement index, 0 to M - 1.</param>
    /// <param name="receiver">Receiver index: <see cref="LeftReceiver"/> or <see cref="RightReceiver"/>.</param>
    /// <returns>The N samples.</returns>
    public ReadOnlySpan<float> GetImpulseResponse(int measurement, int receiver)
    {
        CheckMeasurement(measurement);
        CheckReceiver(receiver);
        return new ReadOnlySpan<float>(_impulseResponses, (measurement * ReceiverCount + receiver) * SampleCount, SampleCount);
    }

    /// <summary>Data.Delay for one measurement and receiver, in samples (files that store one delay per receiver return it for every measurement; files without Data.Delay return 0).</summary>
    /// <param name="measurement">Measurement index, 0 to M - 1.</param>
    /// <param name="receiver">Receiver index: <see cref="LeftReceiver"/> or <see cref="RightReceiver"/>.</param>
    /// <returns>The delay in samples.</returns>
    public double GetDelay(int measurement, int receiver)
    {
        CheckMeasurement(measurement);
        CheckReceiver(receiver);
        return _delays[(_delayPerMeasurement ? measurement * ReceiverCount : 0) + receiver];
    }

    /// <summary>True when Data.Delay holds one value per measurement (M x R) rather than one per receiver (1 x R).</summary>
    public bool HasDelayPerMeasurement => _delayPerMeasurement;

    /// <summary>SourcePosition as stored (1 or M positions).</summary>
    public SofaPositions SourcePositions { get; }

    /// <summary>ListenerPosition as stored, or null when the file lacks it.</summary>
    public SofaPositions ListenerPositions { get; }

    /// <summary>ListenerView as stored, or null when the file lacks it.</summary>
    public SofaPositions ListenerViews { get; }

    /// <summary>ListenerUp as stored, or null when the file lacks it.</summary>
    public SofaPositions ListenerUps { get; }

    /// <summary>ReceiverPosition as stored (the ear positions relative to the listener), or null when the file lacks it.</summary>
    public SofaPositions ReceiverPositions { get; }

    /// <summary>EmitterPosition as stored, or null when the file lacks it.</summary>
    public SofaPositions EmitterPositions { get; }

    /// <summary>
    /// The source position of a measurement relative to the listener, in the listener's own
    /// SOFA cartesian frame (+X where the listener looks, +Y to the listener's left, +Z up):
    /// SourcePosition minus ListenerPosition, rotated by ListenerView and ListenerUp.
    /// </summary>
    /// <param name="measurement">Measurement index, 0 to M - 1.</param>
    /// <returns>The relative position in metres.</returns>
    public SofaCartesianCoordinate GetSourceRelativePosition(int measurement)
    {
        CheckMeasurement(measurement);
        return _relativeSources[measurement];
    }

    /// <summary>The listener-relative source position of a measurement in SOFA spherical coordinates (degrees, metres).</summary>
    /// <param name="measurement">Measurement index, 0 to M - 1.</param>
    /// <returns>Azimuth, elevation and distance as heard by the listener.</returns>
    public SofaSphericalCoordinate GetSourceDirection(int measurement) => SofaCoordinates.ToSpherical(GetSourceRelativePosition(measurement));

    /// <summary>The listener-relative direction of a measurement as a unit vector in the world convention (+X right, +Y up, -Z forward).</summary>
    /// <param name="measurement">Measurement index, 0 to M - 1.</param>
    /// <returns>The unit direction (zero when the source sits at the listener's position).</returns>
    public Vector3 GetSourceWorldDirection(int measurement)
    {
        Vector3 world = SofaCoordinates.ToWorld(GetSourceRelativePosition(measurement));
        float length = world.Length();
        return length > 0 ? world / length : Vector3.Zero;
    }

    /// <summary>The listener-relative distance of a measurement's source, in metres.</summary>
    /// <param name="measurement">Measurement index, 0 to M - 1.</param>
    /// <returns>The distance in metres.</returns>
    public double GetSourceDistance(int measurement) => GetSourceRelativePosition(measurement).Length;

    /// <summary>Builds the direction lookup (nearest measurement and interpolation weights) over this file's measurement grid.</summary>
    /// <returns>A new lookup; build it once and share it.</returns>
    public SofaDirectionLookup CreateDirectionLookup() => new SofaDirectionLookup(this);

    /// <inheritdoc />
    public override string ToString() => string.Format(CultureInfo.InvariantCulture, "SOFA {0} {1}: M={2} R={3} N={4} at {5} Hz", SofaConventions, SofaConventionsVersion, MeasurementCount, ReceiverCount, SampleCount, SamplingRate);

    private void CheckMeasurement(int measurement)
    {
        if ((uint)measurement >= (uint)MeasurementCount)
        {
            throw new ArgumentOutOfRangeException(nameof(measurement), measurement, "Measurement index must be 0 to " + (MeasurementCount - 1).ToString(CultureInfo.InvariantCulture) + ".");
        }
    }

    private void CheckReceiver(int receiver)
    {
        if ((uint)receiver >= (uint)ReceiverCount)
        {
            throw new ArgumentOutOfRangeException(nameof(receiver), receiver, "Receiver index must be 0 (left) or 1 (right).");
        }
    }
}
