using System.Numerics;
using System.Text.Json.Serialization;

namespace CodeBrix.Audio.Engine.Acoustics;

/// <summary>
/// An ACOUSTIC LOCATION: what a place does to sound - a cathedral, a tiled bathroom, a canyon, a car,
/// under water. Immutable. Give one to a plain location effect (CodeBrix.Audio's
/// <c>AcousticLocationSampleProvider</c>, or <c>AlgorithmicReverbModifier.Location</c>) or to a spatial
/// scene (<c>SpatialScene.Location</c>, <c>SpatialEmitter.Location</c>).
/// </summary>
/// <remarks>
/// <para>
/// THREE WAYS TO DESCRIBE ONE:
/// </para>
/// <list type="bullet">
/// <item>DIRECTLY, by acoustic values (<see cref="Create(string, AcousticLocationParameters)"/>): pre-delay,
/// decay time per band, early reflections, diffusion, echoes, resonances, wet level, width - and, for a
/// sound made OUTSIDE and heard from INSIDE something, a <see cref="Barrier"/>.</item>
/// <item>PHYSICALLY (<see cref="FromRoom(string, AcousticRoom, DecayFormula)"/>): a box room's dimensions and
/// a material per surface; decay times come from Sabine or Eyring, the pre-delay and early reflections
/// from the geometry, resonances from the dimensions.</item>
/// <item>By an IMPULSE RESPONSE (<see cref="FromImpulseResponse(string, AcousticImpulseResponse, float?)"/>):
/// convolution, optionally HYBRID with a parametric tail.</item>
/// </list>
/// <para>
/// The built-in locations (<see cref="AcousticLocations"/>, all in <see cref="AcousticLocationRegistry"/>)
/// are defined physically with this same code. Derive a modified copy of any location with the
/// <c>With...</c> methods - "a cathedral, but darker" is
/// <c>AcousticLocations.Cathedral.WithDecayScale(new AcousticBands(1f, 1f, 0.6f), "Dark cathedral")</c> -
/// and register it under a name of your own with <see cref="AcousticLocationRegistry.Register"/>.
/// </para>
/// <para>
/// A location is a description, not a running effect: it holds no audio state and may be used by any
/// number of effects and scenes at once, from any thread.
/// </para>
/// </remarks>
[JsonConverter(typeof(AcousticLocationJsonConverter))]
public sealed class AcousticLocation
{
    /// <summary>The most echoes or resonances a location may have.</summary>
    public const int MaximumEchoesOrResonances = 8;

    private readonly AcousticLocationParameters _values;
    private readonly AcousticBands[] _surfaceReflections;

    private AcousticLocation(string name, AcousticLocationKind kind, AcousticLocationParameters values, AcousticRoom? room)
    {
        Name = name;
        Kind = kind;
        _values = values;
        Room = room;
        Echoes = values.Echoes.ToArray();
        Resonances = values.Resonances.ToArray();

        RoomSize = ResolveRoomSize(values);
        _surfaceReflections = new AcousticBands[6];
        for (var i = 0; i < 6; i++)
        {
            _surfaceReflections[i] = values.Surfaces is { } surfaces
                ? surfaces[i].SpecularReflection
                : values.EarlyReflectionBands;
        }

        if (values.SourcePosition is { } s && values.ListenerPosition is { } l)
        {
            DefaultSource = Clamp(s);
            DefaultListener = Clamp(l);
        }
        else
        {
            var box = new AcousticRoom(RoomSize.X, RoomSize.Y, RoomSize.Z, AcousticSurfaces.All(AcousticMaterial.Concrete));
            box.GetDefaultPositions(out var source, out var listener);
            DefaultSource = values.SourcePosition is { } s1 ? Clamp(s1) : source;
            DefaultListener = values.ListenerPosition is { } l1 ? Clamp(l1) : listener;
        }
    }

    /// <summary>No location: the dry sound, unchanged. Assigning it removes a location.</summary>
    public static AcousticLocation None { get; } = new(
        "None", AcousticLocationKind.None,
        new AcousticLocationParameters { WetLevel = 0f, EarlyReflectionLevel = 0f }, null);

    /// <summary>The location's name (how the registry and saved projects know it).</summary>
    public string Name { get; }

    /// <summary>What the location renders with.</summary>
    public AcousticLocationKind Kind { get; }

    /// <summary>The room it was described from, when it was described physically; otherwise null.</summary>
    public AcousticRoom? Room { get; }

    /// <summary>The time from the direct sound to the start of the reverberant tail, seconds.</summary>
    public float PreDelaySeconds => _values.PreDelaySeconds;

    /// <summary>The reverberation time (T60) per band, seconds.</summary>
    public AcousticBands DecayTimes => _values.DecayTimes;

    /// <summary>The crossover between the low and mid bands, Hz.</summary>
    public float LowCrossoverHz => _values.LowCrossoverHz;

    /// <summary>The crossover between the mid and high bands, Hz.</summary>
    public float HighCrossoverHz => _values.HighCrossoverHz;

    /// <summary>The box the early reflections are computed in: width, height and depth, metres (derived when not given).</summary>
    public Vector3 RoomSize { get; }

    /// <summary>The surface materials, when given; otherwise null (<see cref="EarlyReflectionBands"/> is used).</summary>
    public AcousticSurfaces? Surfaces => _values.Surfaces;

    /// <summary>What one bounce leaves of a reflection, per band, when no surfaces are given.</summary>
    public AcousticBands EarlyReflectionBands => _values.EarlyReflectionBands;

    /// <summary>The overall level of the early reflections.</summary>
    public float EarlyReflectionLevel => _values.EarlyReflectionLevel;

    /// <summary>The source position a plain effect computes its early reflections from, room coordinates.</summary>
    public Vector3 DefaultSource { get; }

    /// <summary>The listener position a plain effect computes its early reflections from, room coordinates.</summary>
    public Vector3 DefaultListener { get; }

    /// <summary>How quickly the reverberation becomes a smooth wash, 0 to 1.</summary>
    public float Diffusion => _values.Diffusion;

    /// <summary>How dense the tail's echoes are, 0 to 1.</summary>
    public float Density => _values.Density;

    /// <summary>How much the tank's delays drift, 0 to 1.</summary>
    public float Modulation => _values.Modulation;

    /// <summary>The discrete echoes.</summary>
    public IReadOnlyList<AcousticEcho> Echoes { get; }

    /// <summary>The low-frequency resonances.</summary>
    public IReadOnlyList<AcousticResonance> Resonances { get; }

    /// <summary>The level of the reverberant tail (see <see cref="AcousticLocationParameters.WetLevel"/>).</summary>
    public float WetLevel => _values.WetLevel;

    /// <summary>How wide the reverberation spreads, 0 to 1.</summary>
    public float Width => _values.Width;

    /// <summary>The filter on the direct sound, per band.</summary>
    public AcousticBands DryBands => _values.DryBands;

    /// <summary>
    /// The barrier between the sources and the listener's space - a sound made outside and heard from
    /// inside something - or null for none (see <see cref="AcousticBarrier"/>). It filters both the direct
    /// sound and what feeds the reverb and early reflections.
    /// </summary>
    public AcousticBarrier? Barrier => _values.Barrier;

    /// <summary>
    /// The speed of sound in the medium, metres a second - a SUGGESTION for a spatial scene's own speed of
    /// sound (which is fixed when the scene is created), e.g. about 1480 under water.
    /// </summary>
    public float SpeedOfSound => _values.SpeedOfSound;

    /// <summary>The impulse response of a convolution or hybrid location; otherwise null.</summary>
    public AcousticImpulseResponse? ImpulseResponse => _values.ImpulseResponse;

    /// <summary>Where a hybrid location's parametric tail takes over, seconds; null for plain convolution or none.</summary>
    public float? HybridTransitionSeconds => _values.HybridTransitionSeconds;

    /// <summary>How long a hybrid location's response and tail overlap, seconds.</summary>
    public float HybridOverlapSeconds => _values.HybridOverlapSeconds;

    /// <summary>Whether a hybrid location's tail takes its decay times from the impulse response.</summary>
    public bool HybridDecayFromResponse => _values.HybridDecayFromResponse;

    // Per surface (left, right, floor, ceiling, front, back): what one specular bounce leaves.
    internal AcousticBands SurfaceReflection(int surface) => _surfaceReflections[surface];

    // ---- Creating ---------------------------------------------------------------------------------

    /// <summary>Creates a location from direct acoustic values (copied and checked).</summary>
    /// <param name="name">Its name.</param>
    /// <param name="parameters">The values.</param>
    /// <returns>The location.</returns>
    /// <exception cref="ArgumentException">The name is null or blank.</exception>
    /// <exception cref="ArgumentNullException"><paramref name="parameters"/> is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException">A value is out of range (the message names it).</exception>
    public static AcousticLocation Create(string name, AcousticLocationParameters parameters) =>
        Create(name, parameters, null);

    /// <summary>
    /// Creates a location from a room described physically: decay times per band by
    /// <paramref name="formula"/>, the pre-delay from the mean free path, early reflections from the box
    /// and its materials, the wet level from the critical distance, and - for small rooms - resonances at
    /// the lowest axial modes. Adjust the result with the <c>With...</c> methods.
    /// </summary>
    /// <param name="name">Its name.</param>
    /// <param name="room">The room.</param>
    /// <param name="formula">Sabine or Eyring (the default).</param>
    /// <returns>The location.</returns>
    /// <exception cref="ArgumentException">The name is null or blank.</exception>
    /// <exception cref="ArgumentNullException"><paramref name="room"/> is null.</exception>
    public static AcousticLocation FromRoom(string name, AcousticRoom room, DecayFormula formula = DecayFormula.Eyring)
    {
        ArgumentNullException.ThrowIfNull(room);
        return Create(name, ParametersFromRoom(room, formula), room);
    }

    /// <summary>
    /// Computes the direct values a room implies - exactly what <see cref="FromRoom"/> uses - so they can be
    /// inspected or adjusted before a location is created from them.
    /// </summary>
    /// <param name="room">The room.</param>
    /// <param name="formula">Sabine or Eyring.</param>
    /// <returns>The values.</returns>
    public static AcousticLocationParameters ParametersFromRoom(AcousticRoom room, DecayFormula formula = DecayFormula.Eyring)
    {
        ArgumentNullException.ThrowIfNull(room);
        var decay = room.ComputeDecayTimes(formula);
        decay = new AcousticBands(ClampDecay(decay.Low), ClampDecay(decay.Mid), ClampDecay(decay.High));

        room.GetDefaultPositions(out var source, out var listener);
        var listening = Vector3.Distance(source, listener);
        var critical = room.CriticalDistance(decay.Mid);
        var scattering = room.MeanScattering;

        var parameters = new AcousticLocationParameters
        {
            DecayTimes = decay,
            PreDelaySeconds = Math.Clamp(room.MeanFreePath / AcousticRoom.SpeedOfSoundInAir, 0.002f, 0.12f),
            RoomWidth = room.Width,
            RoomHeight = room.Height,
            RoomDepth = room.Depth,
            Surfaces = room.Surfaces,
            EarlyReflectionLevel = 1f,
            // The tail level: the reverberant field relative to the direct sound at the default listening
            // distance (direct and reverberant are equal at the critical distance), kept in a usable range.
            WetLevel = Math.Clamp(listening / critical, 0.08f, 1f),
            Diffusion = Math.Clamp(0.55f + 0.5f * scattering, 0f, 1f),
            Density = 0.85f,
        };

        // Small hard rooms ring at their lowest modes; bigger ones have too many modes to hear one.
        var volume = room.Volume;
        if (volume < 400f)
        {
            var smallness = 1f - volume / 400f;
            foreach (var f in room.AxialModeFrequencies(160f).Where(f => f >= 30f).Take(4))
            {
                var q = Math.Clamp(f * decay.Low / 2.2f, 2f, 40f);
                parameters.Resonances.Add(new AcousticResonance(f, q, 0.35f * smallness));
            }
        }

        return parameters;
    }

    /// <summary>
    /// Creates a CONVOLUTION location from an impulse response, or a HYBRID one when a transition time
    /// is given (the response up to then, the parametric tail - with decay times measured from the
    /// response - after it).
    /// </summary>
    /// <param name="name">Its name.</param>
    /// <param name="impulseResponse">The response.</param>
    /// <param name="hybridTransitionSeconds">Where the parametric tail takes over, seconds; null for plain convolution.</param>
    /// <returns>The location.</returns>
    /// <exception cref="ArgumentException">The name is null or blank.</exception>
    /// <exception cref="ArgumentNullException"><paramref name="impulseResponse"/> is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The transition time is out of range.</exception>
    public static AcousticLocation FromImpulseResponse(string name, AcousticImpulseResponse impulseResponse, float? hybridTransitionSeconds = null)
    {
        ArgumentNullException.ThrowIfNull(impulseResponse);
        var parameters = new AcousticLocationParameters
        {
            ImpulseResponse = impulseResponse,
            HybridTransitionSeconds = hybridTransitionSeconds,
            WetLevel = 0.5f,
            EarlyReflectionLevel = 0f,
            PreDelaySeconds = 0f,
        };
        return Create(name, parameters, null);
    }

    /// <summary>A copy of this location's direct values, to change and create a new location from.</summary>
    /// <returns>The values (a fresh object).</returns>
    public AcousticLocationParameters ToParameters() => _values.Clone();

    // ---- Deriving modified copies -----------------------------------------------------------------

    /// <summary>A copy with every value changed by an action on a copy of this location's values.</summary>
    /// <param name="change">Changes the values.</param>
    /// <param name="name">The copy's name; null keeps this one's (register it under a new name, though - built-in names are taken).</param>
    /// <returns>The copy.</returns>
    public AcousticLocation With(Action<AcousticLocationParameters> change, string? name = null)
    {
        ArgumentNullException.ThrowIfNull(change);
        var values = ToParameters();
        change(values);
        return Create(name ?? Name, values, Room);
    }

    /// <summary>A copy under another name.</summary>
    /// <param name="name">The new name.</param>
    /// <returns>The copy.</returns>
    public AcousticLocation WithName(string name) => With(_ => { }, name);

    /// <summary>A copy with other decay times.</summary>
    /// <param name="decayTimes">The decay time per band, seconds.</param>
    /// <param name="name">The copy's name; null keeps this one's.</param>
    /// <returns>The copy.</returns>
    public AcousticLocation WithDecayTimes(AcousticBands decayTimes, string? name = null) =>
        With(p => p.DecayTimes = decayTimes, name);

    /// <summary>A copy with each band's decay time multiplied - e.g. <c>(1, 1, 0.6)</c> for "darker".</summary>
    /// <param name="factors">The factor per band.</param>
    /// <param name="name">The copy's name; null keeps this one's.</param>
    /// <returns>The copy.</returns>
    public AcousticLocation WithDecayScale(AcousticBands factors, string? name = null) =>
        With(p => p.DecayTimes = p.DecayTimes.Scale(factors), name);

    /// <summary>A copy with another pre-delay.</summary>
    /// <param name="seconds">The pre-delay, seconds.</param>
    /// <param name="name">The copy's name; null keeps this one's.</param>
    /// <returns>The copy.</returns>
    public AcousticLocation WithPreDelay(float seconds, string? name = null) => With(p => p.PreDelaySeconds = seconds, name);

    /// <summary>A copy with another wet level.</summary>
    /// <param name="wetLevel">The level, 0 to 2.</param>
    /// <param name="name">The copy's name; null keeps this one's.</param>
    /// <returns>The copy.</returns>
    public AcousticLocation WithWetLevel(float wetLevel, string? name = null) => With(p => p.WetLevel = wetLevel, name);

    /// <summary>A copy with another width.</summary>
    /// <param name="width">The width, 0 to 1.</param>
    /// <param name="name">The copy's name; null keeps this one's.</param>
    /// <returns>The copy.</returns>
    public AcousticLocation WithWidth(float width, string? name = null) => With(p => p.Width = width, name);

    /// <summary>A copy with another early-reflection level.</summary>
    /// <param name="level">The level, 0 to 2.</param>
    /// <param name="name">The copy's name; null keeps this one's.</param>
    /// <returns>The copy.</returns>
    public AcousticLocation WithEarlyReflectionLevel(float level, string? name = null) => With(p => p.EarlyReflectionLevel = level, name);

    /// <summary>A copy with other diffusion and density.</summary>
    /// <param name="diffusion">The diffusion, 0 to 1.</param>
    /// <param name="density">The density, 0 to 1.</param>
    /// <param name="name">The copy's name; null keeps this one's.</param>
    /// <returns>The copy.</returns>
    public AcousticLocation WithDiffusion(float diffusion, float density, string? name = null) =>
        With(p => { p.Diffusion = diffusion; p.Density = density; }, name);

    /// <summary>A copy with these echoes in place of its own.</summary>
    /// <param name="echoes">The echoes (none to remove them).</param>
    /// <returns>The copy.</returns>
    public AcousticLocation WithEchoes(params AcousticEcho[] echoes) =>
        With(p => { p.Echoes.Clear(); p.Echoes.AddRange(echoes); });

    /// <summary>A copy with these resonances in place of its own.</summary>
    /// <param name="resonances">The resonances (none to remove them).</param>
    /// <returns>The copy.</returns>
    public AcousticLocation WithResonances(params AcousticResonance[] resonances) =>
        With(p => { p.Resonances.Clear(); p.Resonances.AddRange(resonances); });

    /// <summary>A copy with another filter on the direct sound.</summary>
    /// <param name="dryBands">The gain per band, each 0 to 1.</param>
    /// <param name="name">The copy's name; null keeps this one's.</param>
    /// <returns>The copy.</returns>
    public AcousticLocation WithDryBands(AcousticBands dryBands, string? name = null) => With(p => p.DryBands = dryBands, name);

    /// <summary>
    /// A copy with a barrier between the sources and the listener's space - "this room, but the sound is
    /// next door" is <c>AcousticLocations.LivingRoom.WithBarrier(new AcousticBarrier(400f,
    /// AcousticBarrierSlope.DecibelsPerOctave12, 12f), "Living room, next door")</c> - or without one (null).
    /// </summary>
    /// <param name="barrier">The barrier, or null for none.</param>
    /// <param name="name">The copy's name; null keeps this one's.</param>
    /// <returns>The copy.</returns>
    /// <exception cref="ArgumentOutOfRangeException">A barrier value is out of range.</exception>
    public AcousticLocation WithBarrier(AcousticBarrier? barrier, string? name = null) => With(p => p.Barrier = barrier, name);

    /// <summary>A copy whose plain-effect early reflections are computed for these positions (room coordinates).</summary>
    /// <param name="source">The source.</param>
    /// <param name="listener">The listener.</param>
    /// <returns>The copy.</returns>
    public AcousticLocation WithPositions(Vector3 source, Vector3 listener) =>
        With(p => { p.SourcePosition = source; p.ListenerPosition = listener; });

    /// <summary>
    /// A copy that convolves with an impulse response - keeping this location's parametric values for a
    /// hybrid tail when a transition time is given.
    /// </summary>
    /// <param name="impulseResponse">The response.</param>
    /// <param name="hybridTransitionSeconds">Where the parametric tail takes over; null for plain convolution.</param>
    /// <param name="name">The copy's name; null keeps this one's.</param>
    /// <returns>The copy.</returns>
    public AcousticLocation WithImpulseResponse(AcousticImpulseResponse impulseResponse, float? hybridTransitionSeconds = null, string? name = null)
    {
        ArgumentNullException.ThrowIfNull(impulseResponse);
        return With(p => { p.ImpulseResponse = impulseResponse; p.HybridTransitionSeconds = hybridTransitionSeconds; }, name);
    }

    /// <inheritdoc />
    public override string ToString() => $"{Name} ({Kind})";

    // ---- Internals --------------------------------------------------------------------------------

    internal static AcousticLocation Create(string name, AcousticLocationParameters parameters, AcousticRoom? room)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            throw new ArgumentException("A location needs a name.", nameof(name));
        }

        ArgumentNullException.ThrowIfNull(parameters);
        var values = parameters.Clone();
        Validate(values);

        var kind = values.ImpulseResponse == null
            ? AcousticLocationKind.Parametric
            : values.HybridTransitionSeconds.HasValue ? AcousticLocationKind.Hybrid : AcousticLocationKind.Convolution;

        return new AcousticLocation(name, kind, values, room);
    }

    private static void Validate(AcousticLocationParameters p)
    {
        Range(p.PreDelaySeconds, 0f, 0.5f, nameof(p.PreDelaySeconds));
        Range(p.DecayTimes.Low, 0.05f, 30f, nameof(p.DecayTimes));
        Range(p.DecayTimes.Mid, 0.05f, 30f, nameof(p.DecayTimes));
        Range(p.DecayTimes.High, 0.05f, 30f, nameof(p.DecayTimes));
        Range(p.LowCrossoverHz, 50f, 2000f, nameof(p.LowCrossoverHz));
        Range(p.HighCrossoverHz, p.LowCrossoverHz * 1.5f, 16000f, nameof(p.HighCrossoverHz));

        var given = (p.RoomWidth > 0f ? 1 : 0) + (p.RoomHeight > 0f ? 1 : 0) + (p.RoomDepth > 0f ? 1 : 0);
        if (given != 0)
        {
            Range(p.RoomWidth, 0.1f, 10000f, nameof(p.RoomWidth));
            Range(p.RoomHeight, 0.1f, 10000f, nameof(p.RoomHeight));
            Range(p.RoomDepth, 0.1f, 10000f, nameof(p.RoomDepth));
        }

        Range(p.EarlyReflectionBands.Low, 0f, 1f, nameof(p.EarlyReflectionBands));
        Range(p.EarlyReflectionBands.Mid, 0f, 1f, nameof(p.EarlyReflectionBands));
        Range(p.EarlyReflectionBands.High, 0f, 1f, nameof(p.EarlyReflectionBands));
        Range(p.EarlyReflectionLevel, 0f, 2f, nameof(p.EarlyReflectionLevel));
        Finite(p.SourcePosition, nameof(p.SourcePosition));
        Finite(p.ListenerPosition, nameof(p.ListenerPosition));
        Range(p.Diffusion, 0f, 1f, nameof(p.Diffusion));
        Range(p.Density, 0f, 1f, nameof(p.Density));
        Range(p.Modulation, 0f, 1f, nameof(p.Modulation));
        Range(p.WetLevel, 0f, 2f, nameof(p.WetLevel));
        Range(p.Width, 0f, 1f, nameof(p.Width));
        Range(p.DryBands.Low, 0f, 1f, nameof(p.DryBands));
        Range(p.DryBands.Mid, 0f, 1f, nameof(p.DryBands));
        Range(p.DryBands.High, 0f, 1f, nameof(p.DryBands));
        Range(p.SpeedOfSound, 1f, 10000f, nameof(p.SpeedOfSound));
        if (p.Barrier is { } barrier)
        {
            barrier.Validate(nameof(p.Barrier));
        }

        Range(p.HybridOverlapSeconds, 0.005f, 0.5f, nameof(p.HybridOverlapSeconds));
        if (p.HybridTransitionSeconds is { } transition)
        {
            Range(transition, 0.01f, 2f, nameof(p.HybridTransitionSeconds));
        }

        if (p.Echoes.Count > MaximumEchoesOrResonances)
        {
            throw new ArgumentOutOfRangeException(nameof(p.Echoes), p.Echoes.Count, "A location may have at most 8 echoes.");
        }

        if (p.Resonances.Count > MaximumEchoesOrResonances)
        {
            throw new ArgumentOutOfRangeException(nameof(p.Resonances), p.Resonances.Count, "A location may have at most 8 resonances.");
        }

        foreach (var echo in p.Echoes)
        {
            echo.Validate(nameof(p.Echoes));
        }

        foreach (var resonance in p.Resonances)
        {
            resonance.Validate(nameof(p.Resonances));
        }
    }

    private static Vector3 ResolveRoomSize(AcousticLocationParameters p)
    {
        if (p.RoomWidth > 0f && p.RoomHeight > 0f && p.RoomDepth > 0f)
        {
            return new Vector3(p.RoomWidth, p.RoomHeight, p.RoomDepth);
        }

        // No box given: one whose mean free path matches the pre-delay (V/S = mfp/4; for a box of
        // proportions 1.25 : 0.64 : 1.25 that is a side of about 1.5 mean free paths).
        var meanFreePath = MathF.Max(p.PreDelaySeconds, 0.004f) * p.SpeedOfSound;
        var side = 1.5f * meanFreePath;
        return new Vector3(
            Math.Clamp(side * 1.25f, 1f, 2000f),
            Math.Clamp(side * 0.64f, 1f, 200f),
            Math.Clamp(side * 1.25f, 1f, 2000f));
    }

    private Vector3 Clamp(Vector3 position) => Vector3.Clamp(position, new Vector3(0.01f), RoomSize - new Vector3(0.01f));

    private static float ClampDecay(float seconds) => float.IsFinite(seconds) ? Math.Clamp(seconds, 0.05f, 30f) : 30f;

    private static void Range(float value, float minimum, float maximum, string name)
    {
        if (!(value >= minimum && value <= maximum))
        {
            throw new ArgumentOutOfRangeException(name, value, $"{name} must be {minimum} to {maximum}.");
        }
    }

    private static void Finite(Vector3? value, string name)
    {
        if (value is { } v && !(float.IsFinite(v.X) && float.IsFinite(v.Y) && float.IsFinite(v.Z)))
        {
            throw new ArgumentOutOfRangeException(name, v, $"{name} must be finite.");
        }
    }
}
