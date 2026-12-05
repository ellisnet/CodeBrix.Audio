using System;
using System.Numerics;
using CodeBrix.Audio.Spatial;
using SpatialAudio.Sounds;

namespace SpatialAudio.Scenes;

/// <summary>Three sounds fixed in the room while the listener's head turns.</summary>
internal sealed class HeadTurnScene : SpatialSceneBase
{
    private double degreesPerSecond = 30.0;
    private bool turning = true;
    private double yaw;
    private double last;

    /// <inheritdoc />
    public override string Id => "headturn";

    /// <inheritdoc />
    public override string Title => "Head turn - sounds fixed in the room";

    /// <inheritdoc />
    public override string Description =>
        "Three sounds stand still in the room: chirps 3 m ahead, a rattle 3 m to the left and a quiet " +
        "engine behind on the right. The listener's head turns to the left, a full turn every 12 s, the " +
        "way a headset wearer looks round. Listen for the room staying put: the sounds sweep round the " +
        "head the other way, smoothly, with no clicks or jumps as the head moves. Then the head stops, " +
        "and turns back to the right twice as fast.";

    /// <inheritdoc />
    public override double OfflineSeconds => 40.0;

    /// <inheritdoc />
    protected override void OnBegin(double startSeconds)
    {
        last = startSeconds;
        AddLooping(SoundOr(GeneratedSounds.Chirps()), new SpatialEmitterOptions { Position = new Vector3(0f, 0f, -3f) });
        AddLooping(SoundOr(GeneratedSounds.Rattle()), new SpatialEmitterOptions { Position = new Vector3(-3f, 0f, 0f), Gain = 0.7f });
        AddLooping(SoundOr(GeneratedSounds.Engine()), new SpatialEmitterOptions { Position = new Vector3(2f, 0f, 2f), Gain = 0.35f });

        AddKey(' ', "stop / start turning", () => (turning = !turning) ? "turning" : "stopped");
        AddKey('b', "turn the other way", () => { degreesPerSecond = -degreesPerSecond; return degreesPerSecond > 0 ? "turning left" : "turning right"; });
        AddKey('+', "turn faster", () => { degreesPerSecond *= 1.5; return $"{Math.Abs(degreesPerSecond):F0} degrees per second"; });
        AddKey('-', "turn slower", () => { degreesPerSecond /= 1.5; return $"{Math.Abs(degreesPerSecond):F0} degrees per second"; });
        AddGainKeys();

        AddStep(0.0, "Turning left, 30 degrees per second (12 s per turn)", () => { });
        AddStep(24.0, "Stopped", () => turning = false);
        AddStep(28.0, "Turning right, 60 degrees per second", () => { turning = true; degreesPerSecond = -60.0; });
    }

    /// <inheritdoc />
    protected override void OnUpdate(double nowSeconds)
    {
        if (turning)
        {
            yaw += degreesPerSecond * (nowSeconds - last);
            Space.Listener.SetYawPitch((float)(yaw % 360.0));
        }
        last = nowSeconds;
    }
}
