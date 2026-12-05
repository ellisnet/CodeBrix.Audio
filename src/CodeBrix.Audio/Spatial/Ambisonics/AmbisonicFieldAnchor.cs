namespace CodeBrix.Audio.Spatial.Ambisonics;

/// <summary>What an Ambisonic sound field is fixed to when the listener's head turns.</summary>
public enum AmbisonicFieldAnchor
{
    /// <summary>
    /// The field stays put in the world (the default): turning the head turns the field the other way, as
    /// with any real sound - what a 360-degree video or a virtual-reality soundtrack wants.
    /// </summary>
    World = 0,

    /// <summary>The field turns with the head (no head tracking): "front" is always where the face points.</summary>
    Head = 1,
}
