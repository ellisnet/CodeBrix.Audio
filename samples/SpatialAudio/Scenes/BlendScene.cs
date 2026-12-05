using System;
using CodeBrix.Audio.Spatial;
using CodeBrix.Audio.Spatial.Motion;
using SpatialAudio.Sounds;

namespace SpatialAudio.Scenes;

/// <summary>Spatial blend: an orbiting sound crossfading between fully placed and not placed at all.</summary>
internal sealed class BlendScene : SpatialSceneBase
{
    private SpatialEmitter emitter;
    private int mode;

    /// <inheritdoc />
    public override string Id => "blend";

    /// <inheritdoc />
    public override string Title => "Spatial blend - from placed in space to plain stereo";

    /// <inheritdoc />
    public override string Description =>
        "A rattle circles the head 1 m away (where the distance law leaves its level as it is, so placed and unplaced match in loudness) while its spatial blend sweeps slowly from 1 (fully placed: moving " +
        "round the head) to 0 (unspatialised: centred, in both ears equally, unchanged by distance or " +
        "direction) and back, every 12 s. Listen for the circling fading into a steady centred sound " +
        "and back, with no comb-filter 'phasing' and no jumps. Then it holds at 0, then at 1.";

    /// <inheritdoc />
    public override double OfflineSeconds => 34.0;

    /// <inheritdoc />
    protected override void OnBegin(double startSeconds)
    {
        emitter = AddLooping(SoundOr(GeneratedSounds.Rattle()), new SpatialEmitterOptions
        {
            Motion = OrbitMotion.AroundListener(radius: 1f, secondsPerTurn: 4f),
            Gain = 0.7f,
        });

        AddKey('b', "sweep / hold at 0 / hold at 1", () => SetMode((mode + 1) % 3));
        AddGainKeys();

        AddStep(0.0, "Sweeping: placed -> unspatialised -> placed, every 12 s", () => SetMode(0));
        AddStep(24.0, "Held at 0: unspatialised (centred, still)", () => SetMode(1));
        AddStep(29.0, "Held at 1: fully placed (circling)", () => SetMode(2));
    }

    /// <inheritdoc />
    protected override void OnUpdate(double nowSeconds)
    {
        if (mode == 0)
        {
            emitter.SpatialBlend = (float)(0.5 + 0.5 * Math.Cos(2.0 * Math.PI * nowSeconds / 12.0));
        }
    }

    private string SetMode(int which)
    {
        mode = which;
        if (which == 1)
        {
            emitter.SpatialBlend = 0f;
        }
        else if (which == 2)
        {
            emitter.SpatialBlend = 1f;
        }
        return which switch
        {
            0 => "sweeping",
            1 => "blend 0: unspatialised",
            _ => "blend 1: fully placed",
        };
    }
}
