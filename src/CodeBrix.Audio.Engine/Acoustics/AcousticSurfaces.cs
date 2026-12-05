namespace CodeBrix.Audio.Engine.Acoustics;

/// <summary>
/// The material of each of a box room's six surfaces. In room coordinates (as in a spatial scene:
/// +X right, +Y up, -Z ahead) the LEFT wall is at the smallest X, the RIGHT at the largest, the FRONT
/// wall at the smallest Z (ahead), the BACK at the largest, the FLOOR at Y = 0 and the CEILING at the
/// room's height.
/// </summary>
public sealed class AcousticSurfaces
{
    /// <summary>Creates surfaces with one material for all four walls.</summary>
    /// <param name="floor">The floor.</param>
    /// <param name="ceiling">The ceiling (<see cref="AcousticMaterial.OpenAir"/> for none).</param>
    /// <param name="walls">All four walls.</param>
    /// <exception cref="ArgumentNullException">A material is null.</exception>
    public AcousticSurfaces(AcousticMaterial floor, AcousticMaterial ceiling, AcousticMaterial walls)
        : this(floor, ceiling, walls, walls, walls, walls)
    {
    }

    /// <summary>Creates surfaces with a material for each.</summary>
    /// <param name="floor">The floor.</param>
    /// <param name="ceiling">The ceiling.</param>
    /// <param name="left">The left wall.</param>
    /// <param name="right">The right wall.</param>
    /// <param name="front">The front wall (ahead).</param>
    /// <param name="back">The back wall (behind).</param>
    /// <exception cref="ArgumentNullException">A material is null.</exception>
    public AcousticSurfaces(
        AcousticMaterial floor, AcousticMaterial ceiling,
        AcousticMaterial left, AcousticMaterial right, AcousticMaterial front, AcousticMaterial back)
    {
        Floor = floor ?? throw new ArgumentNullException(nameof(floor));
        Ceiling = ceiling ?? throw new ArgumentNullException(nameof(ceiling));
        Left = left ?? throw new ArgumentNullException(nameof(left));
        Right = right ?? throw new ArgumentNullException(nameof(right));
        Front = front ?? throw new ArgumentNullException(nameof(front));
        Back = back ?? throw new ArgumentNullException(nameof(back));
    }

    /// <summary>The floor (Y = 0).</summary>
    public AcousticMaterial Floor { get; }

    /// <summary>The ceiling (Y = height).</summary>
    public AcousticMaterial Ceiling { get; }

    /// <summary>The left wall (X = 0).</summary>
    public AcousticMaterial Left { get; }

    /// <summary>The right wall (X = width).</summary>
    public AcousticMaterial Right { get; }

    /// <summary>The front wall, ahead (Z = 0).</summary>
    public AcousticMaterial Front { get; }

    /// <summary>The back wall, behind (Z = depth).</summary>
    public AcousticMaterial Back { get; }

    /// <summary>The same material on every surface.</summary>
    /// <param name="material">The material.</param>
    /// <returns>The surfaces.</returns>
    public static AcousticSurfaces All(AcousticMaterial material) => new(material, material, material);

    // The six in a fixed order: left, right, floor, ceiling, front, back - i.e. the low and high
    // surface of the X, Y and Z axes in turn.
    internal AcousticMaterial this[int index] => index switch
    {
        0 => Left,
        1 => Right,
        2 => Floor,
        3 => Ceiling,
        4 => Front,
        _ => Back,
    };
}
