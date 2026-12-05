using System;
using System.IO;
using System.Numerics;
using CodeBrix.Audio.Sofa.Tests.Fixtures;
using SilverAssertions;
using Xunit;

namespace CodeBrix.Audio.Sofa.Tests;

public class SofaFileTests
{
    /// <summary>Named feature combinations; each maps to one <see cref="SofaFixture"/> in <see cref="Fixture"/>.</summary>
    public static TheoryData<string> Combinations => new TheoryData<string>
    {
        "sb0-oh1-symboltable-contiguous",
        "sb0-oh1-symboltable-chunked-deflate-shuffle",
        "sb0-oh2-dense-dense-chunked-deflate-shuffle",
        "sb1-oh1-symboltable-compact-layout",
        "sb2-oh2-compact-compact-contiguous",
        "sb2-oh2-dense-dense-chunked-deflate-shuffle-fletcher",
        "sb2-oh2-dense-compact-chunked-fletcher",
        "sb3-oh2-compact-dense-chunked-deflate",
        "sb3-oh2-dense-dense-chunked-shuffle-edgechunks",
        "sb2-oh2-compact-compact-varstrings",
        "sb2-oh2-dense-dense-varstrings",
        "sb0-oh1-symboltable-varstrings",
        "sb2-oh2-compact-compact-float32",
        "sb2-oh2-compact-compact-float32be-chunked",
        "sb2-oh2-compact-compact-float64be",
        "sb0-oh2-compact-compact-userblock512",
        "sb2-oh2-dense-dense-userblock1024-chunked-deflate",
        "sb2-oh2-compact-compact-deflate0",
    };

    internal static SofaFixture Fixture(string name) => name switch
    {
        "sb0-oh1-symboltable-contiguous" => new SofaFixture { SuperblockVersion = 0, ObjectHeaderVersion = 1, Links = TestLinkStorage.SymbolTable },
        "sb0-oh1-symboltable-chunked-deflate-shuffle" => new SofaFixture { SuperblockVersion = 0, ObjectHeaderVersion = 1, Links = TestLinkStorage.SymbolTable, IrLayout = TestLayout.Chunked, IrChunk = new ulong[] { 5, 1, 8 }, Deflate = 6, Shuffle = true },
        "sb0-oh2-dense-dense-chunked-deflate-shuffle" => new SofaFixture { SuperblockVersion = 0, Links = TestLinkStorage.Dense, Attributes = TestAttributeStorage.Dense, IrLayout = TestLayout.Chunked, IrChunk = new ulong[] { 14, 2, 16 }, Deflate = 9, Shuffle = true },
        "sb1-oh1-symboltable-compact-layout" => new SofaFixture { SuperblockVersion = 1, ObjectHeaderVersion = 1, Links = TestLinkStorage.SymbolTable, IrLayout = TestLayout.Compact, Samples = 8 },
        "sb2-oh2-compact-compact-contiguous" => new SofaFixture(),
        "sb2-oh2-dense-dense-chunked-deflate-shuffle-fletcher" => new SofaFixture { Links = TestLinkStorage.Dense, Attributes = TestAttributeStorage.Dense, IrLayout = TestLayout.Chunked, IrChunk = new ulong[] { 4, 1, 16 }, Deflate = 1, Shuffle = true, Fletcher32 = true },
        "sb2-oh2-dense-compact-chunked-fletcher" => new SofaFixture { Links = TestLinkStorage.Dense, IrLayout = TestLayout.Chunked, IrChunk = new ulong[] { 3, 2, 5 }, Fletcher32 = true },
        "sb3-oh2-compact-dense-chunked-deflate" => new SofaFixture { SuperblockVersion = 3, Attributes = TestAttributeStorage.Dense, IrLayout = TestLayout.Chunked, IrChunk = new ulong[] { 7, 2, 16 }, Deflate = 4 },
        "sb3-oh2-dense-dense-chunked-shuffle-edgechunks" => new SofaFixture { SuperblockVersion = 3, Links = TestLinkStorage.Dense, Attributes = TestAttributeStorage.Dense, IrLayout = TestLayout.Chunked, IrChunk = new ulong[] { 5, 1, 7 }, Shuffle = true },
        "sb2-oh2-compact-compact-varstrings" => new SofaFixture { VariableLengthStrings = true },
        "sb2-oh2-dense-dense-varstrings" => new SofaFixture { Links = TestLinkStorage.Dense, Attributes = TestAttributeStorage.Dense, VariableLengthStrings = true },
        "sb0-oh1-symboltable-varstrings" => new SofaFixture { SuperblockVersion = 0, ObjectHeaderVersion = 1, Links = TestLinkStorage.SymbolTable, VariableLengthStrings = true },
        "sb2-oh2-compact-compact-float32" => new SofaFixture { IrType = TestNumberType.Float32LE },
        "sb2-oh2-compact-compact-float32be-chunked" => new SofaFixture { IrType = TestNumberType.Float32BE, IrLayout = TestLayout.Chunked, IrChunk = new ulong[] { 6, 1, 6 }, Deflate = 5, Shuffle = true },
        "sb2-oh2-compact-compact-float64be" => new SofaFixture { IrType = TestNumberType.Float64BE },
        "sb0-oh2-compact-compact-userblock512" => new SofaFixture { SuperblockVersion = 0, UserBlock = 512 },
        "sb2-oh2-dense-dense-userblock1024-chunked-deflate" => new SofaFixture { UserBlock = 1024, Links = TestLinkStorage.Dense, Attributes = TestAttributeStorage.Dense, IrLayout = TestLayout.Chunked, IrChunk = new ulong[] { 8, 2, 8 }, Deflate = 2 },
        "sb2-oh2-compact-compact-deflate0" => new SofaFixture { IrLayout = TestLayout.Chunked, IrChunk = new ulong[] { 14, 2, 16 }, Deflate = 0 },
        _ => throw new ArgumentException("Unknown combination " + name),
    };

    [Theory]
    [MemberData(nameof(Combinations))]
    public void Open_returns_the_written_impulse_responses_exactly(string combination)
    {
        //Arrange
        SofaFixture fixture = Fixture(combination);

        //Act
        SofaFile file = fixture.Open();

        //Assert
        file.MeasurementCount.Should().Be(fixture.MeasurementCount);
        file.ReceiverCount.Should().Be(2);
        file.SampleCount.Should().Be(fixture.Samples);
        file.ImpulseResponses.Length.Should().Be(fixture.MeasurementCount * 2 * fixture.Samples);
        for (int m = 0; m < file.MeasurementCount; m++)
        {
            for (int r = 0; r < 2; r++)
            {
                ReadOnlySpan<float> ir = file.GetImpulseResponse(m, r);
                for (int n = 0; n < file.SampleCount; n++)
                {
                    ir[n].Should().Be((float)SofaFixture.IrValue(m, r, n));
                }
            }
        }
    }

    [Theory]
    [MemberData(nameof(Combinations))]
    public void Open_returns_the_written_metadata(string combination)
    {
        //Arrange
        SofaFixture fixture = Fixture(combination);

        //Act
        SofaFile file = fixture.Open();

        //Assert
        file.Conventions.Should().Be("SOFA");
        file.Version.Should().Be("2.1");
        file.SofaConventions.Should().Be("SimpleFreeFieldHRIR");
        file.SofaConventionsVersion.Should().Be("1.0");
        file.DataType.Should().Be("FIR");
        file.RoomType.Should().Be("free field");
        file.Title.Should().Be("Synthetic HRIR fixture");
        file.Organization.Should().Be("Grüße & Co (non-ASCII check)");
        file.ApiName.Should().Be("CodeBrix test writer");
        file.ApplicationName.Should().Be(string.Empty);
        file.GetAttribute("DatabaseName").Should().Be("Synthetic");
        file.GetAttribute("NoSuchAttribute").Should().BeNull();
        file.SamplingRate.Should().Be(48000.0);
        file.SourcePositions.Count.Should().Be(fixture.MeasurementCount);
        file.SourcePositions.Type.Should().Be(SofaCoordinateType.Spherical);
        file.SourcePositions.Units.Should().Be("degree, degree, metre");
        file.ListenerViews.GetCartesian(0).Should().Be(new SofaCartesianCoordinate(1, 0, 0));
        file.ReceiverPositions.Count.Should().Be(2);
        file.ReceiverPositions.GetCartesian(SofaFile.LeftReceiver).Y.Should().Be(0.09);
        file.EmitterPositions.Count.Should().Be(1);
        file.GetDelay(3, 1).Should().Be(SofaFixture.DelayValue(0, 1));
    }

    [Fact]
    public void GetDelay_returns_per_measurement_delays()
    {
        //Arrange
        SofaFile file = new SofaFixture { DelayPerMeasurement = true }.Open();

        //Act
        double delay = file.GetDelay(7, 1);

        //Assert
        file.HasDelayPerMeasurement.Should().BeTrue();
        delay.Should().Be(SofaFixture.DelayValue(7, 1));
    }

    [Fact]
    public void GetDelay_returns_zero_when_the_file_has_no_delays()
    {
        //Arrange
        SofaFile file = new SofaFixture { OmitDelay = true }.Open();

        //Act
        double delay = file.GetDelay(2, 0);

        //Assert
        file.HasDelayPerMeasurement.Should().BeFalse();
        delay.Should().Be(0.0);
    }

    [Theory]
    [InlineData("SimpleFreeFieldHRTF")]
    [InlineData("GeneralFIR")]
    [InlineData("SimpleFreeFieldSOS")]
    [InlineData("SingleRoomSRIR")]
    public void Open_rejects_other_conventions_naming_them(string convention)
    {
        //Arrange
        byte[] bytes = new SofaFixture { Convention = convention }.Build();

        //Act
        Action open = () => SofaFile.Open(new MemoryStream(bytes));

        //Assert
        open.Should().Throw<SofaFormatException>().WithMessage("SOFA convention '" + convention + "' is not supported; only SimpleFreeFieldHRIR*");
    }

    [Fact]
    public void Open_rejects_a_file_without_the_SOFA_conventions_attribute()
    {
        //Arrange
        byte[] bytes = new SofaFixture { Conventions = "CF-1.6" }.Build();

        //Act
        Action open = () => SofaFile.Open(new MemoryStream(bytes));

        //Assert
        open.Should().Throw<SofaFormatException>().WithMessage("*not a SOFA file*'CF-1.6'*");
    }

    [Fact]
    public void Open_rejects_a_data_type_other_than_FIR()
    {
        //Arrange
        byte[] bytes = new SofaFixture { DataType = "TF" }.Build();

        //Act
        Action open = () => SofaFile.Open(new MemoryStream(bytes));

        //Assert
        open.Should().Throw<SofaFormatException>().WithMessage("SOFA DataType 'TF' is not supported; only SimpleFreeFieldHRIR*");
    }

    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    [InlineData(4)]
    public void Open_rejects_a_receiver_count_other_than_two(int receivers)
    {
        //Arrange
        byte[] bytes = new SofaFixture { Receivers = receivers }.Build();

        //Act
        Action open = () => SofaFile.Open(new MemoryStream(bytes));

        //Assert
        open.Should().Throw<SofaFormatException>().WithMessage("*R = 2 receivers*R = " + receivers + "*");
    }

    [Fact]
    public void Open_rejects_a_sampling_rate_not_in_hertz()
    {
        //Arrange
        byte[] bytes = new SofaFixture { SamplingRateUnits = "kilohertz" }.Build();

        //Act
        Action open = () => SofaFile.Open(new MemoryStream(bytes));

        //Assert
        open.Should().Throw<SofaFormatException>().WithMessage("*Data.SamplingRate has units 'kilohertz'*hertz*");
    }

    [Fact]
    public void Open_accepts_a_sampling_rate_without_units()
    {
        //Arrange
        SofaFixture fixture = new SofaFixture { SamplingRateUnits = null, SamplingRate = 44100 };

        //Act
        SofaFile file = fixture.Open();

        //Assert
        file.SamplingRate.Should().Be(44100.0);
    }

    [Fact]
    public void Open_reads_unallocated_chunks_as_the_fill_value()
    {
        //Arrange
        SofaFixture fixture = new SofaFixture { IrLayout = TestLayout.Chunked, IrChunk = new ulong[] { 2, 2, 16 }, Deflate = 1, IrFillValue = -0.25, SkippedChunks = new[] { 1, 3 } };

        //Act
        SofaFile file = fixture.Open();

        //Assert
        for (int m = 0; m < file.MeasurementCount; m++)
        {
            bool skipped = m / 2 == 1 || m / 2 == 3;
            float expected = skipped ? -0.25f : (float)SofaFixture.IrValue(m, 1, 5);
            file.GetImpulseResponse(m, 1)[5].Should().Be(expected);
        }
    }

    [Fact]
    public void GetSourceDirection_converts_cartesian_source_positions()
    {
        //Arrange
        SofaFixture spherical = new SofaFixture();
        SofaFixture cartesian = new SofaFixture { CartesianSources = true };

        //Act
        SofaFile a = spherical.Open();
        SofaFile b = cartesian.Open();

        //Assert
        b.SourcePositions.Type.Should().Be(SofaCoordinateType.Cartesian);
        for (int m = 0; m < a.MeasurementCount; m++)
        {
            SofaCartesianCoordinate pa = a.GetSourceRelativePosition(m);
            SofaCartesianCoordinate pb = b.GetSourceRelativePosition(m);
            pb.X.Should().BeApproximately(pa.X, 1e-12);
            pb.Y.Should().BeApproximately(pa.Y, 1e-12);
            pb.Z.Should().BeApproximately(pa.Z, 1e-12);
        }
    }

    [Fact]
    public void GetSourceWorldDirection_maps_the_sofa_left_to_world_minus_x()
    {
        //Arrange
        SofaFile file = new SofaFixture().Open();

        //Act
        Vector3 left = file.GetSourceWorldDirection(3); // azimuth 90
        Vector3 front = file.GetSourceWorldDirection(0); // azimuth 0
        Vector3 up = file.GetSourceWorldDirection(12); // elevation 90

        //Assert
        left.X.Should().BeApproximately(-1f, 1e-6f);
        front.Z.Should().BeApproximately(-1f, 1e-6f);
        up.Y.Should().BeApproximately(1f, 1e-6f);
        file.GetSourceDistance(3).Should().BeApproximately(1.5, 1e-12);
        file.GetSourceDirection(3).Azimuth.Should().BeApproximately(90.0, 1e-9);
    }

    [Fact]
    public void Open_tolerates_a_legal_cycle_of_hard_links()
    {
        //Arrange
        SofaFixture fixture = new SofaFixture { AddCyclicSubgroup = true, Links = TestLinkStorage.Dense };

        //Act
        SofaFile file = fixture.Open();

        //Assert
        file.MeasurementCount.Should().Be(fixture.MeasurementCount);
    }

    [Fact]
    public void GetImpulseResponse_throws_on_an_index_out_of_range()
    {
        //Arrange
        SofaFile file = new SofaFixture().Open();

        //Act
        Action badMeasurement = () => file.GetImpulseResponse(file.MeasurementCount, 0);
        Action badReceiver = () => file.GetImpulseResponse(0, 2);

        //Assert
        badMeasurement.Should().Throw<ArgumentOutOfRangeException>();
        badReceiver.Should().Throw<ArgumentOutOfRangeException>();
    }

    [Fact]
    public void Open_leaves_the_stream_open()
    {
        //Arrange
        MemoryStream stream = new MemoryStream(new SofaFixture().Build());

        //Act
        SofaFile.Open(stream);

        //Assert
        stream.CanRead.Should().BeTrue();
    }

    [Fact]
    public void Open_reads_a_file_from_a_path()
    {
        //Arrange
        string path = Path.Combine(Path.GetTempPath(), "codebrix-sofa-test-" + Guid.NewGuid().ToString("N") + ".sofa");
        File.WriteAllBytes(path, new SofaFixture().Build());

        //Act
        SofaFile file;
        try
        {
            file = SofaFile.Open(path);
        }
        finally
        {
            File.Delete(path);
        }

        //Assert
        file.MeasurementCount.Should().Be(14);
    }

    [Fact]
    public void Attributes_lists_every_text_attribute()
    {
        //Arrange
        SofaFile file = new SofaFixture().Open();

        //Act
        var attributes = file.Attributes;

        //Assert
        attributes.ContainsKey("SOFAConventions").Should().BeTrue();
        attributes["License"].Should().Be("No license; generated in memory by the tests");
        attributes.ContainsKey("ApplicationName").Should().BeTrue();
    }
}
