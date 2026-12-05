using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using CodeBrix.Audio.Sofa.Internal.Hdf5;

namespace CodeBrix.Audio.Sofa.Internal;

/// <summary>Everything a <see cref="SofaFile"/> holds, as read and validated by <see cref="SofaFileReader"/>.</summary>
internal sealed class SofaFileContent
{
    internal Dictionary<string, string> Attributes { get; set; }

    internal int MeasurementCount { get; set; }

    internal int ReceiverCount { get; set; }

    internal int SampleCount { get; set; }

    internal double SamplingRate { get; set; }

    internal float[] ImpulseResponses { get; set; }

    internal double[] Delays { get; set; }

    internal bool DelayPerMeasurement { get; set; }

    internal SofaPositions SourcePositions { get; set; }

    internal SofaPositions ListenerPositions { get; set; }

    internal SofaPositions ListenerViews { get; set; }

    internal SofaPositions ListenerUps { get; set; }

    internal SofaPositions ReceiverPositions { get; set; }

    internal SofaPositions EmitterPositions { get; set; }

    internal SofaCartesianCoordinate[] RelativeSources { get; set; }
}

/// <summary>
/// Reads and validates the SimpleFreeFieldHRIR convention (AES69 / sofaconventions.org) on top of
/// the managed HDF5 reader.
/// </summary>
internal static class SofaFileReader
{
    internal static SofaFileContent Read(Stream stream)
    {
        using Hdf5File file = Hdf5File.Open(stream, leaveOpen: true);
        Hdf5Group root = file.Root;
        SofaFileContent content = new SofaFileContent { Attributes = ReadAttributes(root) };
        ValidateConvention(content.Attributes);

        Hdf5Dataset ir = RequireDataset(root, "Data.IR");
        if (ir.Space.Rank != 3)
        {
            throw new SofaFormatException("SOFA variable Data.IR must have three dimensions (M x R x N); it has " + ir.Space.Describe() + ".");
        }
        int[] dims = ir.Space.DimensionsAsInt("dataset /Data.IR");
        int m = dims[0];
        int r = dims[1];
        int n = dims[2];
        if (m < 1 || n < 1)
        {
            throw new SofaFormatException("SOFA variable Data.IR is empty (" + ir.Space.Describe() + ").");
        }
        if (r != 2)
        {
            throw new SofaFormatException("SimpleFreeFieldHRIR data must have R = 2 receivers (left and right ear) for HRIR use; this file has R = " + r.ToString(CultureInfo.InvariantCulture) + ".");
        }
        content.MeasurementCount = m;
        content.ReceiverCount = r;
        content.SampleCount = n;
        content.ImpulseResponses = ir.ReadSingles();
        content.SamplingRate = ReadSamplingRate(root, m);
        ReadDelays(root, content, m, r);

        content.SourcePositions = ReadPositions(root, "SourcePosition", SofaCoordinateType.Spherical, true);
        if (content.SourcePositions.Count != 1 && content.SourcePositions.Count != m)
        {
            throw new SofaFormatException("SOFA variable SourcePosition holds " + content.SourcePositions.Count.ToString(CultureInfo.InvariantCulture) + " positions; it must hold 1 or M = " + m.ToString(CultureInfo.InvariantCulture) + ".");
        }
        content.ListenerPositions = ReadPositions(root, "ListenerPosition", SofaCoordinateType.Cartesian, false);
        content.ListenerViews = ReadPositions(root, "ListenerView", SofaCoordinateType.Cartesian, false);
        content.ListenerUps = ReadPositions(root, "ListenerUp", SofaCoordinateType.Cartesian, false);
        content.ReceiverPositions = ReadPositions(root, "ReceiverPosition", SofaCoordinateType.Cartesian, false);
        content.EmitterPositions = ReadPositions(root, "EmitterPosition", SofaCoordinateType.Cartesian, false);
        content.RelativeSources = RelativeSources(content, m);
        return content;
    }

    private static Dictionary<string, string> ReadAttributes(Hdf5Object root)
    {
        Dictionary<string, string> attributes = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (Hdf5Attribute attribute in root.Attributes)
        {
            string value = attribute.ReadAsText();
            if (value != null)
            {
                attributes[attribute.Name] = value;
            }
        }
        return attributes;
    }

    private static string Clean(string value) => value?.Trim();

    private static void ValidateConvention(Dictionary<string, string> attributes)
    {
        attributes.TryGetValue("Conventions", out string conventions);
        if (!string.Equals(Clean(conventions), "SOFA", StringComparison.OrdinalIgnoreCase))
        {
            throw new SofaFormatException("The file is HDF5 but not a SOFA file: its global attribute Conventions is " + Quote(conventions) + ", expected 'SOFA'.");
        }
        attributes.TryGetValue("SOFAConventions", out string convention);
        if (!string.Equals(Clean(convention), SofaFile.SupportedConvention, StringComparison.Ordinal))
        {
            throw new SofaFormatException("SOFA convention " + Quote(convention) + " is not supported; only " + SofaFile.SupportedConvention + " (DataType FIR) is supported.");
        }
        attributes.TryGetValue("DataType", out string dataType);
        if (!string.Equals(Clean(dataType), "FIR", StringComparison.Ordinal))
        {
            throw new SofaFormatException("SOFA DataType " + Quote(dataType) + " is not supported; only " + SofaFile.SupportedConvention + " (DataType FIR) is supported.");
        }
    }

    private static string Quote(string value) => value == null ? "(missing)" : "'" + value + "'";

    private static Hdf5Dataset RequireDataset(Hdf5Group root, string name)
    {
        Hdf5Dataset dataset = FindDataset(root, name);
        if (dataset == null)
        {
            throw new SofaFormatException("SOFA variable " + name + " is missing.");
        }
        return dataset;
    }

    private static Hdf5Dataset FindDataset(Hdf5Group root, string name)
    {
        Hdf5Object found = root.Open(name);
        if (found == null)
        {
            return null;
        }
        if (found is Hdf5Dataset dataset)
        {
            return dataset;
        }
        throw new SofaFormatException("SOFA variable " + name + " is not a dataset.");
    }

    private static double ReadSamplingRate(Hdf5Group root, int m)
    {
        Hdf5Dataset dataset = RequireDataset(root, "Data.SamplingRate");
        Hdf5Attribute units = dataset.FindAttribute("Units");
        if (units != null)
        {
            string text = Clean(units.ReadAsText());
            if (!string.IsNullOrEmpty(text) && !string.Equals(text, "hertz", StringComparison.OrdinalIgnoreCase) && !string.Equals(text, "hz", StringComparison.OrdinalIgnoreCase))
            {
                throw new SofaFormatException("SOFA variable Data.SamplingRate has units '" + text + "'; it must be in hertz.");
            }
        }
        double[] values = dataset.ReadDoubles();
        if (values.Length != 1 && values.Length != m)
        {
            throw new SofaFormatException("SOFA variable Data.SamplingRate holds " + values.Length.ToString(CultureInfo.InvariantCulture) + " values; it must hold 1 or M.");
        }
        double rate = values[0];
        foreach (double value in values)
        {
            if (value != rate)
            {
                throw new SofaFormatException("SOFA variable Data.SamplingRate varies between measurements; one sampling rate for the whole file is required.");
            }
        }
        if (!(rate > 0) || double.IsInfinity(rate))
        {
            throw new SofaFormatException("SOFA variable Data.SamplingRate is not a positive number (" + rate.ToString("R", CultureInfo.InvariantCulture) + ").");
        }
        return rate;
    }

    private static void ReadDelays(Hdf5Group root, SofaFileContent content, int m, int r)
    {
        Hdf5Dataset dataset = FindDataset(root, "Data.Delay");
        if (dataset == null)
        {
            content.Delays = new double[r];
            content.DelayPerMeasurement = false;
            return;
        }
        double[] values = dataset.ReadDoubles();
        if (values.Length == r)
        {
            content.DelayPerMeasurement = false;
        }
        else if (values.Length == (long)m * r)
        {
            content.DelayPerMeasurement = true;
        }
        else
        {
            throw new SofaFormatException("SOFA variable Data.Delay has dimensions " + dataset.Space.Describe() + "; it must be I x R or M x R.");
        }
        foreach (double value in values)
        {
            if (double.IsNaN(value) || double.IsInfinity(value))
            {
                throw new SofaFormatException("SOFA variable Data.Delay holds a value that is not a finite number.");
            }
        }
        content.Delays = values;
    }

    private static SofaPositions ReadPositions(Hdf5Group root, string name, SofaCoordinateType defaultType, bool required)
    {
        Hdf5Dataset dataset = required ? RequireDataset(root, name) : FindDataset(root, name);
        if (dataset == null)
        {
            return null;
        }
        int[] shape = dataset.Space.DimensionsAsInt("dataset /" + name);
        double[] raw = dataset.ReadDoubles();
        int count;
        double[] values;
        if (shape.Length == 2 && shape[1] == 3)
        {
            count = shape[0];
            values = raw;
        }
        else if (shape.Length == 3 && shape[1] == 3)
        {
            int outer = shape[0];
            int inner = shape[2];
            count = outer * inner;
            values = new double[count * 3];
            for (int o = 0; o < outer; o++)
            {
                for (int c = 0; c < 3; c++)
                {
                    for (int i = 0; i < inner; i++)
                    {
                        values[(o * inner + i) * 3 + c] = raw[(o * 3 + c) * inner + i];
                    }
                }
            }
        }
        else if (shape.Length == 1 && shape[0] == 3)
        {
            count = 1;
            values = raw;
        }
        else
        {
            throw new SofaFormatException("SOFA variable " + name + " has dimensions " + dataset.Space.Describe() + "; positions must be X x 3 (or X x 3 x Y).");
        }
        if (count < 1)
        {
            throw new SofaFormatException("SOFA variable " + name + " holds no positions.");
        }
        foreach (double value in values)
        {
            if (double.IsNaN(value) || double.IsInfinity(value))
            {
                throw new SofaFormatException("SOFA variable " + name + " holds a value that is not a finite number.");
            }
        }
        string typeText = Clean(dataset.FindAttribute("Type")?.ReadAsText());
        string units = Clean(dataset.FindAttribute("Units")?.ReadAsText()) ?? string.Empty;
        SofaCoordinateType type;
        if (string.IsNullOrEmpty(typeText))
        {
            type = units.IndexOf("degree", StringComparison.OrdinalIgnoreCase) >= 0 || units.IndexOf("radian", StringComparison.OrdinalIgnoreCase) >= 0
                ? SofaCoordinateType.Spherical
                : defaultType;
        }
        else if (string.Equals(typeText, "cartesian", StringComparison.OrdinalIgnoreCase))
        {
            type = SofaCoordinateType.Cartesian;
        }
        else if (string.Equals(typeText, "spherical", StringComparison.OrdinalIgnoreCase))
        {
            type = SofaCoordinateType.Spherical;
        }
        else
        {
            throw new SofaFormatException("SOFA variable " + name + " uses coordinate type '" + typeText + "'; only cartesian and spherical are supported.");
        }
        (double angleScale, double distanceScale) = ParseUnits(name, units);
        return new SofaPositions(name, type, units, values, count, shape, angleScale, distanceScale);
    }

    /// <summary>
    /// Reads a SOFA Units attribute ("metre", "degree, degree, metre", ...): returns the factors
    /// that turn stored angles into degrees and stored distances into metres.
    /// </summary>
    internal static (double AngleScale, double DistanceScale) ParseUnits(string name, string units)
    {
        double angle = 1.0;
        double distance = 1.0;
        if (string.IsNullOrWhiteSpace(units))
        {
            return (angle, distance);
        }
        string[] parts = units.Split(new[] { ',', ' ' }, StringSplitOptions.RemoveEmptyEntries);
        foreach (string part in parts)
        {
            string unit = part.Trim().ToLowerInvariant();
            switch (unit)
            {
                case "degree":
                case "degrees":
                case "deg":
                    angle = 1.0;
                    break;
                case "radian":
                case "radians":
                case "rad":
                    angle = 180.0 / Math.PI;
                    break;
                case "metre":
                case "meter":
                case "metres":
                case "meters":
                case "m":
                    distance = 1.0;
                    break;
                case "centimetre":
                case "centimeter":
                case "cm":
                    distance = 0.01;
                    break;
                case "millimetre":
                case "millimeter":
                case "mm":
                    distance = 0.001;
                    break;
                default:
                    throw new SofaFormatException("SOFA variable " + name + " has units '" + units + "'; unit '" + part + "' is not understood.");
            }
        }
        return (angle, distance);
    }

    private static SofaCartesianCoordinate[] RelativeSources(SofaFileContent content, int m)
    {
        SofaCartesianCoordinate[] result = new SofaCartesianCoordinate[m];
        for (int i = 0; i < m; i++)
        {
            SofaCartesianCoordinate source = content.SourcePositions.GetCartesian(content.SourcePositions.Count == 1 ? 0 : i);
            SofaCartesianCoordinate listener = Pick(content.ListenerPositions, i, new SofaCartesianCoordinate(0, 0, 0));
            SofaCartesianCoordinate view = Pick(content.ListenerViews, i, new SofaCartesianCoordinate(1, 0, 0));
            SofaCartesianCoordinate up = Pick(content.ListenerUps, i, new SofaCartesianCoordinate(0, 0, 1));
            double dx = source.X - listener.X;
            double dy = source.Y - listener.Y;
            double dz = source.Z - listener.Z;
            if (!Frame(view, up, out double[] f, out double[] l, out double[] u))
            {
                result[i] = new SofaCartesianCoordinate(dx, dy, dz);
                continue;
            }
            result[i] = new SofaCartesianCoordinate(
                dx * f[0] + dy * f[1] + dz * f[2],
                dx * l[0] + dy * l[1] + dz * l[2],
                dx * u[0] + dy * u[1] + dz * u[2]);
        }
        return result;
    }

    private static SofaCartesianCoordinate Pick(SofaPositions positions, int measurement, SofaCartesianCoordinate fallback)
    {
        if (positions == null)
        {
            return fallback;
        }
        return positions.GetCartesian(positions.Count == 1 ? 0 : Math.Min(measurement, positions.Count - 1));
    }

    /// <summary>The listener's orthonormal frame (front, left, up) from ListenerView and ListenerUp; false when they are degenerate.</summary>
    private static bool Frame(SofaCartesianCoordinate view, SofaCartesianCoordinate up, out double[] front, out double[] left, out double[] upward)
    {
        front = Normalize(view.X, view.Y, view.Z);
        double[] u = Normalize(up.X, up.Y, up.Z);
        left = null;
        upward = null;
        if (front == null || u == null)
        {
            return false;
        }
        // left = up x front, then re-orthogonalise up = front x left.
        left = Normalize(u[1] * front[2] - u[2] * front[1], u[2] * front[0] - u[0] * front[2], u[0] * front[1] - u[1] * front[0]);
        if (left == null)
        {
            return false;
        }
        upward = new[]
        {
            front[1] * left[2] - front[2] * left[1],
            front[2] * left[0] - front[0] * left[2],
            front[0] * left[1] - front[1] * left[0],
        };
        return true;
    }

    private static double[] Normalize(double x, double y, double z)
    {
        double length = Math.Sqrt(x * x + y * y + z * z);
        if (!(length > 1e-12))
        {
            return null;
        }
        return new[] { x / length, y / length, z / length };
    }
}
