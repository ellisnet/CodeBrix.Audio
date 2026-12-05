using System;
using System.Numerics;
using CodeBrix.Audio.Spatial;
using CodeBrix.Audio.Spatial.Motion;
using SpatialAudio.Sounds;

namespace SpatialAudio.Scenes;

/// <summary>A rattle circling the listener's head on a built-in orbit motion.</summary>
internal sealed class OrbitScene : SpatialSceneBase
{
    private SpatialEmitter emitter;
    private double secondsPerTurn = 6.0;
    private float radius = 2f;
    private bool clockwise = true;
    private bool overhead;
    private double angleAtChange;
    private double changedAt;
    private double now;

    /// <inheritdoc />
    public override string Id => "orbit";

    /// <inheritdoc />
    public override string Title => "Orbit - a sound circling the head";

    /// <inheritdoc />
    public override string Description =>
        "A rattle of short noise bursts circles the listener on a built-in orbit motion, evaluated on " +
        "the audio clock: ahead, right, behind, left. Listen for a steady circle with no jumps, the " +
        "sound clearly behind (duller) when it is behind, and clearly outside the head. Then it goes " +
        "faster, further away (quieter and slightly duller with distance), and finally over the head " +
        "(ahead, above, behind, below).";

    /// <inheritdoc />
    public override double OfflineSeconds => 32.0;

    /// <inheritdoc />
    protected override void OnBegin(double startSeconds)
    {
        changedAt = startSeconds;
        emitter = AddLooping(SoundOr(GeneratedSounds.Rattle()), new SpatialEmitterOptions { Motion = Build() });

        AddKey('+', "faster", () => Change(() => secondsPerTurn = Math.Max(1.0, secondsPerTurn / 1.4), $"{secondsPerTurn:F1} s per turn"));
        AddKey('-', "slower", () => Change(() => secondsPerTurn = Math.Min(40.0, secondsPerTurn * 1.4), $"{secondsPerTurn:F1} s per turn"));
        AddKey(']', "further away", () => Change(() => radius = Math.Min(60f, radius * 1.5f), $"radius {radius:F1} m"));
        AddKey('[', "nearer", () => Change(() => radius = Math.Max(0.3f, radius / 1.5f), $"radius {radius:F1} m"));
        AddKey('r', "reverse direction", () => Change(() => clockwise = !clockwise, clockwise ? "clockwise" : "counter-clockwise"));
        AddKey('u', "horizontal / over the head", () => Change(() => overhead = !overhead, overhead ? "over the head" : "horizontal"));
        AddKey('d', "Doppler on/off", () => SetDoppler(!emitter.DopplerEnabled, emitter));
        AddGainKeys();

        AddStep(0.0, "Clockwise, 2 m away, 6 s per turn: ahead, right, behind, left", () => { });
        AddStep(12.0, "Faster: 3 s per turn", () => Change(() => secondsPerTurn = 3.0, ""));
        AddStep(18.0, "Further: 6 m away, 4 s per turn - quieter, a little duller", () => Change(() => { radius = 6f; secondsPerTurn = 4.0; }, ""));
        AddStep(24.0, "Over the head, 2 m: ahead, above, behind, below", () => Change(() => { radius = 2f; overhead = true; secondsPerTurn = 4.0; }, ""));
    }

    /// <inheritdoc />
    protected override void OnUpdate(double nowSeconds) => now = nowSeconds;

    // Changes a setting and restarts the motion from the angle the sound has reached, so it carries on from where it is.
    private string Change(Action change, string said)
    {
        angleAtChange = CurrentAngle();
        changedAt = now;
        change();
        emitter.Motion = Build();
        return said;
    }

    private double CurrentAngle() => angleAtChange + 360.0 * (now - changedAt) / secondsPerTurn;

    private OrbitMotion Build() => new OrbitMotion(Vector3.Zero, radius, (float)(360.0 / secondsPerTurn),
        clockwise ? OrbitDirection.Clockwise : OrbitDirection.CounterClockwise, (float)(angleAtChange % 360.0),
        overhead ? -Vector3.UnitX : Vector3.UnitY) { RelativeToListener = true };
}
