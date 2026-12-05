using System;
using System.IO;
using CodeBrix.Audio.Wave;
using CodeBrix.Audio.Synth;
using SilverAssertions;
using Xunit;

namespace CodeBrix.Audio.Tests.Synth;

/// <summary>
/// <see cref="Reverb"/>'s whole impulse response against Freeverb's published reference.
/// </summary>
/// <remarks>
/// The comb and all-pass reference cases that used to sit here tested the filters nested in this type;
/// those filters are now the one shared reverb's, in CodeBrix.Audio.Engine, and their reference tests
/// moved with them (CodeBrix.Audio.Engine.Tests, Acoustics/ReverbCombFilterTests and
/// ReverbAllPassFilterTests).
/// </remarks>
public class ReverbFreeverbTests
{
    [Fact]
    public void impulse_response()
    {
        var length = 44100;

        var expectedLeft = new float[length];
        var expectedRight = new float[length];

        using (var reader = new WaveFileReader(Path.Combine(SynthTestAssets.ReferenceDataDirectory, "Freeverb", "freeverb_default_ir.wav")))
        {
            for (var t = 0; t < length; t++)
            {
                var frame = reader.ReadNextSampleFrame();
                expectedLeft[t] = frame[0];
                expectedRight[t] = frame[1];
            }
        }

        var reverb = new Reverb(44100);

        var input = new float[length];
        input[0] = reverb.InputGain;

        var actualLeft = new float[length];
        var actualRight = new float[length];

        reverb.Process(input, actualLeft, actualRight);

        for (var t = 0; t < length; t++)
        {
            actualLeft[t].ShouldBeApproximately(expectedLeft[t], 1.0E-3);
            actualRight[t].ShouldBeApproximately(expectedRight[t], 1.0E-3);
        }
    }
}
