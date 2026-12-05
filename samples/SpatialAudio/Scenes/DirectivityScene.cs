using System;
using System.Numerics;
using CodeBrix.Audio.Spatial;
using CodeBrix.Audio.Spatial.Models;
using SpatialAudio.Sounds;

namespace SpatialAudio.Scenes;

/// <summary>A source in front of the listener that slowly turns round, with a cone and then a cardioid pattern.</summary>
internal sealed class DirectivityScene : SpatialSceneBase
{
    private static readonly DirectivityModel Cone = new ConeDirectivity(60f, 180f, 0.15f, outerDulling: 0.85f);
    private static readonly DirectivityModel Cardioid = new PolarDirectivity(0.5f, 1.5f);

    private SpatialEmitter emitter;
    private double secondsPerTurn = 8.0;
    private bool spinning = true;
    private double yaw = 180.0;
    private double last;
    private int pattern;

    /// <inheritdoc />
    public override string Id => "directivity";

    /// <inheritdoc />
    public override string Title => "Directivity - a source turning away";

    /// <inheritdoc />
    public override string Description =>
        "A rattle 3 m ahead turns slowly on the spot, one turn every 8 s, starting face-on. First with " +
        "a sound cone (full level within 30 degrees of its axis, then falling to -16 dB and much duller " +
        "behind): listen for it going quiet and dark as it turns its back, the way a voice does. Then a " +
        "cardioid (silent straight behind, smoother). Last, omnidirectional for comparison: no change " +
        "as it turns.";

    /// <inheritdoc />
    public override double OfflineSeconds => 40.0;

    /// <inheritdoc />
    protected override void OnBegin(double startSeconds)
    {
        last = startSeconds;
        emitter = AddLooping(SoundOr(GeneratedSounds.Rattle()), new SpatialEmitterOptions
        {
            Position = new Vector3(0f, 0f, -3f),
            Orientation = Facing(yaw),
            Directivity = Cone,
            Gain = 2.5f,
        });

        AddKey('c', "cone / cardioid / omnidirectional", () => SetPattern((pattern + 1) % 3));
        AddKey(' ', "stop / start turning", () => (spinning = !spinning) ? "turning" : "stopped");
        AddKey('+', "turn faster", () => { secondsPerTurn = Math.Max(1.0, secondsPerTurn / 1.4); return $"{secondsPerTurn:F1} s per turn"; });
        AddKey('-', "turn slower", () => { secondsPerTurn = Math.Min(60.0, secondsPerTurn * 1.4); return $"{secondsPerTurn:F1} s per turn"; });
        AddGainKeys();

        AddStep(0.0, "Cone (60/180 degrees, -16 dB and dulled behind): two turns", () => SetPattern(0));
        AddStep(16.0, "Cardioid (sharpened, power 1.5): two turns", () => SetPattern(1));
        AddStep(32.0, "Omnidirectional: turning makes no difference", () => SetPattern(2));
    }

    /// <inheritdoc />
    protected override void OnUpdate(double nowSeconds)
    {
        if (spinning)
        {
            yaw += 360.0 * (nowSeconds - last) / secondsPerTurn;
            emitter.Orientation = Facing(yaw);
        }
        last = nowSeconds;
    }

    private string SetPattern(int which)
    {
        pattern = which;
        emitter.Directivity = which switch
        {
            0 => Cone,
            1 => Cardioid,
            _ => DirectivityModel.Omnidirectional,
        };
        return which switch
        {
            0 => "Cone",
            1 => "Cardioid",
            _ => "Omnidirectional",
        };
    }

    // Yaw 180 faces +Z, towards the listener at the origin.
    private static Quaternion Facing(double yawDegrees) =>
        Quaternion.CreateFromAxisAngle(Vector3.UnitY, (float)(yawDegrees * Math.PI / 180.0));
}
