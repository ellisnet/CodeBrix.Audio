using System;
using CodeBrix.Audio.Synth;
using CodeBrix.Audio.Synth.DecentSampler;
using CodeBrix.Audio.Tests.Frozen;
using CodeBrix.Audio.Tests.Synth.DecentSampler.Effects;
using CodeBrix.Audio.Tests.Synth.DecentSampler.Engine;
using SilverAssertions;
using Xunit;

namespace CodeBrix.Audio.Tests.Synth;

/// <summary>
/// End-to-end fences on the reverb's users in this package - the SoundFont synthesizer's reverb send,
/// the Decent Sampler reverb effect and the Decent Sampler convolution effect - pinned before the two
/// Freeverbs and the convolution became one shared implementation.
/// </summary>
/// <remarks>
/// <para>
/// A frozen copy cannot be injected into a synthesizer, so these hold the renders to values taken from
/// the code as it stood before the merge, with the cross-platform tolerance of
/// <see cref="PinnedRender"/> (the synthesizers reach the platform's maths library, so bits cannot be
/// pinned across operating systems). The strict same-machine fences are the frozen-copy tests
/// (ReverbFrozenCopyTests, DecentSamplerConvolutionEffectFrozenCopyTests); the Decent Sampler reverb
/// effect also gets one here, against a mirror of its arithmetic run on the frozen reverb.
/// </para>
/// <para>
/// Each render is arranged so the reverb or the convolution carries most of what is pinned: a loud
/// send and a long tail after the notes stop.
/// </para>
/// </remarks>
public class ReverbUsersPinnedRenderTests
{
    private const int Rate = 44100;

    [Fact]
    public void the_soundfont_synthesizer_reverb_send_renders_what_it_always_did()
    {
        //Arrange + Act
        var (left, right) = SoundFontRender();

        //Assert
        PinnedRender.ShouldStillRender(left, SoundFontStride, SoundFontLeft);
        PinnedRender.ShouldStillRender(right, SoundFontStride, SoundFontRight);
        PinnedRender.Sum(left).Should().BeApproximately(SoundFontSumLeft, PinnedRender.SumTolerance);
        PinnedRender.Sum(right).Should().BeApproximately(SoundFontSumRight, PinnedRender.SumTolerance);
    }

    [Fact]
    public void the_decent_sampler_reverb_effect_renders_what_it_always_did()
    {
        //Arrange + Act
        var (left, right) = ReverbEffectRender();

        //Assert
        PinnedRender.ShouldStillRender(left, ReverbEffectStride, ReverbEffectLeft);
        PinnedRender.ShouldStillRender(right, ReverbEffectStride, ReverbEffectRight);
        PinnedRender.Sum(left).Should().BeApproximately(ReverbEffectSumLeft, PinnedRender.SumTolerance);
        PinnedRender.Sum(right).Should().BeApproximately(ReverbEffectSumRight, PinnedRender.SumTolerance);
    }

    [Fact]
    public void the_decent_sampler_reverb_effect_renders_the_bits_of_its_arithmetic_on_the_frozen_reverb()
    {
        //Arrange - the effect's own arithmetic (DecentSamplerReverbEffect.ProcessCore), written out
        // again around the frozen pre-merge reverb.
        var input = ReverbEffectInput();
        var frozen = new FrozenReverb(Rate) { Width = 1f, Wet = 1f / 3f };
        frozen.RoomSize = 0.8f;
        frozen.Damp = (float)(0.3 * (0.375 / 0.4));
        var expectedLeft = (float[])input.Clone();
        var expectedRight = (float[])input.Clone();
        var mono = new float[DecentSamplerEffectHarness.BlockSize];
        var wetLeft = new float[DecentSamplerEffectHarness.BlockSize];
        var wetRight = new float[DecentSamplerEffectHarness.BlockSize];
        var wet = 0.7f * 3f;

        for (var offset = 0; offset < input.Length; offset += DecentSamplerEffectHarness.BlockSize)
        {
            var count = Math.Min(DecentSamplerEffectHarness.BlockSize, input.Length - offset);
            var gain = frozen.InputGain;

            for (var i = 0; i < DecentSamplerEffectHarness.BlockSize; i++)
            {
                var l = i < count ? expectedLeft[offset + i] : 0f;
                var r = i < count ? expectedRight[offset + i] : 0f;
                mono[i] = (l + r) * 0.5f * gain;
            }

            frozen.Process(mono, wetLeft, wetRight, DecentSamplerEffectHarness.BlockSize);

            for (var i = 0; i < count; i++)
            {
                expectedLeft[offset + i] += wetLeft[i] * wet;
                expectedRight[offset + i] += wetRight[i] * wet;
            }
        }

        //Act
        var (left, right) = ReverbEffectRender();

        //Assert
        FenceSignals.ShouldBeBitIdentical(left, expectedLeft, "the reverb effect's left output");
        FenceSignals.ShouldBeBitIdentical(right, expectedRight, "the reverb effect's right output");
    }

    [Fact]
    public void the_decent_sampler_convolution_effect_renders_what_it_always_did()
    {
        //Arrange + Act
        var (left, right) = ConvolutionRender();

        //Assert
        PinnedRender.ShouldStillRender(left, ConvolutionStride, ConvolutionLeft);
        PinnedRender.ShouldStillRender(right, ConvolutionStride, ConvolutionRight);
        PinnedRender.Sum(left).Should().BeApproximately(ConvolutionSumLeft, PinnedRender.SumTolerance);
        PinnedRender.Sum(right).Should().BeApproximately(ConvolutionSumRight, PinnedRender.SumTolerance);
    }

    /// <summary>
    /// A loud chord with the reverb send fully up, held a quarter second and then left to ring for a
    /// second: most of the render is reverb tail.
    /// </summary>
    internal static (float[] Left, float[] Right) SoundFontRender()
    {
        var soundFont = SynthTestAssets.LoadSoundFont(SynthTestAssets.TestSoundFontName);
        var synthesizer = new SoundFontSynthesizer(soundFont, Rate);
        synthesizer.ProcessMidiMessage(0, 0xB0, 91, 127);
        synthesizer.NoteOn(0, 60, 110);
        synthesizer.NoteOn(0, 64, 110);
        synthesizer.NoteOn(0, 67, 110);

        var held = (new float[Rate / 4], new float[Rate / 4]);
        synthesizer.Render(held.Item1, held.Item2);

        synthesizer.NoteOff(0, 60);
        synthesizer.NoteOff(0, 64);
        synthesizer.NoteOff(0, 67);

        var tail = (new float[Rate], new float[Rate]);
        synthesizer.Render(tail.Item1, tail.Item2);

        return (Join(held.Item1, tail.Item1), Join(held.Item2, tail.Item2));
    }

    /// <summary>A second of music then half a second of silence through the reverb effect.</summary>
    internal static (float[] Left, float[] Right) ReverbEffectRender()
    {
        var (effect, _) = DecentSamplerEffectHarness.Build(
            "<effect type=\"reverb\" roomSize=\"0.8\" damping=\"0.3\" wetLevel=\"0.7\" />");

        return DecentSamplerEffectHarness.Run(effect, ReverbEffectInput());
    }

    /// <summary>
    /// A held note through an instrument whose chain convolves with a stereo, several-partition
    /// impulse response, then the ring-out.
    /// </summary>
    internal static (float[] Left, float[] Right) ConvolutionRender()
    {
        using var fixtures = DecentSamplerEngineFixtures.Create();
        fixtures.WriteSineWav("Samples/tone.wav", 330.0, 0.5f, 44100);
        fixtures.WriteStereoImpulseWav("Samples/ir.wav", DecayingNoise(9000, 31), DecayingNoise(7000, 32));

        using var instrument = fixtures.LoadPreset("""
            <DecentSampler>
              <groups>
                <group ampVelTrack="0">
                  <sample path="Samples/tone.wav" rootNote="60" loNote="0" hiNote="127" />
                </group>
              </groups>
              <effects>
                <effect type="convolution" mix="0.6" irFile="Samples/ir.wav" />
              </effects>
            </DecentSampler>
            """);

        var synthesizer = DecentSamplerRenderProbe.Synthesizer(instrument);
        synthesizer.NoteOn(0, 62, 100);
        var held = DecentSamplerRenderProbe.RenderSeconds(synthesizer, 0.3);
        synthesizer.NoteOff(0, 62);
        var tail = DecentSamplerRenderProbe.RenderSeconds(synthesizer, 0.4);

        return (Join(held.Left, tail.Left), Join(held.Right, tail.Right));
    }

    private static float[] ReverbEffectInput()
    {
        var music = FenceSignals.Music(Rate, Rate, 17);
        var input = new float[Rate * 3 / 2];
        Array.Copy(music, input, music.Length);
        return input;
    }

    private static float[] DecayingNoise(int length, int seed)
    {
        var random = new Random(seed);
        var samples = new float[length];

        for (var i = 0; i < length; i++)
        {
            samples[i] = (float)((random.NextDouble() * 2.0 - 1.0) * 0.3 * Math.Exp(-i / 1500.0));
        }

        return samples;
    }

    private static float[] Join(float[] first, float[] second)
    {
        var all = new float[first.Length + second.Length];
        Array.Copy(first, all, first.Length);
        Array.Copy(second, 0, all, first.Length, second.Length);
        return all;
    }

    // PINNED 2026-12-04 from the pre-merge code (Linux x64). See PinnedRender for why these are
    // tolerances rather than bits, and MAINTAINER-README "PINNED RENDERS AND THE PLATFORM MATHS LIBRARY"
    // before ever re-pinning one.
    private const int SoundFontStride = 2205;
    private static readonly double[] SoundFontLeft =
    [
        0, 0.0023864831309765577, 0.09768815338611603, 0.07984964549541473, -0.017407402396202087,
        0.07903186231851578, -0.11862283945083618, -0.026545140892267227, -0.04692405089735985,
        -0.03588368743658066, -0.017211660742759705, -0.03148221597075462, -0.01204985473304987,
        0.0006960197351872921, -0.017905492335557938, -0.0023417561315000057, 0.0010265076998621225,
        -0.004605558700859547, -0.002706618746742606, 0.00011064362479373813,
        -0.0010645337169989944, -0.00046985497465357184, -0.0008339054184034467,
        -0.00012279374641366303, 7.975059270393103E-05,
    ];
    private static readonly double[] SoundFontRight =
    [
        0, 0.014577498659491539, 0.13281230628490448, -0.00869019329547882, 0.07499091327190399,
        0.09453772008419037, -0.00039677321910858154, -0.08163435757160187, -0.005273550748825073,
        -0.030561693012714386, 0.04593288153409958, -0.0024726041592657566, 0.014792750589549541,
        0.0088585764169693, 0.006291582249104977, -0.007803452666848898, -0.0021300828084349632,
        -0.00862064491957426, -0.001228128094226122, -0.00025734869996085763, 0.0017553104553371668,
        0.0027535581029951572, 0.00038124725688248873, 4.848523531109095E-06,
        -0.00010182376718148589,
    ];
    private const double SoundFontSumLeft = 1.7906834639579756;
    private const double SoundFontSumRight = 1.7862830208614469;

    private const int ReverbEffectStride = 2646;
    private static readonly double[] ReverbEffectLeft =
    [
        7.067128171911463E-05, 0.3091042935848236, -0.08415181934833527, 0.1787763386964798,
        -0.2536196708679199, 0.1632668375968933, 0.06063565984368324, 0.2507808804512024,
        -0.2975558340549469, 0.12861356139183044, -0.3091033101081848, 0.19675156474113464,
        0.09635181725025177, 0.16594843566417694, 0.013481196016073227, -0.15659858286380768,
        0.23946160078048706, 0.15341167151927948, -0.09144937992095947, -0.06841716170310974,
        -0.034455008804798126, 0.05443194881081581, -0.002845366485416889, -0.03956519439816475,
        0.03307637199759483,
    ];
    private static readonly double[] ReverbEffectRight =
    [
        7.067128171911463E-05, 0.2818845212459564, -0.02475670725107193, 0.024663981050252914,
        -0.02673681080341339, 0.11620034277439117, -0.11111542582511902, 0.16033262014389038,
        -0.2252182960510254, 0.16555029153823853, 0.054744645953178406, 0.1285071074962616,
        -0.29496878385543823, 0.40264081954956055, 0.1263083517551422, 0.1042850911617279,
        -0.09993953257799149, 0.010194591246545315, -0.03159322962164879, -0.09234767407178879,
        -0.08507401496171951, -0.018970469012856483, 0.14285579323768616, 0.021445203572511673,
        -0.009910796768963337,
    ];
    private const double ReverbEffectSumLeft = 134.96105449219795;
    private const double ReverbEffectSumRight = 134.24499919532445;

    // The convolution pins were taken before the FFT's twiddle recurrence moved to double precision
    // (FastFourierTransformAccuracyTests); that fix moved this render by at most 8.9e-6 (peak 2.4), well
    // inside the tolerance, and left every Freeverb render above bit-identical.
    private const int ConvolutionStride = 1288;
    private static readonly double[] ConvolutionLeft =
    [
        8.046627186786282E-08, -0.804861843585968, -2.217956066131592, -1.3483350276947021,
        1.1699246168136597, 2.389598846435547, 0.8009610176086426, -1.711582064628601,
        -2.2251598834991455, -0.1424100250005722, 2.1062042713165283, 1.7338759899139404,
        -0.36035600304603577, -1.4204859733581543, -0.7132379412651062, 0.42079371213912964,
        0.6975720524787903, 0.19734808802604675, -0.2898251712322235, -0.3019690215587616,
        -0.02260797843337059, 0.1573926955461502, 0.10969360917806625, -0.018385443836450577,
    ];
    private static readonly double[] ConvolutionRight =
    [
        1.3858080194495415E-07, -0.7903727889060974, 0.0986521989107132, 1.2450087070465088,
        1.0073707103729248, -0.3922143578529358, -1.38575279712677, -0.7679928541183472,
        0.7457553148269653, 1.389290690422058, 0.41197386384010315, -0.9685096740722656,
        -1.1000396013259888, -0.08392219245433807, 0.6458660960197449, 0.4866069257259369,
        -0.07984426617622375, -0.34644320607185364, -0.1759614646434784, 0.09267934411764145,
        0.16254745423793793, 0.04983488470315933, -0.06008845567703247, -0.06409939378499985,
    ];
    private const double ConvolutionSumLeft = 5.2827442714711665;
    private const double ConvolutionSumRight = -28.69484584936872;
}
