namespace CodeBrix.Audio.Engine.Acoustics;

/// <summary>
/// A room described PHYSICALLY: a box of a width, height and depth in metres with a material on each
/// surface. It computes what the acoustic location of that room needs - decay time per band by Sabine
/// or Eyring, mean free path, critical distance, low-frequency resonance modes - and
/// <see cref="AcousticLocation.FromRoom(string, AcousticRoom, DecayFormula)"/> turns it into a
/// location.
/// </summary>
/// <remarks>
/// Room coordinates run from the corner where the left wall, the floor and the front wall meet: X
/// across (0 to <see cref="Width"/>, left to right), Y up (0 to <see cref="Height"/>), Z back (0 to
/// <see cref="Depth"/>, from the front wall to the back wall). Immutable.
/// </remarks>
public sealed class AcousticRoom
{
    /// <summary>The speed of sound in air used for room maths, metres a second.</summary>
    public const float SpeedOfSoundInAir = 343f;

    /// <summary>
    /// The air absorption used when none is given: the energy attenuation coefficient <c>m</c> per band,
    /// per metre (the <c>4 m V</c> term of the decay formulas). Values chosen here for air at room
    /// temperature and moderate humidity: negligible in the low band, small in the mid band, and large
    /// enough in the high band to shorten the treble decay of big halls noticeably.
    /// </summary>
    public static AcousticBands DefaultAirAbsorption { get; } = new(0.0003f, 0.001f, 0.010f);

    /// <summary>Creates a room.</summary>
    /// <param name="width">Across, metres (X).</param>
    /// <param name="height">Up, metres (Y).</param>
    /// <param name="depth">Front to back, metres (Z).</param>
    /// <param name="surfaces">The material of each surface.</param>
    /// <param name="airAbsorption">The air's energy attenuation per metre per band; null for <see cref="DefaultAirAbsorption"/>.</param>
    /// <exception cref="ArgumentOutOfRangeException">A dimension is not 0.1 to 10000 metres, or an air coefficient is negative.</exception>
    /// <exception cref="ArgumentNullException"><paramref name="surfaces"/> is null.</exception>
    public AcousticRoom(float width, float height, float depth, AcousticSurfaces surfaces, AcousticBands? airAbsorption = null)
    {
        Width = CheckDimension(width, nameof(width));
        Height = CheckDimension(height, nameof(height));
        Depth = CheckDimension(depth, nameof(depth));
        Surfaces = surfaces ?? throw new ArgumentNullException(nameof(surfaces));
        var air = airAbsorption ?? DefaultAirAbsorption;
        if (!(air.Low >= 0f && air.Mid >= 0f && air.High >= 0f) || !air.IsFinite)
        {
            throw new ArgumentOutOfRangeException(nameof(airAbsorption), air, "Air absorption must be zero or more in every band.");
        }

        AirAbsorption = air;
    }

    /// <summary>Across, metres.</summary>
    public float Width { get; }

    /// <summary>Up, metres.</summary>
    public float Height { get; }

    /// <summary>Front to back, metres.</summary>
    public float Depth { get; }

    /// <summary>The material of each surface.</summary>
    public AcousticSurfaces Surfaces { get; }

    /// <summary>The air's energy attenuation per metre, per band.</summary>
    public AcousticBands AirAbsorption { get; }

    /// <summary>The volume, cubic metres.</summary>
    public float Volume => Width * Height * Depth;

    /// <summary>The total surface area, square metres.</summary>
    public float SurfaceArea => 2f * (Width * Height + Width * Depth + Height * Depth);

    /// <summary>The mean free path - the average distance sound travels between reflections - <c>4V/S</c>, metres.</summary>
    public float MeanFreePath => 4f * Volume / SurfaceArea;

    /// <summary>The total absorption area per band, <c>sum of S·a</c>, square metres (without the air).</summary>
    public AcousticBands AbsorptionArea
    {
        get
        {
            float low = 0f, mid = 0f, high = 0f;
            for (var i = 0; i < 6; i++)
            {
                var area = AreaOf(i);
                var a = Surfaces[i].Absorption;
                low += area * a.Low;
                mid += area * a.Mid;
                high += area * a.High;
            }

            return new AcousticBands(low, mid, high);
        }
    }

    /// <summary>The area-weighted mean absorption coefficient per band.</summary>
    public AcousticBands MeanAbsorption => AbsorptionArea.Scale(1f / SurfaceArea);

    /// <summary>The area-weighted mean scattering coefficient.</summary>
    public float MeanScattering
    {
        get
        {
            var sum = 0f;
            for (var i = 0; i < 6; i++)
            {
                sum += AreaOf(i) * Surfaces[i].Scattering;
            }

            return sum / SurfaceArea;
        }
    }

    /// <summary>
    /// The reverberation time (T60: the time for the reverberant sound to fall by 60 dB) per band.
    /// </summary>
    /// <param name="formula">Sabine or Eyring.</param>
    /// <returns>The decay times, seconds; zero in a band where everything is absorbed.</returns>
    public AcousticBands ComputeDecayTimes(DecayFormula formula = DecayFormula.Eyring)
    {
        var area = AbsorptionArea;
        return new AcousticBands(
            DecayTime(formula, area.Low, AirAbsorption.Low),
            DecayTime(formula, area.Mid, AirAbsorption.Mid),
            DecayTime(formula, area.High, AirAbsorption.High));
    }

    /// <summary>
    /// The critical distance for a decay time: how far from a source the direct sound and the
    /// reverberant sound are equally loud, <c>0.057·sqrt(V/T60)</c> metres (an omnidirectional source).
    /// </summary>
    /// <param name="decaySeconds">The decay time, seconds.</param>
    /// <returns>The distance, metres; infinity for no decay.</returns>
    public float CriticalDistance(float decaySeconds) =>
        decaySeconds > 0f ? 0.057f * MathF.Sqrt(Volume / decaySeconds) : float.PositiveInfinity;

    /// <summary>
    /// The room's lowest AXIAL resonance modes - standing waves between two parallel surfaces,
    /// <c>f = n·c / (2·L)</c> for each dimension <c>L</c> - in ascending order, up to a frequency. Pairs
    /// of surfaces where either one is open air carry no mode.
    /// </summary>
    /// <param name="maximumHz">The highest mode frequency to list.</param>
    /// <param name="speedOfSound">The speed of sound, metres a second.</param>
    /// <returns>The mode frequencies, Hz.</returns>
    public IReadOnlyList<float> AxialModeFrequencies(float maximumHz = 200f, float speedOfSound = SpeedOfSoundInAir)
    {
        var modes = new List<float>();
        AddModes(modes, Width, 0, maximumHz, speedOfSound);
        AddModes(modes, Height, 2, maximumHz, speedOfSound);
        AddModes(modes, Depth, 4, maximumHz, speedOfSound);
        modes.Sort();
        return modes;
    }

    /// <summary>
    /// A default listening arrangement for this room: a listener about ear height near the middle and a
    /// source in front of them, up to 3 m away - what a plain location effect places its early
    /// reflections from.
    /// </summary>
    /// <param name="source">The source, room coordinates.</param>
    /// <param name="listener">The listener, room coordinates.</param>
    public void GetDefaultPositions(out System.Numerics.Vector3 source, out System.Numerics.Vector3 listener)
    {
        var ear = MathF.Min(1.6f, Height * 0.55f);
        var gap = MathF.Min(3f, Depth * 0.3f);
        var z = Depth * 0.55f;
        listener = new System.Numerics.Vector3(Width * 0.47f, ear, z);
        source = new System.Numerics.Vector3(Width * 0.53f, ear, z - gap);
    }

    internal float AreaOf(int surface) => surface switch
    {
        0 or 1 => Height * Depth,
        2 or 3 => Width * Depth,
        _ => Width * Height,
    };

    internal float DimensionOf(int axis) => axis switch
    {
        0 => Width,
        1 => Height,
        _ => Depth,
    };

    private void AddModes(List<float> modes, float length, int firstSurface, float maximumHz, float c)
    {
        if (Surfaces[firstSurface].Absorption.Low >= 0.999f || Surfaces[firstSurface + 1].Absorption.Low >= 0.999f)
        {
            return;
        }

        for (var n = 1; ; n++)
        {
            var f = n * c / (2f * length);
            if (f > maximumHz)
            {
                break;
            }

            modes.Add(f);
        }
    }

    private float DecayTime(DecayFormula formula, float absorptionArea, float air)
    {
        var volume = Volume;
        var airTerm = 4f * air * volume;
        float denominator;
        if (formula == DecayFormula.Sabine)
        {
            denominator = absorptionArea + airTerm;
        }
        else
        {
            var mean = absorptionArea / SurfaceArea;
            if (mean >= 0.9999f)
            {
                return 0f;
            }

            denominator = -SurfaceArea * MathF.Log(1f - mean) + airTerm;
        }

        return denominator > 0f ? 0.161f * volume / denominator : float.PositiveInfinity;
    }

    private static float CheckDimension(float value, string name)
    {
        if (!(value >= 0.1f && value <= 10000f))
        {
            throw new ArgumentOutOfRangeException(name, value, "A room dimension must be 0.1 to 10000 metres.");
        }

        return value;
    }
}
