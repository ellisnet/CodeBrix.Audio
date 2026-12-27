using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Xml.Linq;
using CodeBrix.Audio.Wave;
using SilverAssertions;
using Xunit;

namespace CodeBrix.Audio.MidiConnect.Tests;

/// <summary>
/// The two-packages-one-version rule, checked against the packages the build actually produced:
/// this add-on's ONLY declared dependency must be CodeBrix.Audio.Core - never the desktop package -
/// at the very version of Core that was built alongside it, or the pair cannot be published together.
/// </summary>
/// <remarks>
/// <para>
/// The versions come from Directory.Build.props at the repository root, which computes
/// <c>BuildVersion</c> once and hands the same value to every project. The dependency version
/// NuGet writes into this package's nuspec is read out of the CodeBrix.Audio project as it was
/// evaluated in the same build, so the two agree by construction; these tests are what keep that
/// true if the arrangement is ever changed.
/// </para>
/// <para>
/// They read the .nupkg files rather than trusting anything: with GeneratePackageOnBuild on, an
/// ordinary build writes both. If they are not where they should be - a build with packaging
/// turned off, or a test run against a stale output folder - the tests SKIP with a message rather
/// than failing, because their absence says nothing about the versions.
/// </para>
/// </remarks>
public class PackageVersionTests
{
    private const string CorePackageId = "CodeBrix.Audio.Core.MitLicenseForever";
    private const string AddOnPackageId = "CodeBrix.Audio.MidiConnect.MitLicenseForever";
    private const string AddOnAssemblyName = "CodeBrix.Audio.MidiConnect";
    private const string AndroidAssemblyName = "CodeBrix.Audio.MidiConnect.Android";

    [Fact]
    public void The_add_on_depends_only_on_the_core_at_exactly_the_version_that_was_built()
    {
        //Arrange
        string addOnVersion = AddOnVersion();
        string coreVersion = VersionOf(typeof(WaveFormat).Assembly);
        string nupkg = FindPackage("CodeBrix.Audio.MidiConnect", AddOnPackageId, addOnVersion);
        Assert.SkipWhen(nupkg == null,
            "No " + AddOnPackageId + "." + addOnVersion + ".nupkg was found; nothing to check.");

        //Act
        XElement nuspec = ReadNuspec(nupkg, AddOnPackageId);
        XNamespace ns = nuspec.Name.Namespace;
        XElement[] groups = nuspec.Descendants(ns + "group").ToArray();

        //Assert
        groups.Should().ContainSingle();
        ((string)groups[0].Attribute("targetFramework")).Should().Be("net10.0");
        groups[0].Elements(ns + "dependency").Should().ContainSingle();
        var dependency = groups[0].Element(ns + "dependency");
        ((string)dependency.Attribute("id")).Should().Be(CorePackageId);
        ((string)dependency.Attribute("version")).Should().Be(coreVersion);
    }

    [Fact]
    public void The_add_on_package_contains_nothing_for_android()
    {
        //Arrange
        string nupkg = FindPackage("CodeBrix.Audio.MidiConnect", AddOnPackageId, AddOnVersion());
        Assert.SkipWhen(nupkg == null, "No " + AddOnPackageId + " package was found; nothing to check.");

        //Act
        string[] entries;
        using (ZipArchive archive = ZipFile.OpenRead(nupkg))
        {
            entries = archive.Entries.Select(e => e.FullName).ToArray();
        }

        //Assert
        // A desktop developer gets this package, so Android belongs in the .Android package only.
        entries.Where(e => e.Contains("android", StringComparison.OrdinalIgnoreCase)).Should().BeEmpty();
        entries.Where(e => e.StartsWith("lib/", StringComparison.Ordinal))
            .All(e => e.StartsWith("lib/net10.0/", StringComparison.Ordinal)).Should().BeTrue();
    }

    [Fact]
    public void The_android_package_depends_only_on_the_add_on_at_the_same_version()
    {
        //Arrange
        string version = AddOnVersion();
        string nupkg = FindPackage(AndroidAssemblyName, MidiDeviceManager.AndroidPackageId, version);
        Assert.SkipWhen(nupkg == null,
            "No " + MidiDeviceManager.AndroidPackageId + "." + version + ".nupkg was found; nothing to check.");

        //Act
        XElement nuspec = ReadNuspec(nupkg, MidiDeviceManager.AndroidPackageId);
        XNamespace ns = nuspec.Name.Namespace;
        XElement[] groups = nuspec.Descendants(ns + "group").ToArray();

        //Assert
        groups.Should().ContainSingle();
        ((string)groups[0].Attribute("targetFramework")).Should().Be("net11.0-android37.1");
        groups[0].Elements(ns + "dependency").Should().ContainSingle();
        var dependency = groups[0].Element(ns + "dependency");
        ((string)dependency.Attribute("id")).Should().Be(AddOnPackageId);
        ((string)dependency.Attribute("version")).Should().Be(version);
    }

    [Fact]
    public void The_android_assembly_has_the_backend_the_device_manager_looks_up_by_name()
    {
        //Arrange
        string version = AddOnVersion();
        string nupkg = FindPackage(AndroidAssemblyName, MidiDeviceManager.AndroidPackageId, version);
        Assert.SkipWhen(nupkg == null,
            "No " + MidiDeviceManager.AndroidPackageId + "." + version + ".nupkg was found; nothing to check.");
        string[] name = MidiDeviceManager.AndroidBackendTypeName.Split(", ");
        int dot = name[0].LastIndexOf('.');

        //Act
        // Read as metadata: an Android assembly cannot be loaded on a desktop.
        var bytes = new MemoryStream();
        using (ZipArchive archive = ZipFile.OpenRead(nupkg))
        using (Stream stream = archive.GetEntry("lib/net11.0-android37.1/" + name[1] + ".dll").Open())
        {
            stream.CopyTo(bytes);
        }
        bytes.Position = 0;
        using var pe = new PEReader(bytes);
        MetadataReader reader = pe.GetMetadataReader();
        TypeDefinition backend = reader.TypeDefinitions.Select(h => reader.GetTypeDefinition(h)).Single(t =>
            reader.GetString(t.Namespace) == name[0][..dot] && reader.GetString(t.Name) == name[0][(dot + 1)..]);
        MethodDefinition[] constructors = backend.GetMethods().Select(h => reader.GetMethodDefinition(h))
            .Where(m => reader.GetString(m.Name) == ".ctor").ToArray();

        //Assert
        reader.GetString(reader.GetAssemblyDefinition().Name).Should().Be(name[1]);
        constructors.Should().ContainSingle();
        constructors[0].GetParameters().Count.Should().Be(0);
        (constructors[0].Attributes & MethodAttributes.MemberAccessMask).Should().Be(MethodAttributes.Public);
    }

    [Fact]
    public void Android_without_its_package_fails_naming_the_package_to_add()
    {
        //Arrange, Act
        var exception = Assert.Throws<PlatformNotSupportedException>(() => MidiDeviceManager.CreateAndroidBackend(null));

        //Assert
        exception.Message.Should().Contain("CodeBrix.Audio.MidiConnect.Android.MitLicenseForever");
    }

    [Fact]
    public void Both_packages_carry_the_same_version()
    {
        //Arrange
        string addOnVersion = AddOnVersion();
        string coreVersion = VersionOf(typeof(WaveFormat).Assembly);
        string addOnPackage = FindPackage("CodeBrix.Audio.MidiConnect", AddOnPackageId, addOnVersion);
        string corePackage = FindPackage("CodeBrix.Audio", CorePackageId, coreVersion);
        Assert.SkipWhen(addOnPackage == null || corePackage == null,
            "One of the two .nupkg files was not found; nothing to check.");

        //Act
        XElement addOnNuspec = ReadNuspec(addOnPackage, AddOnPackageId);
        XElement coreNuspec = ReadNuspec(corePackage, CorePackageId);
        XNamespace ns = addOnNuspec.Name.Namespace;

        //Assert
        addOnNuspec.Element(ns + "version").Value
            .Should().Be(coreNuspec.Element(coreNuspec.Name.Namespace + "version").Value);
    }

    [Fact]
    public void The_two_assemblies_are_stamped_from_the_same_build_version()
    {
        //Arrange, Act
        string addOnVersion = AddOnVersion();
        string coreVersion = VersionOf(typeof(WaveFormat).Assembly);

        //Assert
        // Both read $(BuildVersion) from the repository's Directory.Build.props. They can only
        // differ if a build straddled a UTC minute boundary; a publish pins the value on the
        // command line, which is why MAINTAINER-README says to.
        addOnVersion.Should().Be(coreVersion);
    }

    // Loaded by name rather than through typeof(...), so these tests do not depend on any
    // particular public type of the add-on existing.
    private static string AddOnVersion()
        => VersionOf(Assembly.Load(new AssemblyName(AddOnAssemblyName)));

    private static string VersionOf(Assembly assembly)
        => assembly.GetName().Version.ToString();

    private static XElement ReadNuspec(string nupkgPath, string packageId)
    {
        using (ZipArchive archive = ZipFile.OpenRead(nupkgPath))
        {
            ZipArchiveEntry entry = archive.GetEntry(packageId + ".nuspec");
            using (Stream stream = entry.Open())
            {
                return XDocument.Load(stream).Root.Elements()
                    .First(e => e.Name.LocalName == "metadata");
            }
        }
    }

    private static string FindPackage(string projectFolder, string packageId, string version)
    {
        string root = RepositoryRoot();
        if (root == null) { return null; }

        string configuration = new DirectoryInfo(AppContext.BaseDirectory).Parent.Name;
        string path = Path.Combine(root, "src", projectFolder, "bin", configuration,
            packageId + "." + version + ".nupkg");

        return File.Exists(path) ? path : null;
    }

    private static string RepositoryRoot()
    {
        DirectoryInfo directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory != null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "CodeBrix.Audio.slnx")))
            {
                return directory.FullName;
            }

            directory = directory.Parent;
        }

        return null;
    }
}
