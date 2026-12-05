using System;
using System.Numerics;
using CodeBrix.Audio.Spatial;
using CodeBrix.Audio.Spatial.Motion;
using SpatialAudio.Sounds;

namespace SpatialAudio.Scenes;

/// <summary>An engine flying past from left to right, with Doppler on and then off.</summary>
internal sealed class FlybyScene : SpatialSceneBase
{
    private const float HalfPath = 80f; // the default distance law is silent from 80 m, so the loop's jump back is never heard

    private SpatialEmitter emitter;
    private float speed = 40f;
    private float passDistance = 5f;

    /// <inheritdoc />
    public override string Id => "flyby";

    /// <inheritdoc />
    public override string Title => "Fly-by - Doppler on, then off";

    /// <inheritdoc />
    public override string Description =>
        "An engine passes from far left to far right, 5 m in front of the listener, at 40 m/s (a pass " +
        "every 4 s). With Doppler on (first half) its pitch is high as it approaches and drops as it " +
        "passes - the classic 'neeeyowm' - and it is heard slightly late, as sound takes time to " +
        "travel. With Doppler off (second half) the pitch stays steady and only the level and " +
        "direction change. The pitch should glide, never step or warble.";

    /// <inheritdoc />
    public override double OfflineSeconds => 32.0;

    /// <inheritdoc />
    protected override void OnBegin(double startSeconds)
    {
        emitter = AddLooping(SoundOr(GeneratedSounds.Engine()), new SpatialEmitterOptions { Motion = Build(), DopplerEnabled = true, Gain = 3f });

        AddKey('d', "Doppler on/off", () => SetDoppler(!emitter.DopplerEnabled, emitter));
        AddKey('+', "faster", () => Restart(() => speed = Math.Min(150f, speed * 1.3f), $"{speed:F0} m/s"));
        AddKey('-', "slower", () => Restart(() => speed = Math.Max(5f, speed / 1.3f), $"{speed:F0} m/s"));
        AddKey(']', "pass further away", () => Restart(() => passDistance = Math.Min(40f, passDistance * 1.5f), $"passing {passDistance:F1} m away"));
        AddKey('[', "pass nearer", () => Restart(() => passDistance = Math.Max(1f, passDistance / 1.5f), $"passing {passDistance:F1} m away"));
        AddGainKeys();

        AddStep(0.0, "Doppler ON: four passes, 40 m/s, 5 m in front", () => { });
        AddStep(16.0, "Doppler OFF: the same four passes, steady pitch", () => SetDoppler(false, emitter));
    }

    private string Restart(Action change, string said)
    {
        change();
        emitter.Motion = Build();
        return said + " (from the far left)";
    }

    private LinearMotion Build() => new LinearMotion(new Vector3(-HalfPath, 0f, -passDistance), Vector3.UnitX, speed,
        2f * HalfPath, LinearMotionEnd.Loop) { RelativeToListener = true };
}
