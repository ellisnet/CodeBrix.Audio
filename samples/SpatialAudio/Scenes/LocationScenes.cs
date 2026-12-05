using System;
using System.IO;
using CodeBrix.Audio.Engine.Acoustics;
using CodeBrix.Audio.Wave.SampleProviders;

namespace SpatialAudio.Scenes;

/// <summary>What the acoustic-location scenes share: the impulse response for the convolution scenes.</summary>
internal static class LocationScenes
{
    /// <summary>
    /// Where to put the sound in a location: ahead and a little to the left, 2.5 m away in anything
    /// big enough, nearer in a small room (a third of its depth, at least 0.6 m) - a sound 2.5 m away
    /// cannot be inside a closet. In a heard-from-inside location (one with a barrier) the sound is
    /// OUTSIDE the listener's space, so it stays 2.5 m away however small the space is.
    /// </summary>
    /// <param name="location">The location.</param>
    /// <returns>The position, scene coordinates (the listener at the origin).</returns>
    public static System.Numerics.Vector3 PlaceFor(AcousticLocation location)
    {
        float distance = DistanceFor(location);
        return new System.Numerics.Vector3(-0.32f * distance, 0f, -0.95f * distance);
    }

    /// <summary>
    /// The emitter gain that keeps the direct sound as loud as at 2.5 m when <see cref="PlaceFor"/> puts
    /// the sound nearer, so the places compare at the same direct level.
    /// </summary>
    /// <param name="location">The location.</param>
    /// <returns>The gain.</returns>
    public static float GainFor(AcousticLocation location) => DistanceFor(location) / 2.5f;

    private static float DistanceFor(AcousticLocation location) => location.Kind == AcousticLocationKind.None || location.Barrier.HasValue
        ? 2.5f
        : Math.Clamp(location.RoomSize.Z / 3f, 0.6f, 2.5f);

    /// <summary>
    /// Where a location is in a list, found by its name or its file name (case-insensitive, so
    /// "Inside a helmet" and "inside-a-helmet" both work); -1 when it is not there or no name is given.
    /// </summary>
    /// <param name="locations">The list.</param>
    /// <param name="name">The name, or null.</param>
    /// <returns>The index, or -1.</returns>
    public static int IndexOf(System.Collections.Generic.IReadOnlyList<AcousticLocation> locations, string name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return -1;
        }

        for (int i = 0; i < locations.Count; i++)
        {
            if (string.Equals(locations[i].Name, name.Trim(), StringComparison.OrdinalIgnoreCase)
                || string.Equals(LocationRenders.FileName(locations[i]), name.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                return i;
            }
        }

        return -1;
    }

    /// <summary>
    /// The user's impulse response (--ir), with its direct sound trimmed off - the scene renders each
    /// emitter's direct sound itself - or, with none given, a synthetic stereo one made in code (a hall
    /// of about two seconds).
    /// </summary>
    /// <param name="context">The scene's context.</param>
    /// <param name="described">Says where it came from.</param>
    /// <returns>The response.</returns>
    public static AcousticImpulseResponse ImpulseResponse(SceneContext context, out string described)
    {
        if (context.ImpulseResponseFile == null)
        {
            described = "a synthetic impulse response made in code (stereo, about 2 s)";
            return AcousticImpulseResponse.CreateSynthetic(new AcousticBands(2.4f, 2.0f, 1.1f), context.SampleRate, stereo: true, seed: 7, preDelaySeconds: 0.012f);
        }

        var loaded = ImpulseResponseFile.Load(context.ImpulseResponseFile);
        described = $"the impulse response {Path.GetFileName(context.ImpulseResponseFile)} ({loaded.ChannelCount} channel(s), {loaded.DurationSeconds:F1} s)";

        // Its loudest sample is taken to be the direct sound: cut just after it.
        var first = loaded.CopyChannel(0);
        int peak = 0;
        for (int i = 1; i < first.Length; i++)
        {
            if (Math.Abs(first[i]) > Math.Abs(first[peak]))
            {
                peak = i;
            }
        }

        double cut = (peak + loaded.SampleRate / 1000.0) / loaded.SampleRate;
        return cut < loaded.DurationSeconds - 0.05 ? loaded.TrimStart(cut) : loaded;
    }
}
