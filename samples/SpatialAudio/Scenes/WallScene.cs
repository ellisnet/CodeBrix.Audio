using System;
using System.Numerics;
using CodeBrix.Audio.Spatial;
using CodeBrix.Audio.Spatial.Motion;
using SpatialAudio.Sounds;

namespace SpatialAudio.Scenes;

/// <summary>Occlusion and transmission: a wall between the listener and a sound, toggled; then a sound moving behind the edge of a wall.</summary>
internal sealed class WallScene : SpatialSceneBase
{
    private static readonly ThreeBandGains Wall = new ThreeBandGains(0.4f, 0.1f, 0.02f);
    private static readonly ThreeBandGains Curtain = new ThreeBandGains(0.9f, 0.6f, 0.3f);
    private static readonly LinearMotion Behind = new LinearMotion(new Vector3(-6f, 0f, -6f), Vector3.UnitX, 2f, 12f, LinearMotionEnd.Bounce);

    private SpatialEmitter fixedSound;
    private SpatialEmitter movingSound;
    private bool volumetric;
    private double movingSince;
    private int transmission;

    /// <inheritdoc />
    public override string Id => "wall";

    /// <inheritdoc />
    public override string Title => "Occlusion - a wall toggled, then a sound behind a wall's edge";

    /// <inheritdoc />
    public override string Description =>
        "A rattle 4 m ahead and a little right, with a 'wall' put between it and the listener and taken " +
        "away again: fully blocked through a wall (only muffled lows get through), half blocked, behind " +
        "a curtain (dulled but clear), and a solid wall that blocks everything. Every change glides over " +
        "about a tenth of a second. Then a second sound walks left and right behind a wall that covers " +
        "only the left half; the occlusion is estimated from 32 rays to the sound treated as a 0.5 m " +
        "sphere, so it fades smoothly as the sound slips behind the edge.";

    /// <inheritdoc />
    public override double OfflineSeconds => 44.0;

    /// <inheritdoc />
    protected override void OnBegin(double startSeconds)
    {
        fixedSound = AddLooping(SoundOr(GeneratedSounds.Rattle()), new SpatialEmitterOptions
        {
            Position = new Vector3(1f, 0f, -4f),
            Transmission = Wall,
            Gain = 2.5f,
        });

        AddKey('w', "wall on / off", () => SetOcclusion(fixedSound.Occlusion > 0f ? 0f : 1f));
        AddKey('o', "half blocked", () => SetOcclusion(0.5f));
        AddKey('t', "what the wall lets through: wall / curtain / nothing", CycleTransmission);
        AddKey('v', "sound behind the edge of a wall (volumetric occlusion) on / off", ToggleVolumetric);
        AddGainKeys();

        AddStep(0.0, "Clear", () => SetOcclusion(0f));
        AddStep(4.0, "Wall: fully blocked, lows get through", () => SetOcclusion(1f));
        AddStep(8.0, "Clear", () => SetOcclusion(0f));
        AddStep(12.0, "Half blocked", () => SetOcclusion(0.5f));
        AddStep(16.0, "Curtain: fully blocked, but a curtain lets most through", () => { SetTransmission(1); SetOcclusion(1f); });
        AddStep(20.0, "Solid: fully blocked, nothing gets through (silence)", () => SetTransmission(2));
        AddStep(24.0, "Clear", () => { SetOcclusion(0f); SetTransmission(0); });
        AddStep(26.0, "A sound walks behind a wall covering the left half: muffled on the left, clear on the right", () => ToggleVolumetric());
    }

    /// <inheritdoc />
    protected override void OnUpdate(double nowSeconds)
    {
        if (!volumetric || movingSound == null)
        {
            return;
        }
        // The emitter's motion is the app's own object, so it can ask where the sound is now.
        Vector3 where = Behind.Evaluate(nowSeconds - movingSince).Position;
        movingSound.Occlusion = VolumetricOcclusion.Estimate(Space.Listener.Position, where, 0.5f, 32, BlockedByHalfWall);
    }

    // A wall in the plane z = -3 covering everything left of x = 0.
    private static bool BlockedByHalfWall(Vector3 from, Vector3 to)
    {
        if ((from.Z + 3f) * (to.Z + 3f) > 0f)
        {
            return false;
        }
        float t = (-3f - from.Z) / (to.Z - from.Z);
        return from.X + (to.X - from.X) * t < 0f;
    }

    private string SetOcclusion(float value)
    {
        fixedSound.Occlusion = value;
        return $"occlusion {value:F1}";
    }

    private string CycleTransmission() => SetTransmission((transmission + 1) % 3);

    private string SetTransmission(int which)
    {
        transmission = which;
        fixedSound.Transmission = which switch
        {
            0 => Wall,
            1 => Curtain,
            _ => ThreeBandGains.Zero,
        };
        return which switch
        {
            0 => "transmission: wall (lows get through)",
            1 => "transmission: curtain (most gets through)",
            _ => "transmission: nothing",
        };
    }

    private string ToggleVolumetric()
    {
        volumetric = !volumetric;
        if (volumetric)
        {
            fixedSound.IsPaused = true;
            movingSince = Space.TimeSeconds;
            movingSound = AddLooping(SoundOr(GeneratedSounds.Chirps()), new SpatialEmitterOptions { Motion = Behind, Transmission = Wall, Gain = 3f });
            return "a sound behind the edge of a wall";
        }
        movingSound?.Remove(0.05);
        movingSound = null;
        fixedSound.IsPaused = false;
        return "back to the toggled wall";
    }
}
