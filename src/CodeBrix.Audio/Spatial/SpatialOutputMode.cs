namespace CodeBrix.Audio.Spatial;

/// <summary>How a <see cref="SpatialScene"/> renders its emitters to its output channels.</summary>
public enum SpatialOutputMode
{
    /// <summary>
    /// Binaural stereo for headphones (the default): every emitter goes through its own renderer of the
    /// scene's head-related model (<see cref="SpatialScene.Hrtf"/>) - the most precise placement.
    /// </summary>
    Headphones = 0,

    /// <summary>
    /// Loudspeakers: every emitter is panned onto <see cref="SpatialSceneOptions.SpeakerLayout"/> (stereo,
    /// quad, 5.1, 7.1, height layouts such as 7.1.4, or a custom layout) by the shared 3D vector-base
    /// amplitude panner, in the listener's frame. The scene outputs the layout's channel count, in the
    /// layout's channel order. LFE channels are silent unless <see cref="SpatialSceneOptions.LfeLevel"/>
    /// sends to them. A location's reverb is decorrelated across the speakers.
    /// </summary>
    Speakers = 1,

    /// <summary>
    /// Binaural stereo through an Ambisonic bus: every emitter is encoded into one sound field of
    /// <see cref="SpatialSceneOptions.AmbisonicOrder"/>, decoded to the ears once per sub-block through a
    /// fixed set of virtual loudspeakers rendered by the scene's head-related model. The head-related cost is
    /// the decoder's whatever the number of emitters - cheap for MANY emitters - at the price of a slightly
    /// blurred image (finite order).
    /// </summary>
    AmbisonicHeadphones = 2,
}
