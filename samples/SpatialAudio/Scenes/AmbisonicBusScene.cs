using System;
using System.Collections.Generic;
using System.Numerics;
using CodeBrix.Audio.Engine.Components;
using CodeBrix.Audio.Spatial;
using CodeBrix.Audio.Spatial.Motion;
using SpatialAudio.Sounds;

namespace SpatialAudio.Scenes;

/// <summary>Many emitters rendered through one Ambisonic bus (encode each, decode once).</summary>
internal sealed class AmbisonicBusScene : SpatialSceneBase
{
    private readonly List<SpatialEmitter> swarm = new List<SpatialEmitter>();
    private int model;

    /// <inheritdoc />
    public override string Id => "ambix-scene";

    /// <inheritdoc />
    public override string Title => "Ambisonic-encoded scene - many sounds through one third-order bus";

    /// <inheritdoc />
    public override string Description =>
        "The scene's Ambisonic headphone mode: every emitter is encoded into one third-order sound field and " +
        "the field is decoded to the ears once, through 32 virtual speakers - so the head-model cost does not " +
        "grow with the number of sounds. A swarm of chirps and rattles circles at different heights, " +
        "distances and speeds: 8 of them, then 24, then 48. Listen for a wide, enveloping swarm with each " +
        "sound still placed (a little softer-edged than the direct per-emitter rendering), and no change in " +
        "smoothness as the swarm grows.";

    /// <inheritdoc />
    public override double OfflineSeconds => 24.0;

    /// <inheritdoc />
    public override SpatialSceneOptions SpatialOptions(SpeakerLayout layout) =>
        new SpatialSceneOptions { OutputMode = SpatialOutputMode.AmbisonicHeadphones, AmbisonicOrder = 3 };

    /// <inheritdoc />
    protected override void OnBegin(double startSeconds)
    {
        Space.MasterGain = 0.35f; // -9 dB: up to 48 sounds add up
        Grow(8);
        AddKey('+', "eight more sounds", () => Grow(8));
        AddKey('-', "eight fewer sounds", () => Shrink(8));
        AddKey('m', "next head model", () => NextModel(ref model, m => Space.Hrtf = m));
        AddGainKeys();

        AddStep(0.0, "8 sounds circling at different heights, distances and speeds", () => { });
        AddStep(8.0, "24 sounds", () => Grow(16));
        AddStep(16.0, "48 sounds", () => Grow(24));
    }

    private string Grow(int count)
    {
        var chirps = SoundOr(GeneratedSounds.Chirps());
        var rattle = SoundOr(GeneratedSounds.Rattle());
        for (int i = 0; i < count; i++)
        {
            int n = swarm.Count;
            float radius = 1.5f + (n * 37 % 50) / 10f;
            float height = ((n * 13) % 7 - 3) * 0.6f;
            float seconds = 4f + (n * 29 % 9);
            var direction = n % 2 == 0 ? OrbitDirection.Clockwise : OrbitDirection.CounterClockwise;
            swarm.Add(AddLooping(n % 3 == 0 ? rattle : chirps, new SpatialEmitterOptions
            {
                Motion = new OrbitMotion(new Vector3(0f, height, 0f), radius, 360f / seconds, direction, n * 47f % 360f) { RelativeToListener = true },
                Gain = 0.9f / MathF.Sqrt(1f + n / 8f),
            }));
        }
        return $"{swarm.Count} sounds";
    }

    private string Shrink(int count)
    {
        for (int i = 0; i < count && swarm.Count > 0; i++)
        {
            swarm[^1].Remove(0.05);
            swarm.RemoveAt(swarm.Count - 1);
        }
        return $"{swarm.Count} sounds";
    }
}
