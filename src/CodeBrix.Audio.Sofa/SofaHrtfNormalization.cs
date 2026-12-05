namespace CodeBrix.Audio.Sofa;

/// <summary>How a <see cref="SofaHrtf"/> sets the overall level (loudness) of a measured set.</summary>
public enum SofaHrtfNormalization
{
    /// <summary>The impulse responses are used at the level stored in the file (only <see cref="SofaHrtfOptions.GainDb"/> applies).</summary>
    None,

    /// <summary>
    /// The default. The set is scaled so that a source STRAIGHT AHEAD is as loud as through the
    /// library's analytic head model straight ahead: the mean of the left and right ears'
    /// loudness gain (<see cref="SofaHrtf.MeasureLoudnessGain"/>, pink noise through a loudness
    /// meter's weighting) equals <see cref="SofaHrtf.ReferenceLoudnessGain"/>. Switching a scene
    /// between the analytic head and measured sets then keeps the loudness of a frontal source.
    /// </summary>
    Frontal,

    /// <summary>
    /// The set is scaled so that the loudness gain averaged over EVERY measurement and both ears
    /// equals <see cref="SofaHrtf.ReferenceLoudnessGain"/>. Each measurement counts once, whatever
    /// the spacing of the grid.
    /// </summary>
    DiffuseField,
}
