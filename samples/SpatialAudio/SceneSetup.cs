using System;
using System.Collections.Generic;
using CodeBrix.Audio.Engine.Components;
using CodeBrix.Audio.Spatial;
using CodeBrix.Audio.Spatial.Hrtf;
using CodeBrix.Audio.Wave;
using CodeBrix.Audio.Wave.SampleProviders;
using SpatialAudio.Scenes;

namespace SpatialAudio;

/// <summary>
/// Builds what a scene runs against and what the host plays or renders - shared by the live player and
/// the offline renderer so the two cannot drift apart.
/// </summary>
internal static class SceneSetup
{
    /// <summary>A scene ready to run.</summary>
    /// <param name="Context">The scene's context.</param>
    /// <param name="Output">What to play or render (any channel count).</param>
    /// <param name="Layout">The loudspeaker layout of a multichannel output, or null for stereo.</param>
    internal sealed record Running(SceneContext Context, ISampleProvider Output, SpeakerLayout Layout);

    /// <summary>Creates the pool and the spatial scene, begins the scene, and works out its output.</summary>
    public static Running Start(Scene scene, SampleOptions options, SampleBuffer userSound, IReadOnlyList<HrtfModel> models,
        bool offline, double lookahead, Action<string> log)
    {
        int rate = options.SampleRate;
        var pool = new SamplePlaybackPool(rate, 2, maxVoices: 512);
        var spatialOptions = scene.SpatialOptions(options.Layout);
        var spatial = new SpatialScene(rate, spatialOptions);
        var context = new SceneContext(pool, spatial, rate, userSound, options.Seed, offline, lookahead, log,
            options.ImpulseResponseFile, models, options.Layout, options.AmbisonicFile, options.LocationName);
        scene.Begin(context, 0.0);

        ISampleProvider output = scene.CreateOutput() ?? new MixedOutput(pool, spatial);
        SpeakerLayout layout = output.WaveFormat.Channels > 2
            ? (ReferenceEquals(output, spatial) ? spatial.SpeakerLayout : null) ?? SpeakerLayout.ForChannelCount(output.WaveFormat.Channels)
            : null;
        if (options.Fold && layout != null)
        {
            // Speakers on headphones: the N channels through virtual speakers at the layout's angles.
            output = new VirtualSurroundSampleProvider(output, new VirtualSurroundOptions { Layout = layout, Hrtf = models[0] });
            layout = null;
            log("Folded down to headphones through virtual speakers (--fold).");
        }
        return new Running(context, output, layout);
    }

    /// <summary>The WAVE channel mask of a standard layout (0 when it has none).</summary>
    public static int ChannelMask(SpeakerLayout layout)
    {
        if (layout == null)
        {
            return 0;
        }
        if (ReferenceEquals(layout, SpeakerLayout.Quad))
        {
            return 0x33;
        }
        if (ReferenceEquals(layout, SpeakerLayout.Surround51))
        {
            return 0x3F;
        }
        if (ReferenceEquals(layout, SpeakerLayout.Surround71))
        {
            return 0x63F;
        }
        if (ReferenceEquals(layout, SpeakerLayout.Surround514))
        {
            return 0x3F | 0x2D000;
        }
        if (ReferenceEquals(layout, SpeakerLayout.Surround714))
        {
            return 0x63F | 0x2D000;
        }
        return 0;
    }

    /// <summary>The format to write a render in: 32-bit float; WAVE_FORMAT_EXTENSIBLE with the channel mask above two channels.</summary>
    public static WaveFormat FileFormat(int rate, int channels, SpeakerLayout layout) => channels <= 2
        ? WaveFormat.CreateIeeeFloatWaveFormat(rate, channels)
        : new WaveFormatExtensible(rate, 32, channels, ChannelMask(layout));
}
