using System.Numerics;
using CodeBrix.Audio.Engine.Acoustics;
using CodeBrix.Audio.Spatial;
using SpatialAudio.Sounds;

namespace SpatialAudio.Scenes;

/// <summary>Hybrid reverb: the impulse response's early part, the parametric tail after it - against plain convolution.</summary>
internal sealed class HybridScene : SpatialSceneBase
{
    private AcousticLocation[] modes;
    private string[] names;
    private int mode;

    /// <inheritdoc />
    public override string Id => "hybrid";

    /// <inheritdoc />
    public override string Title => "Hybrid - convolution early, parametric tail late";

    /// <inheritdoc />
    public override string Description =>
        "The phrase 2.5 m ahead in three versions of one place, six seconds each: plain convolution with " +
        "the whole impulse response; HYBRID - the response for its first 80 ms, then the parametric tank, " +
        "with decay times measured from the response itself, crossfaded over 50 ms; and the parametric " +
        "tank alone with those decay times. The first two should sound almost the same (the hybrid costs " +
        "far less for a long response); listen for no dip or bump where the tail takes over. Give your own " +
        "response with --ir <file>.";

    /// <inheritdoc />
    public override double OfflineSeconds => 20.0;

    /// <inheritdoc />
    protected override void OnBegin(double startSeconds)
    {
        Space.MasterGain = LocationRenders.MasterGain;
        var ir = LocationScenes.ImpulseResponse(Context, out var described);
        Context.Log($"Using {described}.");
        var whole = AcousticLocation.FromImpulseResponse("Convolution (SpatialAudio sample)", ir).WithWetLevel(0.7f);
        var hybrid = AcousticLocation.FromImpulseResponse("Hybrid (SpatialAudio sample)", ir, 0.08f).WithWetLevel(0.7f);
        // The tank (almost) alone: a hybrid that hands over after only 10 ms.
        var parametric = AcousticLocation.FromImpulseResponse("Parametric (SpatialAudio sample)", ir, 0.01f).WithWetLevel(0.7f);
        modes = [whole, hybrid, parametric];
        names = ["plain convolution", "hybrid (80 ms of the response, then the tank)", "the parametric tank (almost) alone: it takes over after 10 ms"];

        AddLooping(SoundOr(GeneratedSounds.Phrase(6.0)), new SpatialEmitterOptions { Position = new Vector3(0.4f, 0f, -2.5f) });
        Space.Location = modes[0];

        AddKey('m', "convolution / hybrid / parametric", () => Set((mode + 1) % modes.Length));
        AddGainKeys();

        AddStep(0.0, names[0], () => Set(0));
        AddStep(6.0, names[1], () => Set(1));
        AddStep(12.0, names[2], () => Set(2));
    }

    private string Set(int index)
    {
        mode = index;
        Space.Location = modes[index];
        return names[index];
    }
}
