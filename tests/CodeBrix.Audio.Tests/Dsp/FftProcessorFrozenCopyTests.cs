using System;
using CodeBrix.Audio.Dsp;
using CodeBrix.Audio.Tests.Frozen;
using SilverAssertions;
using Xunit;

namespace CodeBrix.Audio.Tests.Dsp;

/// <summary>
/// The bit-identity fence for the move of the transform core into CodeBrix.Audio.Engine: the live
/// public <see cref="FftProcessor"/> and <see cref="FastFourierTransform"/> against frozen copies of
/// the code they held before it moved.
/// </summary>
/// <remarks>
/// The public types became fronts over the Engine's internal core so the shared partitioned
/// convolution could use the same transform without a second FFT. Every consumer - the Decent Sampler
/// convolution, the spectrum measurements, the sample player's tests - reaches the core through them,
/// so the fence demands the same BITS, same machine, at every size the code can be asked for. The frozen
/// transform carries the one later fix the live one got (the double-precision twiddle recurrence; see
/// FastFourierTransformAccuracyTests), so this stays a fence on the MOVE alone.
/// </remarks>
public class FftProcessorFrozenCopyTests
{
    [Theory]
    [InlineData(FftWindowType.None)]
    [InlineData(FftWindowType.Hann)]
    [InlineData(FftWindowType.Hamming)]
    [InlineData(FftWindowType.BlackmanHarris)]
    public void the_real_transforms_produce_the_frozen_copys_bits_at_every_size(FftWindowType window)
    {
        for (var m = 1; m <= 16; m++)
        {
            //Arrange
            var size = 1 << m;
            var live = new FftProcessor(size, window);
            var frozen = new FrozenFftProcessor(size, window);
            var samples = FenceSignals.Noise(size, m);
            var liveSpectrum = new Complex[size / 2 + 1];
            var frozenSpectrum = new Complex[size / 2 + 1];
            var liveBack = new float[size];
            var frozenBack = new float[size];

            //Act
            live.RealForward(samples, liveSpectrum);
            frozen.RealForward(samples, frozenSpectrum);
            live.RealInverse(liveSpectrum, liveBack);
            frozen.RealInverse(frozenSpectrum, frozenBack);

            //Assert
            live.FftSize.Should().Be(frozen.FftSize);
            live.SpectrumLength.Should().Be(frozen.SpectrumLength);
            FenceSignals.ShouldBeBitIdentical(Flatten(liveSpectrum), Flatten(frozenSpectrum), $"the {size}-point real forward");
            FenceSignals.ShouldBeBitIdentical(liveBack, frozenBack, $"the {size}-point real inverse");
        }
    }

    [Fact]
    public void the_complex_transforms_produce_the_frozen_copys_bits_at_every_size()
    {
        for (var m = 1; m <= 16; m++)
        {
            //Arrange
            var size = 1 << m;
            var live = new FftProcessor(size);
            var frozen = new FrozenFftProcessor(size);
            var liveData = Interleave(FenceSignals.Noise(size * 2, 100 + m));
            var frozenData = Interleave(FenceSignals.Noise(size * 2, 100 + m));

            //Act
            live.ComplexForward(liveData);
            frozen.ComplexForward(frozenData);
            var afterForwardLive = Flatten(liveData);
            var afterForwardFrozen = Flatten(frozenData);
            live.ComplexInverse(liveData);
            frozen.ComplexInverse(frozenData);

            //Assert
            FenceSignals.ShouldBeBitIdentical(afterForwardLive, afterForwardFrozen, $"the {size}-point complex forward");
            FenceSignals.ShouldBeBitIdentical(Flatten(liveData), Flatten(frozenData), $"the {size}-point complex inverse");
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void the_static_transform_produces_the_frozen_copys_bits_through_both_overloads(bool forward)
    {
        for (var m = 0; m <= 16; m++)
        {
            //Arrange - the span overload is also asked for a prefix of a longer buffer.
            var size = 1 << m;
            var noise = FenceSignals.Noise(size * 2 + 6, 200 + m);
            var liveArray = Interleave(noise);
            var liveSpan = Interleave(noise);
            var frozenData = Interleave(noise);

            //Act
            FastFourierTransform.FFT(forward, m, liveArray);
            FastFourierTransform.FFT(forward, m, liveSpan.AsSpan());
            FrozenFastFourierTransform.FFT(forward, m, frozenData);

            //Assert
            FenceSignals.ShouldBeBitIdentical(Flatten(liveArray), Flatten(frozenData), $"FFT({forward}, {m}, Complex[])");
            FenceSignals.ShouldBeBitIdentical(Flatten(liveSpan), Flatten(frozenData), $"FFT({forward}, {m}, Span<Complex>)");
        }
    }

    [Fact]
    public void the_window_functions_return_the_frozen_copys_values()
    {
        for (var n = 0; n < 64; n++)
        {
            //Act
            var hann = FastFourierTransform.HannWindow(n, 64);
            var hamming = FastFourierTransform.HammingWindow(n, 64);
            var blackman = FastFourierTransform.BlackmanHarrisWindow(n, 64);

            //Assert
            BitConverter.DoubleToInt64Bits(hann).Should().Be(BitConverter.DoubleToInt64Bits(FrozenFastFourierTransform.HannWindow(n, 64)));
            BitConverter.DoubleToInt64Bits(hamming).Should().Be(BitConverter.DoubleToInt64Bits(FrozenFastFourierTransform.HammingWindow(n, 64)));
            BitConverter.DoubleToInt64Bits(blackman).Should().Be(BitConverter.DoubleToInt64Bits(FrozenFastFourierTransform.BlackmanHarrisWindow(n, 64)));
        }
    }

    private static Complex[] Interleave(float[] values)
    {
        var data = new Complex[values.Length / 2];
        for (var i = 0; i < data.Length; i++)
        {
            data[i].X = values[2 * i];
            data[i].Y = values[2 * i + 1];
        }

        return data;
    }

    private static float[] Flatten(Complex[] data)
    {
        var values = new float[data.Length * 2];
        for (var i = 0; i < data.Length; i++)
        {
            values[2 * i] = data[i].X;
            values[2 * i + 1] = data[i].Y;
        }

        return values;
    }
}
