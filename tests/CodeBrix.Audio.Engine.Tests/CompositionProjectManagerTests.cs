using System.IO;
using System.Linq;
using System.Threading.Tasks;
using CodeBrix.Audio.Engine.Backends.MiniAudio;
using CodeBrix.Audio.Engine.Editing;
using CodeBrix.Audio.Engine.Editing.Persistence;
using CodeBrix.Audio.Engine.Modifiers;
using SilverAssertions;
using Xunit;

namespace CodeBrix.Audio.Engine.Tests;

/// <summary>
/// Effect parameters saved in a composition project come back when it is loaded.
/// </summary>
/// <remarks>
/// They used not to: parameters are written under their property names as declared (PascalCase), and
/// the loader looked them up only in camelCase, so every effect came back at its defaults with no
/// warning. The loader now reads the name as written, and still accepts camelCase.
/// </remarks>
public class CompositionProjectManagerTests
{
    [Fact]
    public async Task saved_effect_parameters_are_restored_on_load()
    {
        //Arrange
        var format = AlgorithmicReverbModifierFrozenCopyTests.Format(48000, 2);
        using var engine = new MiniAudioEngine();
        var directory = NewDirectory();
        var path = Path.Combine(directory, "project.json");

        try
        {
            var composition = new Composition(engine, format, "parameters");
            composition.Modifiers.Add(new AlgorithmicReverbModifier(format)
            {
                Wet = 0.25f, RoomSize = 0.75f, Damp = 0.125f, Width = 0.5f, PreDelay = 30f, Mix = 0.875f,
                Name = "Hall", Enabled = false,
            });
            await CompositionProjectManager.SaveProjectAsync(engine, composition, path);

            //Act
            var (loaded, _) = await CompositionProjectManager.LoadProjectAsync(engine, format, path);
            var reverb = loaded.Modifiers.OfType<AlgorithmicReverbModifier>().Single();

            //Assert
            reverb.Wet.Should().Be(0.25f);
            reverb.RoomSize.Should().Be(0.75f);
            reverb.Damp.Should().Be(0.125f);
            reverb.Width.Should().Be(0.5f);
            reverb.PreDelay.Should().Be(30f);
            reverb.Mix.Should().Be(0.875f);
            reverb.Name.Should().Be("Hall");
            reverb.Enabled.Should().BeFalse();
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task camel_case_parameter_names_are_still_accepted()
    {
        //Arrange
        var format = AlgorithmicReverbModifierFrozenCopyTests.Format(48000, 2);
        using var engine = new MiniAudioEngine();
        var directory = NewDirectory();
        var path = Path.Combine(directory, "project.json");

        try
        {
            var composition = new Composition(engine, format, "camel");
            composition.Modifiers.Add(new AlgorithmicReverbModifier(format) { RoomSize = 0.625f });
            await CompositionProjectManager.SaveProjectAsync(engine, composition, path);
            var json = await File.ReadAllTextAsync(path, TestContext.Current.CancellationToken);
            await File.WriteAllTextAsync(path, json.Replace("\"RoomSize\"", "\"roomSize\""), TestContext.Current.CancellationToken);

            //Act
            var (loaded, _) = await CompositionProjectManager.LoadProjectAsync(engine, format, path);

            //Assert
            loaded.Modifiers.OfType<AlgorithmicReverbModifier>().Single().RoomSize.Should().Be(0.625f);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task an_effect_parameter_that_is_a_list_is_saved_and_restored()
    {
        //Arrange - a JsonValue cannot hold an array, so this used to be dropped on save with a warning.
        var format = AlgorithmicReverbModifierFrozenCopyTests.Format(48000, 2);
        using var engine = new MiniAudioEngine();
        var directory = NewDirectory();
        var path = Path.Combine(directory, "project.json");

        try
        {
            var composition = new Composition(engine, format, "equalizer");
            var equalizer = new ParametricEqualizer(format);
            equalizer.AddBand(new EqualizerBand(CodeBrix.Audio.Engine.Enums.FilterType.Peaking, 1000f, 6f, 1.4f));
            equalizer.AddBand(new EqualizerBand(CodeBrix.Audio.Engine.Enums.FilterType.LowShelf, 120f, -3f, 0.7f));
            composition.Modifiers.Add(equalizer);
            await CompositionProjectManager.SaveProjectAsync(engine, composition, path);

            //Act
            var json = await File.ReadAllTextAsync(path, TestContext.Current.CancellationToken);
            var (loaded, _) = await CompositionProjectManager.LoadProjectAsync(engine, format, path);
            var restored = loaded.Modifiers.OfType<ParametricEqualizer>().Single();

            //Assert
            json.Should().Contain("\"Bands\"");
            restored.Bands.Should().HaveCount(2);
            restored.Bands[0].Frequency.Should().Be(1000f);
            restored.Bands[0].GainDb.Should().Be(6f);
            restored.Bands[1].Type.Should().Be(CodeBrix.Audio.Engine.Enums.FilterType.LowShelf);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    private static string NewDirectory()
    {
        var directory = Path.Combine(Path.GetTempPath(), "codebrix-project-" + Path.GetRandomFileName());
        Directory.CreateDirectory(directory);
        return directory;
    }
}
