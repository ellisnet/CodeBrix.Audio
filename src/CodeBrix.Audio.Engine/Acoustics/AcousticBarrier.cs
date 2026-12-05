namespace CodeBrix.Audio.Engine.Acoustics;

/// <summary>
/// A BARRIER between every sound and the listener's space - a wall, a closed door, a window, a car body,
/// a blanket, a helmet: what a location adds when the sound is made OUTSIDE and heard from INSIDE
/// something. Set it on a location with <see cref="AcousticLocation.WithBarrier"/> (or
/// <see cref="AcousticLocationParameters.Barrier"/>).
/// </summary>
/// <remarks>
/// <para>
/// WHAT IT DOES. A low-pass of <see cref="Slope"/> at <see cref="CutoffHz"/> (Butterworth: flat below,
/// 3 dB down at the cutoff, then falling at the slope), a level drop of <see cref="LevelDropDecibels"/>
/// over the whole spectrum, and optionally a gentle PANEL RESONANCE - a broad boost centred on
/// <see cref="PanelResonanceHz"/> - for the boomy colour of a wall, a hull or a shell that vibrates
/// as a whole. Heavier barriers cut more of the highs and more level (the mass law); fluids and tissue
/// pass the lows; thin fabric cuts little.
/// </para>
/// <para>
/// WHERE IT APPLIES. The barrier stands between the sources and the listener's space, so it filters
/// BOTH the direct sound AND what feeds the location's reverb and early reflections: the space the
/// listener is in reverberates the already-muffled sound. It applies in every place a location does -
/// the plain effect (CodeBrix.Audio's <c>AcousticLocationSampleProvider</c>),
/// <c>AlgorithmicReverbModifier.Location</c>, and a spatial scene (per emitter, before its occlusion,
/// which still works on top). In a scene the sources are OUTSIDE the listener's space, so for a location
/// with a barrier the emitter's distance law scales what it sends to the location's reverb as well as its
/// direct sound (without a barrier the reverb send ignores distance, so the room grows relative to the
/// direct sound as the emitter moves away). A location without one (the default) renders exactly as it
/// did before barriers existed. Changing location glides the barrier's settings to the new location's over the
/// location crossfade, so nothing clicks.
/// </para>
/// </remarks>
/// <param name="CutoffHz">Where the highs start to be cut, Hz (20 to 20000). Clamped below the running rate's Nyquist frequency when rendered.</param>
/// <param name="Slope">How steeply the highs are cut above the cutoff (default 12 dB per octave).</param>
/// <param name="LevelDropDecibels">How much quieter everything is through the barrier, dB (0 to 60; default 0).</param>
/// <param name="PanelResonanceHz">The centre of the panel resonance, Hz (20 to 4000), or 0 (the default) for none.</param>
/// <param name="PanelResonanceQ">How narrow the panel resonance is, centre frequency over bandwidth (0.3 to 10; default 1 - broad).</param>
/// <param name="PanelResonanceGainDecibels">How much the panel resonance boosts at its centre, dB (0 to 12; default 0 - none).</param>
public readonly record struct AcousticBarrier(
    float CutoffHz,
    AcousticBarrierSlope Slope = AcousticBarrierSlope.DecibelsPerOctave12,
    float LevelDropDecibels = 0f,
    float PanelResonanceHz = 0f,
    float PanelResonanceQ = 1f,
    float PanelResonanceGainDecibels = 0f)
{
    /// <summary>The largest level drop a barrier may have, dB.</summary>
    public const float MaximumLevelDropDecibels = 60f;

    /// <summary>The largest panel-resonance boost a barrier may have, dB.</summary>
    public const float MaximumPanelResonanceGainDecibels = 12f;

    /// <summary>Whether the barrier has a panel resonance (a centre frequency and a boost above 0 dB).</summary>
    public bool HasPanelResonance => PanelResonanceHz > 0f && PanelResonanceGainDecibels > 0f;

    /// <summary>The slope in dB per octave: 6, 12, 18 or 24.</summary>
    public int SlopeDecibelsPerOctave => 6 * (int)Slope;

    /// <summary>A copy with a panel resonance.</summary>
    /// <param name="frequencyHz">Its centre, Hz (20 to 4000).</param>
    /// <param name="q">Its sharpness (0.3 to 10).</param>
    /// <param name="gainDecibels">Its boost at the centre, dB (0 to 12).</param>
    /// <returns>The copy (checked when a location is created with it).</returns>
    public AcousticBarrier WithPanelResonance(float frequencyHz, float q, float gainDecibels) =>
        this with { PanelResonanceHz = frequencyHz, PanelResonanceQ = q, PanelResonanceGainDecibels = gainDecibels };

    internal void Validate(string name)
    {
        if (!(CutoffHz >= 20f && CutoffHz <= 20000f))
        {
            throw new ArgumentOutOfRangeException(name, CutoffHz, "A barrier's cutoff must be 20 to 20000 Hz.");
        }

        if (!Enum.IsDefined(Slope))
        {
            throw new ArgumentOutOfRangeException(name, Slope, "A barrier's slope must be 6, 12, 18 or 24 dB per octave.");
        }

        if (!(LevelDropDecibels >= 0f && LevelDropDecibels <= MaximumLevelDropDecibels))
        {
            throw new ArgumentOutOfRangeException(name, LevelDropDecibels, "A barrier's level drop must be 0 to 60 dB.");
        }

        if (!(PanelResonanceHz == 0f || (PanelResonanceHz >= 20f && PanelResonanceHz <= 4000f)))
        {
            throw new ArgumentOutOfRangeException(name, PanelResonanceHz, "A barrier's panel resonance must be 0 (none) or 20 to 4000 Hz.");
        }

        if (!(PanelResonanceQ >= 0.3f && PanelResonanceQ <= 10f))
        {
            throw new ArgumentOutOfRangeException(name, PanelResonanceQ, "A barrier's panel-resonance Q must be 0.3 to 10.");
        }

        if (!(PanelResonanceGainDecibels >= 0f && PanelResonanceGainDecibels <= MaximumPanelResonanceGainDecibels))
        {
            throw new ArgumentOutOfRangeException(name, PanelResonanceGainDecibels, "A barrier's panel-resonance gain must be 0 to 12 dB.");
        }
    }
}
