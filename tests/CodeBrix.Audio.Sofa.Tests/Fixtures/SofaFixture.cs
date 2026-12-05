using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace CodeBrix.Audio.Sofa.Tests.Fixtures;

/// <summary>
/// Builds SOFA-shaped HDF5 files in memory through <see cref="Hdf5TestWriter"/>: global
/// attributes, Data.IR (M x R x N) with known values, Data.SamplingRate, Data.Delay and the
/// position variables. Every option maps to one HDF5 feature or one SOFA property, so tests can
/// cover each combination.
/// </summary>
internal sealed class SofaFixture
{
    internal int SuperblockVersion { get; init; } = 2;

    internal int ObjectHeaderVersion { get; init; } = 2;

    internal TestLinkStorage Links { get; init; } = TestLinkStorage.Compact;

    internal TestAttributeStorage Attributes { get; init; } = TestAttributeStorage.Compact;

    internal int UserBlock { get; init; }

    internal TestLayout IrLayout { get; init; } = TestLayout.Contiguous;

    internal ulong[] IrChunk { get; init; }

    internal bool Shuffle { get; init; }

    internal int? Deflate { get; init; }

    internal bool Fletcher32 { get; init; }

    internal int[] ExtraFilterIds { get; init; } = Array.Empty<int>();

    internal int[] SkippedChunks { get; init; } = Array.Empty<int>();

    internal double? IrFillValue { get; init; }

    internal ulong[] IrDeclaredDimensions { get; init; }

    internal TestNumberType IrType { get; init; } = TestNumberType.Float64LE;

    internal bool VariableLengthStrings { get; init; }

    internal string Conventions { get; init; } = "SOFA";

    internal string Convention { get; init; } = "SimpleFreeFieldHRIR";

    internal string DataType { get; init; } = "FIR";

    internal string SamplingRateUnits { get; init; } = "hertz";

    internal double SamplingRate { get; init; } = 48000;

    internal bool DelayPerMeasurement { get; init; }

    internal bool OmitDelay { get; init; }

    internal int Receivers { get; init; } = 2;

    internal int Samples { get; init; } = 16;

    /// <summary>Overrides <see cref="IrValue"/>: the impulse-response value at (measurement, receiver, sample).</summary>
    internal Func<int, int, int, double> IrFunction { get; init; }

    /// <summary>Overrides <see cref="DelayValue"/>: the delay of (measurement, receiver), samples (with <see cref="DelayPerMeasurement"/>; otherwise measurement 0's).</summary>
    internal Func<int, int, double> DelayFunction { get; init; }

    /// <summary>Source positions as (azimuth, elevation, radius); defaults to a 12-direction ring plus up and down.</summary>
    internal (double Azimuth, double Elevation, double Radius)[] Sources { get; init; }

    internal bool CartesianSources { get; init; }

    internal bool AddCyclicSubgroup { get; init; }

    internal bool CyclicContinuation { get; init; }

    internal int MeasurementCount => SourcesOrDefault().Length;

    internal (double Azimuth, double Elevation, double Radius)[] SourcesOrDefault()
    {
        if (Sources != null)
        {
            return Sources;
        }
        List<(double, double, double)> list = new List<(double, double, double)>();
        for (int i = 0; i < 12; i++)
        {
            list.Add((i * 30.0, 0.0, 1.5));
        }
        list.Add((0, 90, 1.5));
        list.Add((0, -90, 1.5));
        return list.ToArray();
    }

    /// <summary>The known impulse-response value at (measurement, receiver, sample); exactly representable as float32.</summary>
    internal static double IrValue(int m, int r, int n) => (((m * 7) + (r * 13) + (n * 5)) % 61 - 30) / 64.0;

    /// <summary>The delay of a measurement and receiver, in samples.</summary>
    internal static double DelayValue(int m, int r) => (m % 5) + r * 0.5;

    internal Hdf5TestWriter Writer()
    {
        (double Azimuth, double Elevation, double Radius)[] sources = SourcesOrDefault();
        int m = sources.Length;
        int r = Receivers;
        int n = Samples;
        Hdf5TestWriter writer = new Hdf5TestWriter
        {
            SuperblockVersion = SuperblockVersion,
            ObjectHeaderVersion = ObjectHeaderVersion,
            Links = Links,
            RootAttributeStorage = Attributes,
            UserBlock = UserBlock,
            AddCyclicSubgroup = AddCyclicSubgroup,
            CyclicContinuation = CyclicContinuation,
        };
        void Global(string name, string value) => writer.RootAttributes.Add(TestAttribute.Of(name, value, VariableLengthStrings));
        if (Conventions != null)
        {
            Global("Conventions", Conventions);
        }
        Global("Version", "2.1");
        if (Convention != null)
        {
            Global("SOFAConventions", Convention);
        }
        Global("SOFAConventionsVersion", "1.0");
        Global("APIName", "CodeBrix test writer");
        Global("APIVersion", "1.0");
        if (DataType != null)
        {
            Global("DataType", DataType);
        }
        Global("RoomType", "free field");
        Global("Title", "Synthetic HRIR fixture");
        Global("License", "No license; generated in memory by the tests");
        Global("Organization", "Grüße & Co (non-ASCII check)");
        Global("DatabaseName", "Synthetic");
        Global("ListenerShortName", "Test head");
        writer.RootAttributes.Add(new TestAttribute { Name = "ApplicationName", Text = "", NullDataspace = true });

        double[] ir = new double[m * r * n];
        for (int i = 0; i < m; i++)
        {
            for (int j = 0; j < r; j++)
            {
                for (int k = 0; k < n; k++)
                {
                    ir[(i * r + j) * n + k] = IrFunction != null ? IrFunction(i, j, k) : IrValue(i, j, k);
                }
            }
        }
        writer.Datasets.Add(new TestDataset
        {
            Name = "Data.IR",
            Values = ir,
            Dimensions = new[] { (ulong)m, (ulong)r, (ulong)n },
            Type = IrType,
            Layout = IrLayout,
            ChunkDimensions = IrChunk,
            Shuffle = Shuffle,
            Deflate = Deflate,
            Fletcher32 = Fletcher32,
            ExtraFilterIds = ExtraFilterIds,
            SkippedChunks = SkippedChunks,
            FillValue = IrFillValue,
            DeclaredDimensions = IrDeclaredDimensions,
        });
        writer.Datasets.Add(new TestDataset
        {
            Name = "Data.SamplingRate",
            Values = new[] { SamplingRate },
            Dimensions = new ulong[] { 1 },
            Attributes = SamplingRateUnits == null ? new List<TestAttribute>() : new List<TestAttribute> { TestAttribute.Of("Units", SamplingRateUnits, VariableLengthStrings) },
        });
        if (!OmitDelay)
        {
            int rows = DelayPerMeasurement ? m : 1;
            double[] delays = new double[rows * r];
            for (int i = 0; i < rows; i++)
            {
                for (int j = 0; j < r; j++)
                {
                    delays[i * r + j] = DelayFunction != null ? DelayFunction(DelayPerMeasurement ? i : 0, j) : DelayPerMeasurement ? DelayValue(i, j) : DelayValue(0, j);
                }
            }
            writer.Datasets.Add(new TestDataset { Name = "Data.Delay", Values = delays, Dimensions = new[] { (ulong)rows, (ulong)r } });
        }
        double[] positions;
        if (CartesianSources)
        {
            positions = sources.SelectMany(s =>
            {
                SofaCartesianCoordinate c = SofaCoordinates.ToCartesian(new SofaSphericalCoordinate(s.Azimuth, s.Elevation, s.Radius));
                return new[] { c.X, c.Y, c.Z };
            }).ToArray();
        }
        else
        {
            positions = sources.SelectMany(s => new[] { s.Azimuth, s.Elevation, s.Radius }).ToArray();
        }
        writer.Datasets.Add(new TestDataset
        {
            Name = "SourcePosition",
            Values = positions,
            Dimensions = new[] { (ulong)m, 3UL },
            Attributes = new List<TestAttribute>
            {
                TestAttribute.Of("Type", CartesianSources ? "cartesian" : "spherical", VariableLengthStrings),
                TestAttribute.Of("Units", CartesianSources ? "metre" : "degree, degree, metre", VariableLengthStrings),
            },
        });
        writer.Datasets.Add(Position("ListenerPosition", new double[] { 0, 0, 0 }, new ulong[] { 1, 3 }));
        writer.Datasets.Add(Position("ListenerView", new double[] { 1, 0, 0 }, new ulong[] { 1, 3 }));
        writer.Datasets.Add(Position("ListenerUp", new double[] { 0, 0, 1 }, new ulong[] { 1, 3 }));
        writer.Datasets.Add(Position("ReceiverPosition", new double[] { 0, 0.09, 0, 0, -0.09, 0 }.Take(3 * r).Concat(Enumerable.Repeat(0.0, Math.Max(0, 3 * r - 6))).ToArray(), new ulong[] { (ulong)r, 3, 1 }));
        writer.Datasets.Add(Position("EmitterPosition", new double[] { 0, 0, 0 }, new ulong[] { 1, 3, 1 }));
        return writer;
    }

    private TestDataset Position(string name, double[] values, ulong[] dims) => new TestDataset
    {
        Name = name,
        Values = values,
        Dimensions = dims,
        Attributes = new List<TestAttribute> { TestAttribute.Of("Type", "cartesian", VariableLengthStrings), TestAttribute.Of("Units", "metre", VariableLengthStrings) },
    };

    internal byte[] Build() => Writer().Build();

    internal SofaFile Open() => SofaFile.Open(new MemoryStream(Build()));
}
