using System;
using System.Numerics;
using CodeBrix.Audio.Spatial.Ambisonics;
using CodeBrix.Audio.Wave;
using CodeBrix.Audio.Wave.SampleProviders;
using SpatialAudio.Sounds;

namespace SpatialAudio.Scenes;

/// <summary>An Ambisonic sound field played for headphones while the listener's head turns.</summary>
internal sealed class AmbisonicFileScene : SpatialSceneBase
{
    private AmbisonicPlayback playback;
    private AmbisonicEncoder circling;
    private bool turning = true;
    private bool worldFixed = true;
    private double degreesPerSecond = 30.0;
    private double yaw;
    private double last;
    private int model;

    /// <inheritdoc />
    public override string Id => "ambix-file";

    /// <inheritdoc />
    public override string Title => "Ambisonic file - a sound field that stays put while the head turns";

    /// <inheritdoc />
    public override string Description =>
        "An AmbiX sound field (ACN order, SN3D) played for headphones: the file given with --ambix (4, 9 or 16 " +
        "channels - WAV, FLAC or Ogg Vorbis), or a third-order field made in code: chirps ahead, a rattle on the " +
        "left, an engine behind on the right and footsteps circling overhead. The listener's head turns to the " +
        "left, a full turn every 12 s, and the field is rotated the other way (a full spherical-harmonic " +
        "rotation every 32 samples): listen for the sounds staying where they are in the room. Then the field " +
        "is fixed to the head instead (it turns with the head, so nothing moves), then world-fixed again.";

    /// <inheritdoc />
    public override double OfflineSeconds => 36.0;

    /// <inheritdoc />
    public override ISampleProvider CreateOutput() => playback;

    /// <inheritdoc />
    protected override void OnBegin(double startSeconds)
    {
        last = startSeconds;
        var options = new AmbisonicPlaybackOptions { Hrtf = Context.HrtfModels?[0] };
        if (Context.AmbisonicFile != null)
        {
            playback = AmbisonicPlayback.Open(Context.AmbisonicFile, options);
            Context.Log($"Playing {System.IO.Path.GetFileName(Context.AmbisonicFile)}: order {playback.Order}.");
        }
        else
        {
            int rate = Context.SampleRate;
            var field = new AmbisonicSources(rate, 3);
            // Levels as the same sounds have a few metres away in the other scenes (a field has no distance law).
            var chirps = field.Add(Loop(SoundOr(GeneratedSounds.Chirps()), rate));
            chirps.Direction = new Vector3(0f, 0f, -1f);
            chirps.Gain = 0.3f;
            var rattle = field.Add(Loop(SoundOr(GeneratedSounds.Rattle()), rate));
            rattle.Direction = new Vector3(-1f, 0f, 0f);
            rattle.Gain = 0.22f;
            var engine = field.Add(Loop(SoundOr(GeneratedSounds.Engine()), rate));
            engine.Direction = new Vector3(1f, 0f, 1f);
            engine.Gain = 0.1f;
            circling = field.Add(Loop(SoundOr(GeneratedSounds.FootstepEvery(0.45)), rate));
            circling.Gain = 0.2f;
            playback = new AmbisonicPlayback(field, options);
        }

        AddKey(' ', "stop / start turning", () => (turning = !turning) ? "turning" : "stopped");
        AddKey('w', "world-fixed / head-fixed field", () => (worldFixed = !worldFixed) ? "world-fixed" : "head-fixed");
        AddKey('b', "turn the other way", () => { degreesPerSecond = -degreesPerSecond; return degreesPerSecond > 0 ? "turning left" : "turning right"; });
        AddKey('m', "next head model", () => NextModel(ref model, m => playback.Hrtf = m));
        AddKey(',', "quieter", () => { playback.Gain = Math.Max(0.05f, playback.Gain / 1.41f); return $"gain {playback.Gain:F2}"; });
        AddKey('.', "louder", () => { playback.Gain = Math.Min(4f, playback.Gain * 1.41f); return $"gain {playback.Gain:F2}"; });

        AddStep(0.0, "World-fixed; the head turning left, 30 degrees per second", () => { });
        AddStep(12.0, "The head stops", () => turning = false);
        AddStep(16.0, "Head-fixed: the field turns with the head, so the sounds stay put round the head while it turns", () => { worldFixed = false; turning = true; });
        AddStep(26.0, "World-fixed again, the head turning right twice as fast", () => { worldFixed = true; degreesPerSecond = -60.0; });
    }

    /// <inheritdoc />
    protected override void OnUpdate(double nowSeconds)
    {
        if (turning)
        {
            yaw += degreesPerSecond * (nowSeconds - last);
        }
        last = nowSeconds;
        playback.ListenerOrientation = worldFixed
            ? Quaternion.CreateFromYawPitchRoll((float)(yaw * Math.PI / 180.0), 0f, 0f)
            : Quaternion.Identity;
        if (circling != null)
        {
            // Overhead, one circle every 8 s, tilted up 50 degrees.
            double a = nowSeconds * 2.0 * Math.PI / 8.0;
            circling.Direction = new Vector3((float)(Math.Sin(a) * 0.64), 0.77f, (float)(-Math.Cos(a) * 0.64));
        }
    }

    private static SamplePlayback Loop(SampleBuffer sound, int rate) =>
        new SamplePlayback(sound, rate, new SamplePlaybackOptions { Loop = true });
}
