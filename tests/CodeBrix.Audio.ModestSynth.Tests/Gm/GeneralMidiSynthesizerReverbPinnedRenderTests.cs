using System;
using CodeBrix.Audio.Midi;
using SilverAssertions;
using Xunit;

namespace CodeBrix.Audio.ModestSynth.Tests.Gm;

/// <summary>
/// The end-to-end fence on the General MIDI synthesizer's reverb send, pinned before CodeBrix.Audio's
/// two Freeverbs became one shared implementation.
/// </summary>
/// <remarks>
/// The reverb cannot be swapped for a frozen copy inside the synthesizer, so the render is held to
/// values taken from the code as it stood before the merge. The synthesizer reaches the platform's
/// maths library, so those are held with the same cross-platform tolerances CodeBrix.Audio.Tests'
/// PinnedRender uses (1e-4 a sample, 1e-3 on the sum) rather than as bits; see MAINTAINER-README,
/// "PINNED RENDERS AND THE PLATFORM MATHS LIBRARY". The strict same-machine fence on the reverb itself
/// is CodeBrix.Audio.Tests' ReverbFrozenCopyTests. The render is a loud chord with the reverb send fully
/// up, left to ring, so most of what is pinned is reverb.
/// </remarks>
public class GeneralMidiSynthesizerReverbPinnedRenderTests
{
    private const double SampleTolerance = 1e-4;
    private const double SumTolerance = 1e-3;

    [Fact]
    public void the_reverb_send_renders_what_it_always_did()
    {
        //Arrange + Act
        var (left, right) = Render();

        //Assert
        ShouldStillRender(left, Stride, PinnedLeft);
        ShouldStillRender(right, Stride, PinnedRight);
        Sum(left).Should().BeApproximately(SumLeft, SumTolerance);
        Sum(right).Should().BeApproximately(SumRight, SumTolerance);
    }

    /// <summary>A piano chord and a pad note with CC 91 at full, held, then the ring-out.</summary>
    /// <returns>The whole render.</returns>
    internal static (float[] Left, float[] Right) Render()
    {
        GeneralMidiSynthesizer synthesizer = GmProbe.Build();
        synthesizer.ProcessMidiMessage(0, 0xB0, 91, 127);
        synthesizer.ProcessMidiMessage(1, 0xC0, (int)GeneralMidiProgram.StringEnsemble1, 0);
        synthesizer.ProcessMidiMessage(1, 0xB0, 91, 127);

        synthesizer.NoteOn(1, 60, 110);
        synthesizer.NoteOn(1, 64, 110);
        synthesizer.NoteOn(1, 67, 110);
        synthesizer.NoteOn(2, 48, 90);
        var (heldLeft, heldRight) = GmProbe.Render(synthesizer, 0.3);

        synthesizer.NoteOff(1, 60);
        synthesizer.NoteOff(1, 64);
        synthesizer.NoteOff(1, 67);
        synthesizer.NoteOff(2, 48);
        var (tailLeft, tailRight) = GmProbe.Render(synthesizer, 1.0);

        return (Join(heldLeft, tailLeft), Join(heldRight, tailRight));
    }

    internal static double Sum(float[] samples)
    {
        double total = 0.0;

        foreach (float sample in samples)
        {
            total += sample;
        }

        return total;
    }

    private static void ShouldStillRender(float[] render, int stride, double[] reference)
    {
        render.Length.Should().BeGreaterThanOrEqualTo((reference.Length - 1) * stride + 1);

        for (int index = 0; index < reference.Length; index++)
        {
            int frame = index * stride;

            ((double)render[frame]).Should().BeApproximately(
                reference[index], SampleTolerance, "frame {0} must still render what it always did", frame);
        }
    }

    private static float[] Join(float[] first, float[] second)
    {
        float[] all = new float[first.Length + second.Length];
        Array.Copy(first, all, first.Length);
        Array.Copy(second, 0, all, first.Length, second.Length);
        return all;
    }

    // PINNED 2026-12-04 from the pre-merge code (Linux x64).
    private const int Stride = 2300;
    private static readonly double[] PinnedLeft =
    [
        7.088997904247663E-07, 0.3102952241897583, 0.4404854476451874, 0.0882992148399353,
        0.6861801743507385, -0.47628962993621826, -0.07319223880767822, 0.08547806739807129,
        -0.017039431259036064, -0.05583583563566208, 0.024019137024879456, 0.012531313113868237,
        -0.017616279423236847, -0.05107126757502556, 0.03286541998386383, 0.010639259591698647,
        0.006876525469124317, -0.013371302746236324, 0.00445526372641325, -0.0016656131483614445,
        0.004333553370088339, -0.0037765635643154383, -0.001283547142520547, 0.0005047541344538331,
        0.0005491395713761449, -0.0003581829369068146, -2.073412179015577E-05,
        0.0015355467330664396,
    ];
    private static readonly double[] PinnedRight =
    [
        4.795144832314691E-07, 0.3249199688434601, 0.4126293957233429, -0.20048710703849792,
        0.36957472562789917, -0.0560455322265625, 0.08493180572986603, -0.15397362411022186,
        0.02979513630270958, 0.0011122021824121475, 0.06354918330907822, 0.01640487089753151,
        -0.08511866629123688, 0.035620253533124924, -0.01004350371658802, 0.008867859840393066,
        -0.003130183555185795, 0.00790812261402607, 0.0010039126500487328, -0.0068728188052773476,
        0.009473136626183987, -0.005416849162429571, 0.0006644523236900568, 0.0007162024267017841,
        0.0045144446194171906, -0.000975155970081687, 0.00023599642736371607, 0.001593325985595584,
    ];
    private const double SumLeft = -1.4497972854337036;
    private const double SumRight = -1.4323122032999436;
}
