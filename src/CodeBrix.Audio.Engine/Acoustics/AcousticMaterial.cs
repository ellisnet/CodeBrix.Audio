namespace CodeBrix.Audio.Engine.Acoustics;

/// <summary>
/// What a surface does to sound that strikes it: how much it ABSORBS in each of three bands (0 = a
/// perfect reflector, 1 = nothing comes back) and how much of what it reflects it SCATTERS (0 = a
/// mirror-like, specular reflection, 1 = fully diffuse). Used to describe an
/// <see cref="AcousticRoom"/> physically.
/// </summary>
/// <remarks>
/// <para>
/// THE BUILT-IN VALUES WERE CHOSEN HERE, for this library, as plausible round figures consistent with
/// general acoustics knowledge (hard, dense surfaces absorb a few percent; porous and soft ones absorb
/// more, and more at high frequencies; thin panels absorb more at low frequencies; rough and irregular
/// surfaces scatter) and then tuned so the built-in locations come out sensible. They are NOT copied
/// from any published absorption table, nor from any other audio engine's material list. Treat them as
/// a starting point, not as measured data.
/// </para>
/// <para>
/// Define your own with the constructor; a material is immutable.
/// </para>
/// </remarks>
public sealed class AcousticMaterial
{
    /// <summary>Creates a material.</summary>
    /// <param name="name">A name for it (used in diagnostics and saved projects).</param>
    /// <param name="absorption">The absorption coefficient per band, 0 to 1.</param>
    /// <param name="scattering">The scattering coefficient, 0 (specular) to 1 (fully diffuse).</param>
    /// <exception cref="ArgumentException">The name is null or blank.</exception>
    /// <exception cref="ArgumentOutOfRangeException">A coefficient is outside 0 to 1.</exception>
    public AcousticMaterial(string name, AcousticBands absorption, float scattering)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            throw new ArgumentException("A material needs a name.", nameof(name));
        }

        CheckUnit(absorption.Low, nameof(absorption));
        CheckUnit(absorption.Mid, nameof(absorption));
        CheckUnit(absorption.High, nameof(absorption));
        CheckUnit(scattering, nameof(scattering));

        Name = name;
        Absorption = absorption;
        Scattering = scattering;
    }

    /// <summary>The material's name.</summary>
    public string Name { get; }

    /// <summary>The absorption coefficient per band, 0 to 1.</summary>
    public AcousticBands Absorption { get; }

    /// <summary>The scattering coefficient, 0 (specular) to 1 (fully diffuse).</summary>
    public float Scattering { get; }

    /// <summary>
    /// The amplitude of a specular reflection per band: the square root of the energy that is neither
    /// absorbed nor scattered.
    /// </summary>
    public AcousticBands SpecularReflection => new(
        MathF.Sqrt((1f - Absorption.Low) * (1f - Scattering)),
        MathF.Sqrt((1f - Absorption.Mid) * (1f - Scattering)),
        MathF.Sqrt((1f - Absorption.High) * (1f - Scattering)));

    // ---- Built-in materials (values chosen here; see the remarks) -------------------------------

    /// <summary>Smooth painted or sealed concrete.</summary>
    public static AcousticMaterial Concrete { get; } = new("Concrete", new(0.01f, 0.02f, 0.03f), 0.10f);

    /// <summary>Bare brick.</summary>
    public static AcousticMaterial Brick { get; } = new("Brick", new(0.02f, 0.03f, 0.05f), 0.25f);

    /// <summary>Dressed stone, as in a church or a hall.</summary>
    public static AcousticMaterial Stone { get; } = new("Stone", new(0.02f, 0.03f, 0.05f), 0.20f);

    /// <summary>Rough natural rock: cave walls, cliffs.</summary>
    public static AcousticMaterial RoughStone { get; } = new("Rough stone", new(0.03f, 0.05f, 0.08f), 0.60f);

    /// <summary>Plaster on solid walls or ceilings.</summary>
    public static AcousticMaterial Plaster { get; } = new("Plaster", new(0.03f, 0.04f, 0.05f), 0.10f);

    /// <summary>Window glass (absorbs most at low frequencies, where the pane flexes).</summary>
    public static AcousticMaterial Glass { get; } = new("Glass", new(0.15f, 0.05f, 0.03f), 0.05f);

    /// <summary>Glazed ceramic tile.</summary>
    public static AcousticMaterial CeramicTile { get; } = new("Ceramic tile", new(0.01f, 0.01f, 0.02f), 0.05f);

    /// <summary>Sheet metal (thin, so it absorbs a little at low frequencies).</summary>
    public static AcousticMaterial Metal { get; } = new("Metal", new(0.08f, 0.04f, 0.04f), 0.10f);

    /// <summary>Wood panelling over an air gap (absorbs lows).</summary>
    public static AcousticMaterial WoodPanel { get; } = new("Wood panel", new(0.25f, 0.10f, 0.08f), 0.15f);

    /// <summary>A wooden floor.</summary>
    public static AcousticMaterial WoodenFloor { get; } = new("Wooden floor", new(0.12f, 0.08f, 0.07f), 0.10f);

    /// <summary>Carpet on a solid floor.</summary>
    public static AcousticMaterial Carpet { get; } = new("Carpet", new(0.05f, 0.30f, 0.60f), 0.20f);

    /// <summary>Heavy curtains and soft furnishings.</summary>
    public static AcousticMaterial HeavyCurtain { get; } = new("Heavy curtain", new(0.10f, 0.50f, 0.65f), 0.30f);

    /// <summary>Acoustic ceiling tile or foam treatment.</summary>
    public static AcousticMaterial AcousticTile { get; } = new("Acoustic tile", new(0.30f, 0.75f, 0.85f), 0.40f);

    /// <summary>Bare earth or soil.</summary>
    public static AcousticMaterial Earth { get; } = new("Earth", new(0.15f, 0.40f, 0.55f), 0.50f);

    /// <summary>Grass.</summary>
    public static AcousticMaterial Grass { get; } = new("Grass", new(0.12f, 0.45f, 0.65f), 0.50f);

    /// <summary>Fresh snow (very absorbent).</summary>
    public static AcousticMaterial Snow { get; } = new("Snow", new(0.45f, 0.80f, 0.90f), 0.40f);

    /// <summary>Foliage: trees and undergrowth (scatters strongly, absorbs highs).</summary>
    public static AcousticMaterial Foliage { get; } = new("Foliage", new(0.05f, 0.20f, 0.45f), 0.90f);

    /// <summary>A still water surface (a near-perfect reflector).</summary>
    public static AcousticMaterial WaterSurface { get; } = new("Water surface", new(0.01f, 0.01f, 0.02f), 0.05f);

    /// <summary>An audience, or upholstered seating.</summary>
    public static AcousticMaterial Audience { get; } = new("Audience", new(0.35f, 0.80f, 0.85f), 0.70f);

    /// <summary>
    /// No surface at all - the open sky, or the open end of a canyon: everything that reaches it is
    /// gone. Use it for the sides of an outdoor space that have nothing there.
    /// </summary>
    public static AcousticMaterial OpenAir { get; } = new("Open air", new(1f, 1f, 1f), 0f);

    /// <summary>Every built-in material, in a fixed order.</summary>
    public static IReadOnlyList<AcousticMaterial> BuiltIn { get; } =
    [
        Concrete, Brick, Stone, RoughStone, Plaster, Glass, CeramicTile, Metal, WoodPanel, WoodenFloor,
        Carpet, HeavyCurtain, AcousticTile, Earth, Grass, Snow, Foliage, WaterSurface, Audience, OpenAir,
    ];

    /// <inheritdoc />
    public override string ToString() => $"{Name}: absorption {Absorption}, scattering {Scattering:G3}";

    private static void CheckUnit(float value, string name)
    {
        if (!(value >= 0f && value <= 1f))
        {
            throw new ArgumentOutOfRangeException(name, value, "A coefficient must be 0 to 1.");
        }
    }
}
