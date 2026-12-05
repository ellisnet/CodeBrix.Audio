using System;
using System.Numerics;
using CodeBrix.Audio.Spatial;
using CodeBrix.Audio.Spatial.Motion;
using SpatialAudio.Sounds;

namespace SpatialAudio.Scenes;

/// <summary>Chirps coming in along a straight line from far away, to an arm's length, and back out.</summary>
internal sealed class ApproachScene : SpatialSceneBase
{
    private static readonly Vector3 Direction = Vector3.Normalize(new Vector3(0.45f, 0f, -1f));

    private SpatialEmitter emitter;
    private float speed = 5f;
    private float far = 30f;

    /// <inheritdoc />
    public override string Id => "approach";

    /// <inheritdoc />
    public override string Title => "Approach and recede along a line";

    /// <inheritdoc />
    public override string Description =>
        "Bird-like chirps travel in a straight line from 30 m away (ahead and a little to the right) " +
        "to 1 m from the listener and back out, again and again, on a built-in linear motion. Listen " +
        "for the level and brightness growing smoothly as they come in (the default distance law and " +
        "air absorption) and the near-field closeness at 1 m. The second half adds Doppler at twice " +
        "the speed: higher pitch coming in, lower going out.";

    /// <inheritdoc />
    public override double OfflineSeconds => 35.0;

    /// <inheritdoc />
    protected override void OnBegin(double startSeconds)
    {
        emitter = AddLooping(SoundOr(GeneratedSounds.Chirps()), new SpatialEmitterOptions { Motion = Build() });

        AddKey('+', "faster", () => Restart(() => speed = Math.Min(80f, speed * 1.5f), $"{speed:F1} m/s"));
        AddKey('-', "slower", () => Restart(() => speed = Math.Max(0.5f, speed / 1.5f), $"{speed:F1} m/s"));
        AddKey(']', "start further away", () => Restart(() => far = Math.Min(75f, far * 1.4f), $"from {far:F0} m"));
        AddKey('[', "start nearer", () => Restart(() => far = Math.Max(3f, far / 1.4f), $"from {far:F0} m"));
        AddKey('d', "Doppler on/off", () => SetDoppler(!emitter.DopplerEnabled, emitter));
        AddGainKeys();

        // Each round trip is 2 x 29 m: 11.6 s at 5 m/s, 5.8 s at 10 m/s; changes land at the far end.
        AddStep(0.0, "5 m/s, no Doppler: in from 30 m to 1 m, then back out", () => { });
        AddStep(11.6, "10 m/s with Doppler: higher pitch coming in, lower going out", () =>
        {
            SetDoppler(true, emitter);
            Restart(() => speed = 10f, "");
        });
    }

    private string Restart(Action change, string said)
    {
        change();
        emitter.Motion = Build();
        return said + " (starting again from the far end)";
    }

    private LinearMotion Build() =>
        new LinearMotion(Direction * far, -Direction, speed, far - 1f, LinearMotionEnd.Bounce) { RelativeToListener = true };
}
