using System;
using System.Collections.Generic;
using System.Linq;
using CodeBrix.Audio.Engine.Acoustics;
using CodeBrix.Audio.Spatial;
using SpatialAudio.Sounds;

namespace SpatialAudio.Scenes;

/// <summary>The same phrase through every built-in acoustic location in turn.</summary>
internal sealed class LocationsTourScene : SpatialSceneBase
{
    private const double SecondsEach = 5.0;

    private readonly IReadOnlyList<AcousticLocation> locations = AcousticLocations.All;
    private SpatialEmitter emitter;
    private int index;
    private bool advancing = true;
    private double nextChange;

    /// <inheritdoc />
    public override string Id => "locations";

    /// <inheritdoc />
    public override string Title => "Locations - one phrase through every built-in place";

    /// <inheritdoc />
    public override string Description =>
        "A dry phrase (three plucks rising, two footsteps, a burst of chirps) ahead and a little to the " +
        "left - 2.5 m away, nearer (and quieter, so the direct sound stays as loud) in the small rooms - " +
        "played in every built-in acoustic location in " +
        "turn for five seconds each, at -6 dB overall: none (dry), " +
        "open field, forest, canyon, the rooms, the halls and churches, the caves and tunnels, the large " +
        "venues, under water, and then the sixteen heard-from-inside places (the sound outside, you " +
        "inside something - the next room through a wall, a closed car, under blankets, in the womb...; " +
        "press i to jump straight to them, or use the heard-inside scene). Each change crossfades over " +
        "a second (the old tail rings on). Listen for each place's size and character: the canyon's " +
        "distinct echoes, the bathroom's ring, the cathedral's long smooth tail, the car's closeness, the " +
        "muffled underwater sound, and what each barrier takes away.";

    /// <inheritdoc />
    public override double OfflineSeconds => AcousticLocations.All.Count * SecondsEach;

    /// <inheritdoc />
    protected override void OnBegin(double startSeconds)
    {
        emitter = AddLooping(SoundOr(GeneratedSounds.Phrase(SecondsEach)), new SpatialEmitterOptions
        {
            Position = LocationScenes.PlaceFor(locations[0]),
            Gain = LocationScenes.GainFor(locations[0]),
        });
        nextChange = startSeconds + SecondsEach;
        Space.Location = locations[0];
        int first = LocationScenes.IndexOf(locations, Context.LocationName);
        Space.MasterGain = LocationRenders.MasterGain;

        AddKey('n', "next location", () => Go(index + 1));
        AddKey('b', "previous location", () => Go(index - 1));
        AddKey('i', "jump to the heard-from-inside locations (sound outside, you inside)", () =>
            Go(LocationScenes.IndexOf(locations, AcousticLocations.HeardFromInside[0].Name)));
        AddKey(' ', "stop / start stepping through", () =>
        {
            advancing = !advancing;
            return advancing ? "stepping through" : "staying here";
        });
        AddKey('r', "reverb send up / down (0, 0.5, 1)", () =>
        {
            emitter.ReverbSend = emitter.ReverbSend >= 1f ? 0f : emitter.ReverbSend + 0.5f;
            return $"reverb send {emitter.ReverbSend:F1}";
        });
        AddGainKeys();
        AddStep(0.0, $"{locations[0].Name} (dry); then a new location every {SecondsEach:F0} s, as listed below", () => { });
        if (first > 0)
        {
            Context.Log(Go(first));
            nextChange = startSeconds + SecondsEach;
        }
    }

    /// <inheritdoc />
    protected override void OnUpdate(double nowSeconds)
    {
        if (advancing && nowSeconds >= nextChange)
        {
            Context.Log($"{nowSeconds,6:F1} s  {Go(index + 1)}");
        }
    }

    private string Go(int to)
    {
        index = ((to % locations.Count) + locations.Count) % locations.Count;
        nextChange += SecondsEach;
        var location = locations[index];
        Space.Location = location;
        emitter.Position = LocationScenes.PlaceFor(location);
        emitter.Gain = LocationScenes.GainFor(location);
        return location.Kind == AcousticLocationKind.None
            ? "None (dry)"
            : $"{location.Name}: decay {location.DecayTimes.Low:F2} / {location.DecayTimes.Mid:F2} / {location.DecayTimes.High:F2} s" +
              (location.Echoes.Count > 0 ? $", echoes at {string.Join(", ", location.Echoes.Select(e => $"{e.DelaySeconds:F2} s"))}" : "") +
              (location.Barrier is { } barrier
                  ? $", heard from inside: barrier {barrier.CutoffHz:F0} Hz {barrier.SlopeDecibelsPerOctave} dB/octave -{barrier.LevelDropDecibels:F0} dB"
                  : "");
    }
}
