using System;
using CodeBrix.Audio.Wave.SampleProviders;
using SpatialAudio.Sounds;

namespace SpatialAudio.Scenes;

/// <summary>
/// Footsteps: the same short recording repeated at a walking pace, first identically (which
/// sounds mechanical), then with seeded random variation of pitch, level and start point.
/// </summary>
internal sealed class FootstepsScene : Scene
{
    private const double DefaultPitchCents = 80.0;

    private SampleBuffer sound;
    private PlaybackVariation variation;
    private readonly SamplePlaybackOptions options = new SamplePlaybackOptions();
    private double nextStep;
    private double interval = 0.5;
    private double pitchCents = DefaultPitchCents;
    private bool varied = true;
    private bool leftFoot;

    /// <inheritdoc />
    public override string Id => "footsteps";

    /// <inheritdoc />
    public override string Title => "Footsteps - pitch-varied repeats of one recording";

    /// <inheritdoc />
    public override string Description =>
        "One footstep recording played at a walking pace. Without variation every step is identical " +
        "and the walk sounds like a machine; with it each step gets its own pitch (within a range of " +
        "cents), level (-4 to 0 dB) and start point (0 to 5 ms), drawn from a seeded generator. The " +
        "two feet sit 30 cents apart, as real ones rarely sound the same.";

    /// <inheritdoc />
    public override double OfflineSeconds => 24.0;

    /// <inheritdoc />
    public override void Update(double nowSeconds)
    {
        double horizon = nowSeconds + Context.LookaheadSeconds;
        while (nextStep < horizon)
        {
            leftFoot = !leftFoot;
            options.Rate = PitchRatio.FromCents(leftFoot ? -15.0 : 15.0);
            options.Variation = varied ? variation : null;
            options.DelaySeconds = Math.Max(0.0, nextStep - nowSeconds);
            Context.Pool.Play(sound, options);
            nextStep += interval;
        }
    }

    /// <inheritdoc />
    protected override void OnBegin(double startSeconds)
    {
        sound = Context.UserSound ?? GeneratedSounds.Footstep();
        variation = new PlaybackVariation(Context.Seed) { MinGainDb = -4.0, MaxStartOffsetSeconds = 0.005 };
        options.Gain = 0.8f;
        options.FadeInSeconds = 0.001; // a varied start point lands part-way into the sound
        nextStep = startSeconds + 0.2;
        ApplyPitchRange();

        AddKey('v', "variation on/off", () =>
        {
            varied = !varied;
            return varied ? $"Variation ON (pitch +/-{pitchCents:F0} cents, level -4..0 dB, start 0..5 ms)" : "Variation OFF: identical repeats";
        });
        AddKey('+', "wider pitch range", () => SetPitchRange(pitchCents + 20.0));
        AddKey('-', "narrower pitch range", () => SetPitchRange(pitchCents - 20.0));
        AddKey(']', "walk faster", () => SetInterval(interval * 0.85));
        AddKey('[', "walk slower", () => SetInterval(interval / 0.85));
        AddKey('i', "interpolation Catmull-Rom / windowed sinc", ToggleInterpolation);

        AddStep(0.0, "Variation OFF: every step identical (mechanical)", () => varied = false);
        AddStep(6.0, "Variation ON: pitch +/-80 cents, level -4..0 dB, start 0..5 ms", () => { varied = true; SetPitchRange(80.0); });
        AddStep(12.0, "Wider: pitch +/-250 cents (too much, for contrast)", () => SetPitchRange(250.0));
        AddStep(18.0, "Back to +/-80 cents, walking faster (0.32 s per step)", () => { SetPitchRange(80.0); SetInterval(0.32); });
    }

    private string SetPitchRange(double cents)
    {
        pitchCents = Math.Clamp(cents, 0.0, 1200.0);
        ApplyPitchRange();
        return $"Pitch variation +/-{pitchCents:F0} cents";
    }

    private void ApplyPitchRange()
    {
        variation.MinPitchCents = -pitchCents;
        variation.MaxPitchCents = pitchCents;
    }

    private string SetInterval(double seconds)
    {
        interval = Math.Clamp(seconds, 0.08, 2.0);
        return $"{interval:F2} s per step";
    }

    private string ToggleInterpolation()
    {
        options.Interpolation = options.Interpolation == SampleInterpolation.CatmullRom
            ? SampleInterpolation.WindowedSinc
            : SampleInterpolation.CatmullRom;
        return $"Interpolation: {options.Interpolation}";
    }
}
