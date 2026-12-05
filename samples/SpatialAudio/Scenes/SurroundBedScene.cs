using System;
using System.Numerics;
using CodeBrix.Audio.Engine.Components;
using CodeBrix.Audio.Spatial;
using CodeBrix.Audio.Wave;
using CodeBrix.Audio.Wave.SampleProviders;
using SpatialAudio.Sounds;

namespace SpatialAudio.Scenes;

/// <summary>A 5.1 bed made in code, heard on headphones through virtual speakers, with head tracking.</summary>
internal sealed class SurroundBedScene : SpatialSceneBase
{
    private static readonly int[] WalkOrder = [0, 2, 1, 5, 4]; // L, C, R, Rs, Ls

    private VirtualSurroundSampleProvider virtualSurround;
    private BedSource bed;
    private bool walking = true;
    private bool tracking;
    private double yaw;
    private double last;
    private int model;

    /// <inheritdoc />
    public override string Id => "surround51";

    /// <inheritdoc />
    public override string Title => "5.1 bed to headphones - virtual speakers, with head tracking";

    /// <inheritdoc />
    public override string Description =>
        "Surround to headphones: a 5.1 bed made in code - a plucked phrase, chirps, a rattle, footsteps, an " +
        "engine and a low rumble on the LFE - rendered as virtual speakers at the standard angles (L -30, " +
        "R +30, C 0, Ls -110, Rs +110 degrees) through the head model, with the LFE mixed to both ears. First " +
        "one sound walks round the speakers in turn (L, C, R, Rs, Ls); then every channel plays; then head " +
        "tracking turns on and the head turns left, so the virtual speakers stay fixed in the room and swing " +
        "round the other way; then tracking off again.";

    /// <inheritdoc />
    public override double OfflineSeconds => 34.0;

    /// <inheritdoc />
    public override ISampleProvider CreateOutput() => virtualSurround;

    /// <inheritdoc />
    protected override void OnBegin(double startSeconds)
    {
        last = startSeconds;
        int rate = Context.SampleRate;
        bed = new BedSource(rate,
            Loop(SoundOr(GeneratedSounds.Chirps()), rate),
            Loop(SoundOr(GeneratedSounds.Rattle()), rate),
            Loop(SoundOr(GeneratedSounds.Phrase()), rate),
            Loop(SoundOr(GeneratedSounds.Engine()), rate),
            Loop(SoundOr(GeneratedSounds.FootstepEvery(0.5)), rate),
            Loop(SoundOr(GeneratedSounds.Engine()), rate));
        bed.Gains = [0f, 0f, 0f, 0f, 0f, 0f];
        virtualSurround = new VirtualSurroundSampleProvider(bed, new VirtualSurroundOptions
        {
            Layout = SpeakerLayout.Surround51,
            Hrtf = Context.HrtfModels?[0],
        });

        AddKey('a', "all channels / walk round", () => (walking = !walking) ? "walking round the speakers" : "all channels");
        AddKey('t', "head tracking on/off", () => (tracking = !tracking) ? "head tracking on (the head turns)" : "head tracking off");
        AddKey('m', "next head model", () => NextModel(ref model, m => virtualSurround.Hrtf = m));

        AddStep(0.0, "One sound walking round the virtual speakers: L, C, R, Rs, Ls (3 s each)", () => { });
        AddStep(15.0, "Every channel at once, LFE included", () => walking = false);
        AddStep(20.0, "Head tracking on: the head turns left, the speakers stay in the room", () => tracking = true);
        AddStep(30.0, "Head tracking off: the speakers return to the head", () => tracking = false);
    }

    /// <inheritdoc />
    protected override void OnUpdate(double nowSeconds)
    {
        if (walking)
        {
            int step = (int)(nowSeconds / 3.0) % WalkOrder.Length;
            for (int ch = 0; ch < 6; ch++)
            {
                bed.Gains[ch] = ch == WalkOrder[step] ? 0.5f : 0f;
            }
        }
        else
        {
            bed.Gains = [0.35f, 0.3f, 0.35f, 0.5f, 0.3f, 0.15f];
        }

        if (tracking)
        {
            yaw += 30.0 * (nowSeconds - last);
        }
        last = nowSeconds;
        virtualSurround.ListenerOrientation = tracking
            ? Quaternion.CreateFromYawPitchRoll((float)(yaw * Math.PI / 180.0), 0f, 0f)
            : Quaternion.Identity;
    }

    private static SamplePlayback Loop(SampleBuffer sound, int rate) =>
        new SamplePlayback(sound, rate, new SamplePlaybackOptions { Loop = true });

    // Six mono sources interleaved into a 5.1 stream (L, R, C, LFE, Ls, Rs), each with a gain the scene
    // sets as it goes (a new array each time, so the audio thread never sees half a change).
    private sealed class BedSource : ISampleProvider
    {
        private readonly ISampleProvider[] channels;
        private float[] scratch = new float[4096];

        public BedSource(int rate, params ISampleProvider[] channels)
        {
            this.channels = channels;
            WaveFormat = WaveFormat.CreateIeeeFloatWaveFormat(rate, channels.Length);
        }

        public float[] Gains { get; set; }

        public WaveFormat WaveFormat { get; }

        public int Read(Span<float> buffer)
        {
            int n = channels.Length;
            int frames = buffer.Length / n;
            if (scratch.Length < frames)
            {
                scratch = new float[frames];
            }
            var gains = Gains;
            for (int ch = 0; ch < n; ch++)
            {
                var part = scratch.AsSpan(0, frames);
                part.Clear();
                channels[ch].Read(part);
                float g = gains[ch];
                for (int f = 0; f < frames; f++)
                {
                    buffer[f * n + ch] = part[f] * g;
                }
            }
            return frames * n;
        }
    }
}
