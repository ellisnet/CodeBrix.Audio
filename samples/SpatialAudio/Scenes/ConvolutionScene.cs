using System.Numerics;
using CodeBrix.Audio.Engine.Acoustics;
using CodeBrix.Audio.Spatial;
using SpatialAudio.Sounds;

namespace SpatialAudio.Scenes;

/// <summary>Convolution with an impulse response: the user's (--ir), or a synthetic one made in code.</summary>
internal sealed class ConvolutionScene : SpatialSceneBase
{
    private AcousticLocation convolution;
    private bool on;

    /// <inheritdoc />
    public override string Id => "convolution";

    /// <inheritdoc />
    public override string Title => "Convolution - a place from an impulse response";

    /// <inheritdoc />
    public override string Description =>
        "The phrase 2.5 m ahead, first dry, then in a location made from an impulse response by " +
        "convolution (give one with --ir <file>; without it a synthetic stereo response made in code is " +
        "used, so the scene works with no files at all). The response is prepared on the thread that " +
        "sets the location, never on the audio thread; the switch crossfades. Its direct sound is trimmed " +
        "off, since the scene renders the direct sound itself.";

    /// <inheritdoc />
    public override double OfflineSeconds => 18.0;

    /// <inheritdoc />
    protected override void OnBegin(double startSeconds)
    {
        Space.MasterGain = LocationRenders.MasterGain;
        var ir = LocationScenes.ImpulseResponse(Context, out var described);
        Context.Log($"Using {described}.");
        convolution = AcousticLocation.FromImpulseResponse("Convolution (SpatialAudio sample)", ir).WithWetLevel(0.7f);
        AddLooping(SoundOr(GeneratedSounds.Phrase(6.0)), new SpatialEmitterOptions { Position = new Vector3(-0.4f, 0f, -2.5f) });

        AddKey('c', "convolution on / off", () => Set(!on));
        AddGainKeys();

        AddStep(0.0, "Dry", () => Set(false));
        AddStep(6.0, "Convolution with the impulse response", () => Set(true));
        AddStep(14.0, "Dry again (the tail rings out)", () => Set(false));
    }

    private string Set(bool value)
    {
        on = value;
        Space.Location = on ? convolution : AcousticLocation.None;
        return on ? "convolution on" : "dry";
    }
}
