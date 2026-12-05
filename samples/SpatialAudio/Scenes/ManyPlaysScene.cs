using System;
using CodeBrix.Audio.Wave.SampleProviders;
using SpatialAudio.Sounds;

namespace SpatialAudio.Scenes;

/// <summary>
/// Many plays at once: one plucked-string recording started over and over, each play at its own
/// pitch, until well over a hundred overlap - all reading the one shared buffer.
/// </summary>
internal sealed class ManyPlaysScene : Scene
{
    // A pentatonic set over two octaves, in semitones from the recording's own pitch.
    private static readonly int[] Scale = [-12, -10, -7, -5, -3, 0, 2, 4, 7, 9, 12, 14];

    private SampleBuffer sound;
    private readonly SamplePlaybackOptions options = new SamplePlaybackOptions();
    private Random random;
    private double nextPlay;
    private double perSecond = 4.0;
    private double lastReport;
    private int peakActive;

    /// <inheritdoc />
    public override string Id => "many";

    /// <inheritdoc />
    public override string Title => "Many simultaneous plays of one recording";

    /// <inheritdoc />
    public override string Description =>
        "A single plucked-string recording started again and again at notes of a pentatonic scale, " +
        "with a few cents of seeded detune, at a rising rate until well over a hundred plays " +
        "overlap. Every play reads the same buffer; finished voices are recycled. Listen for a " +
        "clean texture with no clicks, dropouts or stutter as the count climbs.";

    /// <inheritdoc />
    public override double OfflineSeconds => 22.0;

    /// <inheritdoc />
    public override void Update(double nowSeconds)
    {
        double horizon = nowSeconds + Context.LookaheadSeconds;
        while (nextPlay < horizon)
        {
            options.Rate = PitchRatio.FromSemitones(Scale[random.Next(Scale.Length)]);
            options.Gain = GainForDensity();
            options.DelaySeconds = Math.Max(0.0, nextPlay - nowSeconds);
            Context.Pool.Play(sound, options);

            // Evenly spaced on average, with jitter so it does not sound like a sequencer.
            nextPlay += (0.5 + random.NextDouble()) / perSecond;
        }

        peakActive = Math.Max(peakActive, Context.Pool.ActiveCount);
        if (nowSeconds - lastReport >= (Context.Offline ? 5.0 : 2.0))
        {
            Context.Log($"  ({nowSeconds - lastReport:F0} s just gone: {Context.Pool.ActiveCount} plays sounding at its end, peak {peakActive}, dropped {Context.Pool.DroppedPlayCount})");
            lastReport = nowSeconds;
            peakActive = 0;
        }
    }

    /// <inheritdoc />
    protected override void OnBegin(double startSeconds)
    {
        sound = Context.UserSound ?? GeneratedSounds.Pluck();
        random = new Random(unchecked((int)Context.Seed));
        options.Variation = new PlaybackVariation(Context.Seed) { MinPitchCents = -6.0, MaxPitchCents = 6.0 };
        nextPlay = startSeconds + 0.2;
        lastReport = startSeconds;

        AddKey('+', "more plays per second", () => SetRate(perSecond * 1.5));
        AddKey('-', "fewer plays per second", () => SetRate(perSecond / 1.5));
        AddKey('s', "stop everything (fade)", () => { Context.Pool.StopAll(0.3); return "Stopped all plays"; });
        AddKey('i', "interpolation Catmull-Rom / windowed sinc", ToggleInterpolation);

        AddStep(0.0, "4 plays per second (about 6 overlapping)", () => SetRate(4.0));
        AddStep(5.0, "16 plays per second (about 25 overlapping)", () => SetRate(16.0));
        AddStep(10.0, "48 plays per second (about 70 overlapping)", () => SetRate(48.0));
        AddStep(15.0, "120 plays per second (about 180 overlapping)", () => SetRate(120.0));
        AddStep(20.0, "Stop everything with a 0.3 s fade", () => { SetRate(0.01); nextPlay = double.MaxValue; Context.Pool.StopAll(0.3); });
    }

    // Plays overlap for about the length of the recording, so keep their sum near a steady level.
    private float GainForDensity()
    {
        double overlapping = Math.Max(1.0, perSecond * sound.Duration.TotalSeconds * 0.6);
        return (float)(0.6 / Math.Sqrt(overlapping));
    }

    private string SetRate(double plays)
    {
        perSecond = Math.Clamp(plays, 0.01, 400.0);
        return $"{perSecond:F1} plays per second";
    }

    private string ToggleInterpolation()
    {
        options.Interpolation = options.Interpolation == SampleInterpolation.CatmullRom
            ? SampleInterpolation.WindowedSinc
            : SampleInterpolation.CatmullRom;
        return $"Interpolation: {options.Interpolation}";
    }
}
