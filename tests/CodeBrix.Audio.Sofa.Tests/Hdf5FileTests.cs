using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using CodeBrix.Audio.Sofa.Internal.Hdf5;
using CodeBrix.Audio.Sofa.Tests.Fixtures;
using SilverAssertions;
using Xunit;

namespace CodeBrix.Audio.Sofa.Tests;

public class Hdf5FileTests
{
    private static Hdf5File OpenBytes(byte[] bytes) => Hdf5File.Open(new MemoryStream(bytes), leaveOpen: false);

    private static byte[] Valid(int superblock = 0, int objectHeader = 1, TestLinkStorage links = TestLinkStorage.SymbolTable) => new SofaFixture
    {
        SuperblockVersion = superblock,
        ObjectHeaderVersion = objectHeader,
        Links = links,
        IrLayout = TestLayout.Chunked,
        IrChunk = new ulong[] { 7, 1, 8 },
        Deflate = 3,
        Shuffle = true,
    }.Build();

    [Theory]
    [InlineData(TestNumberType.Float64LE, TestLayout.Contiguous)]
    [InlineData(TestNumberType.Float64BE, TestLayout.Compact)]
    [InlineData(TestNumberType.Float32LE, TestLayout.Chunked)]
    [InlineData(TestNumberType.Float32BE, TestLayout.Contiguous)]
    [InlineData(TestNumberType.Int32LE, TestLayout.Chunked)]
    [InlineData(TestNumberType.Int16BE, TestLayout.Compact)]
    public void ReadDoubles_converts_every_number_type_and_layout(TestNumberType type, TestLayout layout)
    {
        //Arrange
        double[] values = Enumerable.Range(0, 30).Select(i => (double)((i * 37) % 23 - 11)).ToArray();
        Hdf5TestWriter writer = new Hdf5TestWriter();
        writer.Datasets.Add(new TestDataset
        {
            Name = "numbers",
            Values = values,
            Dimensions = new ulong[] { 5, 6 },
            Type = type,
            Layout = layout,
            ChunkDimensions = new ulong[] { 2, 4 },
            Deflate = layout == TestLayout.Chunked ? 5 : null,
            Shuffle = layout == TestLayout.Chunked,
        });
        using Hdf5File file = OpenBytes(writer.Build());

        //Act
        double[] read = ((Hdf5Dataset)file.Root.Open("numbers")).ReadDoubles();

        //Assert
        read.Should().Equal(values);
    }

    [Fact]
    public void Attributes_decode_numbers_and_strings_of_every_kind()
    {
        //Arrange
        Hdf5TestWriter writer = new Hdf5TestWriter { RootAttributeStorage = TestAttributeStorage.Dense };
        writer.RootAttributes.Add(TestAttribute.Of("fixed", "null padded"));
        writer.RootAttributes.Add(new TestAttribute { Name = "spaces", Text = "space padded   ", Padding = 2 });
        writer.RootAttributes.Add(new TestAttribute { Name = "terminated", Text = "null terminated", Padding = 0 });
        writer.RootAttributes.Add(TestAttribute.Of("variable", "variable length ✓", variableLength: true));
        writer.RootAttributes.Add(new TestAttribute { Name = "numbers", Numbers = new[] { 1.5, -2.0 }, NumberType = TestNumberType.Float32BE });
        writer.RootAttributes.Add(new TestAttribute { Name = "empty", Text = "", NullDataspace = true });
        using Hdf5File file = OpenBytes(writer.Build());

        //Act
        Hdf5Group root = file.Root;

        //Assert
        root.FindAttribute("fixed").ReadAsText().Should().Be("null padded");
        root.FindAttribute("spaces").ReadAsText().Should().Be("space padded");
        root.FindAttribute("terminated").ReadAsText().Should().Be("null terminated");
        root.FindAttribute("variable").ReadAsText().Should().Be("variable length ✓");
        root.FindAttribute("numbers").ReadDoubles().Should().Equal(1.5, -2.0);
        root.FindAttribute("empty").IsEmpty.Should().BeTrue();
        root.FindAttribute("empty").ReadAsText().Should().Be(string.Empty);
    }

    [Theory]
    [InlineData(TestLinkStorage.SymbolTable, 1)]
    [InlineData(TestLinkStorage.Compact, 2)]
    [InlineData(TestLinkStorage.Dense, 2)]
    public void Walk_visits_each_object_once_despite_a_cycle(TestLinkStorage links, int objectHeader)
    {
        //Arrange
        byte[] bytes = new SofaFixture { Links = links, ObjectHeaderVersion = objectHeader, AddCyclicSubgroup = true }.Build();
        using Hdf5File file = OpenBytes(bytes);

        //Act
        List<string> paths = file.Root.Walk();

        //Assert
        paths.Should().Contain("/loop");
        paths.Should().Contain("/Data.IR");
        paths.Should().OnlyHaveUniqueItems();
        ((Hdf5Group)file.Root.Open("loop")).FindLink("back").Address.Should().Be(file.RootObjectHeaderAddress);
    }

    [Fact]
    public void Open_finds_the_signature_after_a_user_block()
    {
        //Arrange
        byte[] bytes = new SofaFixture { UserBlock = 2048 }.Build();

        //Act
        using Hdf5File file = OpenBytes(bytes);

        //Assert
        file.SignatureOffset.Should().Be(2048);
        file.BaseAddress.Should().Be(2048);
        file.Root.Links.Count.Should().BeGreaterThan(5);
    }

    // ------------------------------------------------------------------ malformed files

    [Fact]
    public void Open_rejects_a_file_without_the_signature()
    {
        //Arrange
        byte[] bytes = Valid();
        bytes[1] = (byte)'X';

        //Act
        Action open = () => OpenBytes(bytes);

        //Assert
        open.Should().Throw<SofaHdf5FormatException>().WithMessage("Not an HDF5 file*signature*");
    }

    [Fact]
    public void Open_rejects_an_empty_stream()
    {
        //Act
        Action open = () => OpenBytes(Array.Empty<byte>());

        //Assert
        open.Should().Throw<SofaHdf5FormatException>();
    }

    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    public void Open_rejects_a_truncated_file(int superblock)
    {
        //Arrange
        byte[] bytes = Valid(superblock, superblock == 0 ? 1 : 2, superblock == 0 ? TestLinkStorage.SymbolTable : TestLinkStorage.Dense);
        byte[] truncated = bytes.Take(bytes.Length / 2).ToArray();

        //Act
        Action open = () => SofaFile.Open(new MemoryStream(truncated));

        //Assert
        open.Should().Throw<SofaHdf5FormatException>().WithMessage("*truncated*");
    }

    [Fact]
    public void Open_rejects_a_root_address_past_the_end_of_the_file()
    {
        //Arrange
        byte[] bytes = Valid();
        // Superblock v0: the root object header address sits at byte 64 (8 + 16 fixed bytes, 4 addresses, link name offset).
        BitConverter.GetBytes(1UL << 40).CopyTo(bytes, 64);

        //Act
        Action open = () => SofaFile.Open(new MemoryStream(bytes));

        //Assert
        open.Should().Throw<SofaHdf5FormatException>().WithMessage("*past the end of the file*");
    }

    [Fact]
    public void Open_rejects_an_unsupported_superblock_version()
    {
        //Arrange
        byte[] bytes = Valid();
        bytes[8] = 7;

        //Act
        Action open = () => OpenBytes(bytes);

        //Assert
        open.Should().Throw<SofaHdf5NotSupportedException>().WithMessage("HDF5 feature not supported: superblock version 7");
    }

    [Fact]
    public void Open_rejects_a_superblock_with_a_bad_checksum()
    {
        //Arrange
        byte[] bytes = Valid(2, 2, TestLinkStorage.Dense);
        bytes[20] ^= 0x01; // inside the base address

        //Act
        Action open = () => OpenBytes(bytes);

        //Assert
        open.Should().Throw<SofaHdf5FormatException>().WithMessage("*checksum mismatch*superblock*");
    }

    [Fact]
    public void Open_rejects_an_object_header_with_a_bad_checksum()
    {
        //Arrange
        Hdf5TestWriter writer = new SofaFixture { Links = TestLinkStorage.Compact }.Writer();
        byte[] bytes = writer.Build();
        long root = (long)writer.Addresses["/"];
        bytes[root + 20] ^= 0x40;

        //Act
        Action open = () => SofaFile.Open(new MemoryStream(bytes));

        //Assert
        open.Should().Throw<SofaHdf5FormatException>().WithMessage("*checksum mismatch*object header of /*");
    }

    [Fact]
    public void Open_detects_cyclic_object_header_continuations()
    {
        //Arrange
        byte[] bytes = new SofaFixture { CyclicContinuation = true }.Build();

        //Act
        Action open = () => SofaFile.Open(new MemoryStream(bytes));

        //Assert
        open.Should().Throw<SofaHdf5FormatException>().WithMessage("*continuation chunks form a cycle*");
    }

    [Fact]
    public void Open_detects_a_cyclic_v1_btree()
    {
        //Arrange
        byte[] bytes = new SofaFixture { SuperblockVersion = 0, ObjectHeaderVersion = 1, Links = TestLinkStorage.SymbolTable }.Build();
        int node = IndexOf(bytes, new byte[] { (byte)'T', (byte)'R', (byte)'E', (byte)'E', 0 });
        bytes[node + 5] = 1; // level 1: the child is another tree node...
        BitConverter.GetBytes((ulong)node).CopyTo(bytes, node + 8 + 16 + 8); // ...which is this node again

        //Act
        Action open = () => SofaFile.Open(new MemoryStream(bytes));

        //Assert
        open.Should().Throw<SofaHdf5FormatException>().WithMessage("*v1 B-tree nodes form a cycle*");
    }

    [Fact]
    public void Open_names_an_unknown_filter()
    {
        //Arrange
        byte[] bytes = new SofaFixture { IrLayout = TestLayout.Chunked, IrChunk = new ulong[] { 7, 2, 16 }, ExtraFilterIds = new[] { 32015 } }.Build();

        //Act
        Action open = () => SofaFile.Open(new MemoryStream(bytes));

        //Assert
        open.Should().Throw<SofaHdf5NotSupportedException>().WithMessage("HDF5 feature not supported: filter 32015 (Zstandard) on dataset /Data.IR");
    }

    [Fact]
    public void Open_names_the_SZIP_filter()
    {
        //Arrange
        byte[] bytes = new SofaFixture { ObjectHeaderVersion = 1, Links = TestLinkStorage.SymbolTable, SuperblockVersion = 0, IrLayout = TestLayout.Chunked, IrChunk = new ulong[] { 7, 2, 16 }, ExtraFilterIds = new[] { 4 } }.Build();

        //Act
        Action open = () => SofaFile.Open(new MemoryStream(bytes));

        //Assert
        open.Should().Throw<SofaHdf5NotSupportedException>().Which.Feature.Should().Be("filter 4 (SZIP) on dataset /Data.IR");
    }

    [Fact]
    public void Open_rejects_a_damaged_fletcher32_chunk()
    {
        //Arrange
        byte[] bytes = new SofaFixture { IrLayout = TestLayout.Chunked, IrChunk = new ulong[] { 14, 2, 16 }, Fletcher32 = true }.Build();
        byte[] firstValues = Enumerable.Range(0, 4).SelectMany(n => BitConverter.GetBytes(SofaFixture.IrValue(0, 0, n))).ToArray();
        int chunk = IndexOf(bytes, firstValues);
        bytes[chunk + 3] ^= 0x10;

        //Act
        Action open = () => SofaFile.Open(new MemoryStream(bytes));

        //Assert
        open.Should().Throw<SofaHdf5FormatException>().WithMessage("*Fletcher32 checksum mismatch*Data.IR*");
    }

    [Fact]
    public void Open_rejects_corrupt_deflate_data()
    {
        //Arrange
        byte[] bytes = new SofaFixture { IrLayout = TestLayout.Chunked, IrChunk = new ulong[] { 14, 2, 16 }, Deflate = 6 }.Build();
        int stream = IndexOf(bytes, new byte[] { 0x78 });
        // Find the zlib header of the Data.IR chunk: 0x78 followed by a valid check byte.
        while (((bytes[stream] << 8) | bytes[stream + 1]) % 31 != 0)
        {
            stream = IndexOf(bytes, new byte[] { 0x78 }, stream + 1);
        }
        for (int i = 4; i < 40; i++)
        {
            bytes[stream + i] ^= 0xA5;
        }

        //Act
        Action open = () => SofaFile.Open(new MemoryStream(bytes));

        //Assert
        open.Should().Throw<SofaHdf5FormatException>();
    }

    [Fact]
    public void Open_refuses_an_absurdly_large_dataset_without_allocating_it()
    {
        //Arrange
        byte[] bytes = new SofaFixture { IrDeclaredDimensions = new ulong[] { 1UL << 40, 2, 16 } }.Build();
        long before = GC.GetAllocatedBytesForCurrentThread();

        //Act
        Action open = () => SofaFile.Open(new MemoryStream(bytes));

        //Assert
        open.Should().Throw<SofaHdf5NotSupportedException>().WithMessage("*larger than the reader's limit*Data.IR*");
        (GC.GetAllocatedBytesForCurrentThread() - before).Should().BeLessThan(64L * 1024 * 1024);
    }

    [Fact]
    public void Open_rejects_contiguous_storage_smaller_than_the_dataspace()
    {
        //Arrange
        byte[] bytes = new SofaFixture { IrDeclaredDimensions = new ulong[] { 100000, 2, 16 } }.Build();

        //Act
        Action open = () => SofaFile.Open(new MemoryStream(bytes));

        //Assert
        open.Should().Throw<SofaHdf5FormatException>().WithMessage("*smaller than its dataspace needs*");
    }

    [Fact]
    public void Open_survives_random_damage_with_only_sofa_exceptions()
    {
        //Arrange
        List<byte[]> originals = new List<byte[]>
        {
            Valid(0, 1, TestLinkStorage.SymbolTable),
            new SofaFixture { Links = TestLinkStorage.Dense, Attributes = TestAttributeStorage.Dense, IrLayout = TestLayout.Chunked, IrChunk = new ulong[] { 4, 1, 16 }, Deflate = 1, Shuffle = true, Fletcher32 = true, VariableLengthStrings = true }.Build(),
            new SofaFixture { SuperblockVersion = 3, Links = TestLinkStorage.Compact }.Build(),
        };
        Random random = new Random(20261204);
        int opened = 0;
        int rejected = 0;
        Stopwatch clock = Stopwatch.StartNew();

        //Act
        for (int trial = 0; trial < 1500; trial++)
        {
            byte[] bytes = (byte[])originals[trial % originals.Count].Clone();
            int damage = 1 + random.Next(8);
            for (int d = 0; d < damage; d++)
            {
                int at = random.Next(bytes.Length);
                bytes[at] = random.Next(4) == 0 ? (byte)0xFF : (byte)random.Next(256);
            }
            if (trial % 10 == 0)
            {
                bytes = bytes.Take(random.Next(bytes.Length)).ToArray();
            }
            try
            {
                SofaFile file = SofaFile.Open(new MemoryStream(bytes));
                new SofaDirectionLookup(file).FindNearest(new System.Numerics.Vector3(1, 0, 0));
                opened++;
            }
            catch (SofaException)
            {
                rejected++;
            }
        }

        //Assert
        (opened + rejected).Should().Be(1500);
        rejected.Should().BeGreaterThan(0);
        clock.Elapsed.TotalSeconds.Should().BeLessThan(60);
    }

    private static int IndexOf(byte[] data, byte[] pattern, int start = 0)
    {
        for (int i = start; i <= data.Length - pattern.Length; i++)
        {
            bool match = true;
            for (int j = 0; j < pattern.Length && match; j++)
            {
                match = data[i + j] == pattern[j];
            }
            if (match)
            {
                return i;
            }
        }
        throw new InvalidOperationException("Pattern not found in the fixture.");
    }
}
