namespace CodeBrix.Audio.Sofa;

/// <summary>The coordinate system a SOFA position variable is stored in (its <c>Type</c> attribute).</summary>
public enum SofaCoordinateType
{
    /// <summary>Cartesian x, y, z in metres: +X front, +Y left, +Z up.</summary>
    Cartesian,

    /// <summary>Spherical azimuth (counter-clockwise from the front), elevation (up from the horizontal plane), radius.</summary>
    Spherical,
}
