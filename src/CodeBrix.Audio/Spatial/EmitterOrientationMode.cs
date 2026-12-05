namespace CodeBrix.Audio.Spatial;

/// <summary>Which way an emitter faces - what its directivity is measured from.</summary>
public enum EmitterOrientationMode
{
    /// <summary>The way its <see cref="SpatialEmitter.Orientation"/> turns -Z (the default).</summary>
    Fixed = 0,

    /// <summary>
    /// The way it is moving (its motion's velocity, its given velocity, or the velocity measured
    /// from its position changes). While it stands still it keeps facing the way it last moved.
    /// </summary>
    FaceDirectionOfTravel = 1,

    /// <summary>Always towards the listener (so a directional source always sounds as if on-axis).</summary>
    FaceListener = 2,
}
