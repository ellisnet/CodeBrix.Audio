using CodeBrix.Audio.Engine.Components;
using CodeBrix.Audio.Spatial.Hrtf;

namespace CodeBrix.Audio.Spatial.Ambisonics;

/// <summary>How an <see cref="AmbisonicPlayback"/> renders its sound field. Every property has a sensible default.</summary>
public sealed class AmbisonicPlaybackOptions
{
    /// <summary>
    /// Gets or sets the loudspeaker layout to decode to; null (the default) decodes to HEADPHONES through
    /// <see cref="Hrtf"/>.
    /// </summary>
    public SpeakerLayout Speakers { get; set; }

    /// <summary>Gets or sets the head-related model for headphone output; null for <see cref="AnalyticHeadModel.Default"/>.</summary>
    public HrtfModel Hrtf { get; set; }

    /// <summary>Gets or sets the decoder's order weighting (default <see cref="AmbisonicDecoderWeighting.MaxRE"/>).</summary>
    public AmbisonicDecoderWeighting Weighting { get; set; } = AmbisonicDecoderWeighting.MaxRE;

    /// <summary>Gets or sets what the field is fixed to when the listener turns (default <see cref="AmbisonicFieldAnchor.World"/>).</summary>
    public AmbisonicFieldAnchor Anchor { get; set; } = AmbisonicFieldAnchor.World;

    /// <summary>
    /// Gets or sets how many frames are rendered between updates of the listener's orientation (default 32;
    /// 1 to 1024). The rotation is recomputed once per sub-block and glided per sample within it.
    /// </summary>
    public int SubBlockFrames { get; set; } = 32;
}
