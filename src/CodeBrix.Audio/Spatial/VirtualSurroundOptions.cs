using CodeBrix.Audio.Engine.Components;
using CodeBrix.Audio.Spatial.Hrtf;

namespace CodeBrix.Audio.Spatial;

/// <summary>How a <see cref="VirtualSurroundSampleProvider"/> renders a surround bed. Every property has a sensible default.</summary>
public sealed class VirtualSurroundOptions
{
    /// <summary>
    /// Gets or sets the bed's speaker layout, in its channel order; null (the default) picks the standard
    /// layout for the source's channel count (<see cref="SpeakerLayout.ForChannelCount"/>: 2 stereo, 4 quad,
    /// 6 5.1, 8 7.1, 10 5.1.4, 12 7.1.4). Give it explicitly for any other layout (5.1.2, a custom one).
    /// </summary>
    public SpeakerLayout Layout { get; set; }

    /// <summary>Gets or sets the head-related model; null for <see cref="AnalyticHeadModel.Default"/>.</summary>
    public HrtfModel Hrtf { get; set; }

    /// <summary>
    /// Gets or sets the linear gain with which the LFE channel(s) reach EACH ear, unplaced (default 0.7071,
    /// -3 dB per ear; 0 drops the LFE). Several LFE channels are summed first.
    /// </summary>
    public float LfeGain { get; set; } = 0.70710677f;

    /// <summary>Gets or sets the distance of the virtual speakers from the centre of the head, metres (default 2).</summary>
    public float SpeakerDistance { get; set; } = 2f;

    /// <summary>
    /// Gets or sets how many frames are rendered between updates of the listener's orientation (default 32;
    /// 1 to 1024).
    /// </summary>
    public int SubBlockFrames { get; set; } = 32;
}
