using System;
using System.Collections.Generic;
using CodeBrix.Audio.Engine.Acoustics;
using CodeBrix.Audio.Spatial;
using CodeBrix.Audio.Wave.SampleProviders;
using SpatialAudio.Sounds;

namespace SpatialAudio.Scenes;

/// <summary>
/// The heard-from-inside locations in turn - the sound outside, the listener inside something - each
/// as a before-and-after: a short sampler DRY, then speech-like, percussive and broadband material INSIDE.
/// </summary>
internal sealed class HeardInsideScene : SpatialSceneBase
{
    private const double DrySeconds = 2.6;
    private const double TailSeconds = 2.5;

    private readonly IReadOnlyList<AcousticLocation> locations = AcousticLocations.HeardFromInside;
    private SampleBuffer dryPart;
    private SampleBuffer insidePart;
    private SpatialEmitter emitter;
    private int index;
    private bool inside;
    private bool advancing = true;
    private double nextChange;
    private double clock;

    /// <inheritdoc />
    public override string Id => "heard-inside";

    /// <inheritdoc />
    public override string Title => "Heard inside - the sound outside, you inside something";

    /// <inheritdoc />
    public override string Description =>
        "The sixteen heard-from-inside locations in turn: the next room through a wall, a closed door, " +
        "a window, the neighbours through the ceiling, outside a club; inside a closed car, an aircraft " +
        "cabin, a ship's hull, a helmet; under blankets, in a tent, under a pillow, in a cupboard; in the " +
        "womb, inside an egg, head under water. For each: a two-second sampler (kick, hat, snare, two " +
        "syllables, a pluck, chirps) DRY, then inside the location the same sampler, the broadband " +
        "phrase, speech-like syllables and a drum pattern. Listen for what each barrier takes away (how " +
        "much of the highs, how much level), the boom some of them add, and the space you are in " +
        "reverberating the muffled sound - never the clear one.";

    /// <inheritdoc />
    public override double OfflineSeconds => locations.Count * StepSeconds;

    private double StepSeconds => DrySeconds + (insidePart?.Duration.TotalSeconds ?? 11.0) + TailSeconds;

    /// <inheritdoc />
    protected override void OnBegin(double startSeconds)
    {
        dryPart = SoundOr(HeardInsideSounds.Sampler());
        insidePart = SoundOr(HeardInsideSounds.Material());
        Space.MasterGain = LocationRenders.MasterGain;
        index = Math.Max(0, LocationScenes.IndexOf(locations, Context.LocationName));
        if (Context.LocationName != null && LocationScenes.IndexOf(locations, Context.LocationName) < 0)
        {
            Context.Log($"No heard-from-inside location is called '{Context.LocationName}'; starting at {locations[0].Name}.");
        }

        AddKey('n', "next location (straight inside)", () => Go(index + 1, inside: true));
        AddKey('b', "previous location (straight inside)", () => Go(index - 1, inside: true));
        AddKey('d', "dry / inside (the same location)", () => Go(index, !inside));
        AddKey(' ', "stop / start stepping through", () =>
        {
            advancing = !advancing;
            return advancing ? "stepping through" : "staying here";
        });
        AddGainKeys();
        AddStep(0.0, $"{locations[index].Name}: dry, then inside; a new location every {StepSeconds:F0} s, as listed below", () => { });
        Context.Log(Go(index, inside: false, startSeconds));
    }

    /// <inheritdoc />
    protected override void OnUpdate(double nowSeconds)
    {
        clock = nowSeconds;
        if (!advancing || nowSeconds < nextChange)
        {
            return;
        }

        Context.Log($"{nowSeconds,6:F1} s  " + (inside ? Go(index + 1, inside: false, nowSeconds) : Go(index, inside: true, nowSeconds)));
    }

    private string Go(int to, bool inside) => Go(to, inside, clock);

    // Starts the dry sampler or the material inside a location, with a fresh emitter (so the sound starts
    // at its beginning and the location applies from the first sample, with no crossfade); the next step
    // is timed from now.
    private string Go(int to, bool inside, double now)
    {
        clock = now;
        index = ((to % locations.Count) + locations.Count) % locations.Count;
        this.inside = inside;
        var location = locations[index];
        emitter?.Remove(0.02);
        emitter = Space.AddEmitter(inside ? insidePart : dryPart, new SpatialEmitterOptions
        {
            Position = LocationScenes.PlaceFor(location),
            Gain = LocationScenes.GainFor(location),
            Location = inside ? location : AcousticLocation.None,
            RemoveWhenSourceEnds = true,
        });
        nextChange = now + (inside ? insidePart.Duration.TotalSeconds + TailSeconds : DrySeconds);

        var barrier = location.Barrier.Value;
        return inside
            ? $"{location.Name} - inside: barrier {barrier.CutoffHz:F0} Hz, {barrier.SlopeDecibelsPerOctave} dB/octave, -{barrier.LevelDropDecibels:F0} dB" +
              (barrier.HasPanelResonance ? $", panel {barrier.PanelResonanceHz:F0} Hz +{barrier.PanelResonanceGainDecibels:F0} dB" : "") +
              $"; space decay {location.DecayTimes.Mid:F2} s"
            : $"{location.Name} - DRY first";
    }
}
