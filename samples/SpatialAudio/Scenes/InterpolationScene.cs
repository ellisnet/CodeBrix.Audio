using System;
using System.Collections.Generic;
using CodeBrix.Audio.Wave.SampleProviders;
using SpatialAudio.Sounds;

namespace SpatialAudio.Scenes;

/// <summary>
/// Catmull-Rom against windowed-sinc interpolation, on the material that shows the difference: a
/// bright, buzzy tone transposed up by as much as two octaves, as an arpeggio and as a slow glide.
/// </summary>
internal sealed class InterpolationScene : Scene
{
    // One phrase: an arpeggio up two octaves and back, then a glide up two octaves and back.
    private static readonly int[] Arpeggio = [0, 4, 7, 12, 16, 19, 24, 19, 16, 12, 7, 4, 0];
    private const int ArpeggioNotes = 13;
    private const double NoteSeconds = 0.25;
    private const double NoteSounding = 0.21;
    private const double GlideStart = ArpeggioNotes * NoteSeconds + 0.5;
    private const double GlideSeconds = 6.0;
    private const double PhraseSeconds = GlideStart + GlideSeconds + 0.75;
    private const double GlideSemitones = 24.0;

    private readonly SamplePlaybackOptions noteOptions = new SamplePlaybackOptions();
    private readonly List<(double At, SamplePlaybackHandle Handle)> pendingStops = new List<(double, SamplePlaybackHandle)>();
    private SampleBuffer sound;
    private SampleInterpolation mode = SampleInterpolation.CatmullRom;
    private SampleInterpolation phraseMode;
    private double phraseStart;
    private int nextNote;
    private bool glideStarted;
    private SamplePlaybackHandle glide;

    /// <inheritdoc />
    public override string Id => "interpolation";

    /// <inheritdoc />
    public override string Title => "Interpolation: Catmull-Rom against windowed sinc";

    /// <inheritdoc />
    public override string Description =>
        "A bright 441 Hz tone with every harmonic up to 20 kHz, transposed up to two octaves: an " +
        "arpeggio, then a slow glide up and back. Catmull-Rom (the default) lets the top harmonics " +
        "fold back when transposed up - listen for faint whistles that move AGAINST the pitch during " +
        "the glide, and a grainy edge on the high notes. Windowed sinc filters them out. Each phrase " +
        "says which mode it uses.";

    /// <inheritdoc />
    public override double OfflineSeconds => 4 * PhraseSeconds;

    /// <inheritdoc />
    public override void Update(double nowSeconds)
    {
        double horizon = nowSeconds + Context.LookaheadSeconds;

        // A new phrase takes the mode chosen most recently.
        while (phraseStart + PhraseSeconds <= horizon && nextNote >= Arpeggio.Length && glideStarted && !glide.IsPlaying && pendingStops.Count == 0)
        {
            phraseStart += PhraseSeconds;
            nextNote = 0;
            glideStarted = false;
            phraseMode = mode;
            Context.Log($"  phrase at {phraseStart:F2} s: {Describe(phraseMode)}");
        }

        while (nextNote < Arpeggio.Length && phraseStart + nextNote * NoteSeconds < horizon)
        {
            double at = phraseStart + nextNote * NoteSeconds;
            noteOptions.Rate = PitchRatio.FromSemitones(Arpeggio[nextNote]);
            noteOptions.Interpolation = phraseMode;
            noteOptions.DelaySeconds = Math.Max(0.0, at - nowSeconds);
            var handle = Context.Pool.Play(sound, noteOptions);
            pendingStops.Add((at + NoteSounding, handle));
            nextNote++;
        }

        double glideAt = phraseStart + GlideStart;
        if (!glideStarted && glideAt < horizon)
        {
            noteOptions.Rate = 1.0;
            noteOptions.Interpolation = phraseMode;
            noteOptions.DelaySeconds = Math.Max(0.0, glideAt - nowSeconds);
            glide = Context.Pool.Play(sound, noteOptions);
            pendingStops.Add((glideAt + GlideSeconds, glide));
            glideStarted = true;
        }

        if (glideStarted && nowSeconds >= glideAt && nowSeconds < glideAt + GlideSeconds)
        {
            double u = (nowSeconds - glideAt) / GlideSeconds;
            double semitones = GlideSemitones * (1.0 - Math.Abs(2.0 * u - 1.0));
            glide.SetRate(PitchRatio.FromSemitones(semitones));
        }

        for (int i = pendingStops.Count - 1; i >= 0; i--)
        {
            if (pendingStops[i].At <= nowSeconds)
            {
                pendingStops[i].Handle.Stop(0.02);
                pendingStops.RemoveAt(i);
            }
        }
    }

    /// <inheritdoc />
    protected override void OnBegin(double startSeconds)
    {
        sound = Context.UserSound ?? GeneratedSounds.BrightTone();
        noteOptions.Gain = 0.9f;
        noteOptions.Loop = true; // the notes are held by looping, and ended with a short fade
        noteOptions.FadeInSeconds = 0.005;
        phraseStart = startSeconds + 0.2;
        phraseMode = mode;
        Context.Log($"  phrase at {phraseStart:F2} s: {Describe(phraseMode)}");

        AddKey('i', "interpolation for the next phrase: Catmull-Rom / windowed sinc", () =>
        {
            mode = mode == SampleInterpolation.CatmullRom ? SampleInterpolation.WindowedSinc : SampleInterpolation.CatmullRom;
            return $"From the next phrase: {Describe(mode)}";
        });

        for (int pass = 0; pass < 4; pass++)
        {
            var passMode = pass % 2 == 0 ? SampleInterpolation.CatmullRom : SampleInterpolation.WindowedSinc;
            AddStep(pass * PhraseSeconds, $"Phrase {pass + 1}: {Describe(passMode)} (arpeggio, then a glide up two octaves and back)",
                () => mode = passMode);
        }
    }

    private static string Describe(SampleInterpolation interpolation) =>
        interpolation == SampleInterpolation.CatmullRom ? "Catmull-Rom (default)" : "windowed sinc (higher quality)";
}
