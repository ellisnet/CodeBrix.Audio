using System.Numerics;

namespace CodeBrix.Audio.Engine.Acoustics;

/// <summary>
/// The DIRECT acoustic values an <see cref="AcousticLocation"/> is made from - a mutable settings object:
/// fill one in (every property has a sensible default) and pass it to
/// <see cref="AcousticLocation.Create(string, AcousticLocationParameters)"/>, or get a copy of an existing
/// location's with <see cref="AcousticLocation.ToParameters"/>, change it, and create a new location.
/// </summary>
/// <remarks>
/// A location copies these values when it is created; changing the object afterwards changes nothing.
/// Ranges are checked when the location is created.
/// </remarks>
public sealed class AcousticLocationParameters
{
    /// <summary>
    /// Gets or sets the time from the direct sound to the start of the reverberant tail, seconds (0 to
    /// 0.5; default 0.02). Bigger spaces have longer pre-delays.
    /// </summary>
    public float PreDelaySeconds { get; set; } = 0.02f;

    /// <summary>
    /// Gets or sets the reverberation time per band - how long the tail takes to fall by 60 dB - seconds
    /// (each 0.05 to 30; default low 1.4, mid 1.2, high 0.8).
    /// </summary>
    public AcousticBands DecayTimes { get; set; } = new(1.4f, 1.2f, 0.8f);

    /// <summary>Gets or sets the crossover between the low and mid bands, Hz (50 to 2000; default 500).</summary>
    public float LowCrossoverHz { get; set; } = 500f;

    /// <summary>Gets or sets the crossover between the mid and high bands, Hz (above the low crossover, up to 16000; default 4000).</summary>
    public float HighCrossoverHz { get; set; } = 4000f;

    /// <summary>
    /// Gets or sets the room's width (X), metres, for the box-room early reflections; 0 (the default)
    /// derives a plausible box from the pre-delay. Set all three dimensions or none.
    /// </summary>
    public float RoomWidth { get; set; }

    /// <summary>Gets or sets the room's height (Y), metres; 0 to derive it. See <see cref="RoomWidth"/>.</summary>
    public float RoomHeight { get; set; }

    /// <summary>Gets or sets the room's depth (Z), metres; 0 to derive it. See <see cref="RoomWidth"/>.</summary>
    public float RoomDepth { get; set; }

    /// <summary>
    /// Gets or sets the material of each surface, which shapes each early reflection; null (the default)
    /// uses <see cref="EarlyReflectionBands"/> for every surface.
    /// </summary>
    public AcousticSurfaces? Surfaces { get; set; }

    /// <summary>
    /// Gets or sets what one bounce off a surface leaves of a reflection, amplitude per band (each 0 to 1;
    /// default 0.85, 0.8, 0.7), used when <see cref="Surfaces"/> is null.
    /// </summary>
    public AcousticBands EarlyReflectionBands { get; set; } = new(0.85f, 0.8f, 0.7f);

    /// <summary>Gets or sets the overall level of the early reflections (0 to 2; default 1; 0 turns them off).</summary>
    public float EarlyReflectionLevel { get; set; } = 1f;

    /// <summary>
    /// Gets or sets where the source is, room coordinates (see <see cref="AcousticRoom"/>), for the early
    /// reflections of a plain location effect; null (the default) for a position in front of the
    /// listener. A spatial scene uses each emitter's own position instead.
    /// </summary>
    public Vector3? SourcePosition { get; set; }

    /// <summary>
    /// Gets or sets where the listener is, room coordinates, for a plain location effect; null (the
    /// default) for a position near the middle of the room. A spatial scene uses its listener's.
    /// </summary>
    public Vector3? ListenerPosition { get; set; }

    /// <summary>
    /// Gets or sets how quickly the reverberation becomes a smooth wash rather than distinct reflections,
    /// 0 to 1 (default 0.8). Low values sound grainy or fluttery; high values smooth.
    /// </summary>
    public float Diffusion { get; set; } = 0.8f;

    /// <summary>
    /// Gets or sets how dense the tail's echoes are, 0 to 1 (default 0.8): higher packs the tank's delay
    /// lines closer together (a denser, smoother tail), lower spreads them (a more open, grainier one).
    /// </summary>
    public float Density { get; set; } = 0.8f;

    /// <summary>
    /// Gets or sets a slow, tiny drift of the tank's delays, 0 to 1 (default 0.3), which keeps long tails
    /// from ringing metallically. 0 turns it off.
    /// </summary>
    public float Modulation { get; set; } = 0.3f;

    /// <summary>Gets the discrete echoes (canyon walls, a cave's far end); empty by default. At most 8.</summary>
    public List<AcousticEcho> Echoes { get; } = new();

    /// <summary>Gets the low-frequency room resonances; empty by default. At most 8.</summary>
    public List<AcousticResonance> Resonances { get; } = new();

    /// <summary>
    /// Gets or sets the level of the reverberant tail, 0 to 2 (default 0.5): as a plain effect, its
    /// amplitude relative to the dry sound; in a spatial scene, relative to the direct sound of an emitter
    /// where its distance law's gain is 1 (1 m by default) - so the further the emitter, the more of the
    /// room you hear. A convolution location's response is normalised to unit energy first.
    /// </summary>
    public float WetLevel { get; set; } = 0.5f;

    /// <summary>Gets or sets how wide the reverberation spreads across the outputs, 0 (mono) to 1 (fully decorrelated; the default).</summary>
    public float Width { get; set; } = 1f;

    /// <summary>
    /// Gets or sets a filter on the DIRECT sound, amplitude per band (each 0 to 1; default 1 - unchanged).
    /// The underwater location uses it to muffle everything; most locations leave it alone.
    /// </summary>
    public AcousticBands DryBands { get; set; } = AcousticBands.One;

    /// <summary>
    /// Gets or sets a BARRIER between the sources and the listener's space - for a sound made outside and
    /// heard from inside something (the next room through a wall, inside a car, under blankets). It
    /// filters both the direct sound and what feeds the reverb and early reflections, so the space
    /// reverberates the muffled sound. Null (the default) for none: the location renders exactly as it
    /// would without this property. Checked when the location is created (see <see cref="AcousticBarrier"/>).
    /// </summary>
    public AcousticBarrier? Barrier { get; set; }

    /// <summary>
    /// Gets or sets the speed of sound in the medium, metres a second (default 343, air). The reverb uses
    /// it for the early reflections' timing. A spatial scene's own speed of sound (for Doppler) is fixed
    /// when the scene is created: pass this value in its options to match (the underwater location
    /// suggests about 1480).
    /// </summary>
    public float SpeedOfSound { get; set; } = AcousticRoom.SpeedOfSoundInAir;

    /// <summary>
    /// Gets or sets an impulse response: the location becomes a CONVOLUTION location (or a HYBRID one with
    /// <see cref="HybridTransitionSeconds"/>). Null (the default) for a parametric location.
    /// </summary>
    public AcousticImpulseResponse? ImpulseResponse { get; set; }

    /// <summary>
    /// Gets or sets, for a location with an impulse response, where its HYBRID tail takes over: the
    /// response is used up to this time, seconds after its start (0.01 to 2), and the parametric tank -
    /// with this object's decay times, or decay times measured from the response when
    /// <see cref="HybridDecayFromResponse"/> is true - carries the tail on from there. Null (the default)
    /// for plain convolution of the whole response.
    /// </summary>
    public float? HybridTransitionSeconds { get; set; }

    /// <summary>Gets or sets how long the response and the parametric tail overlap in a hybrid location, seconds (0.005 to 0.5; default 0.05).</summary>
    public float HybridOverlapSeconds { get; set; } = 0.05f;

    /// <summary>
    /// Gets or sets whether a hybrid location's tail takes its decay times from the impulse response
    /// itself (default true) rather than from <see cref="DecayTimes"/>.
    /// </summary>
    public bool HybridDecayFromResponse { get; set; } = true;

    /// <summary>A copy of this object, lists included.</summary>
    /// <returns>The copy.</returns>
    public AcousticLocationParameters Clone()
    {
        var fresh = new AcousticLocationParameters();
        fresh.CopyFrom(this);
        return fresh;
    }

    private void CopyFrom(AcousticLocationParameters other)
    {
        PreDelaySeconds = other.PreDelaySeconds;
        DecayTimes = other.DecayTimes;
        LowCrossoverHz = other.LowCrossoverHz;
        HighCrossoverHz = other.HighCrossoverHz;
        RoomWidth = other.RoomWidth;
        RoomHeight = other.RoomHeight;
        RoomDepth = other.RoomDepth;
        Surfaces = other.Surfaces;
        EarlyReflectionBands = other.EarlyReflectionBands;
        EarlyReflectionLevel = other.EarlyReflectionLevel;
        SourcePosition = other.SourcePosition;
        ListenerPosition = other.ListenerPosition;
        Diffusion = other.Diffusion;
        Density = other.Density;
        Modulation = other.Modulation;
        Echoes.AddRange(other.Echoes);
        Resonances.AddRange(other.Resonances);
        WetLevel = other.WetLevel;
        Width = other.Width;
        DryBands = other.DryBands;
        Barrier = other.Barrier;
        SpeedOfSound = other.SpeedOfSound;
        ImpulseResponse = other.ImpulseResponse;
        HybridTransitionSeconds = other.HybridTransitionSeconds;
        HybridOverlapSeconds = other.HybridOverlapSeconds;
        HybridDecayFromResponse = other.HybridDecayFromResponse;
    }
}
