using CodeBrix.Audio.Engine.Dsp;

namespace CodeBrix.Audio.Engine.Acoustics;

/// <summary>
/// An impulse response prepared for <see cref="PartitionedConvolver"/>: cut into block-length
/// partitions, each transformed once, with the transform's 1/N folded back in so the render path never
/// pays for it. Immutable once built, so it can be built off the audio thread and swapped in whole.
/// </summary>
internal sealed class ConvolutionImpulse
{
    private ConvolutionImpulse(int blockFrames, int partitions, FloatComplex[][] left, FloatComplex[][] right)
    {
        BlockFrames = blockFrames;
        Partitions = partitions;
        Left = left;
        Right = right;
    }

    /// <summary>The partition length - the convolver's block size - it was prepared for.</summary>
    public int BlockFrames { get; }

    /// <summary>How many partitions it occupies; its CPU cost is proportional to this.</summary>
    public int Partitions { get; }

    /// <summary>The left channel's partition spectra.</summary>
    public FloatComplex[][] Left { get; }

    /// <summary>The right channel's partition spectra - the very same arrays as <see cref="Left"/> for a mono response.</summary>
    public FloatComplex[][] Right { get; }

    /// <summary>
    /// Prepares a response. Pass the same array for both channels for a MONO response (it then drives
    /// both outputs from one set of spectra); two arrays give the true-stereo form, left to left and right
    /// to right. Both channels are cut to the left's partition count.
    /// </summary>
    /// <param name="left">The left channel (or the only one). Not empty.</param>
    /// <param name="right">The right channel, or <paramref name="left"/> itself.</param>
    /// <param name="blockFrames">The convolver's block size.</param>
    /// <returns>The prepared response.</returns>
    public static ConvolutionImpulse Prepare(float[] left, float[] right, int blockFrames)
    {
        var fftSize = PartitionedConvolver.FftSizeFor(blockFrames);
        var bins = fftSize / 2 + 1;
        var partitions = (left.Length + blockFrames - 1) / blockFrames;

        var leftSpectra = Partition(left, partitions, blockFrames, fftSize, bins);
        var rightSpectra = ReferenceEquals(left, right)
            ? leftSpectra
            : Partition(right, partitions, blockFrames, fftSize, bins);

        return new ConvolutionImpulse(blockFrames, partitions, leftSpectra, rightSpectra);
    }

    /// <summary>
    /// Resamples a response recorded at another rate, linearly - enough for an impulse response, whose
    /// error from this is far below the difference between one room recording and another.
    /// </summary>
    /// <param name="raw">The response at its recorded rate.</param>
    /// <param name="sourceRate">The recorded rate, in Hz.</param>
    /// <param name="sampleRate">The running rate, in Hz.</param>
    /// <returns><paramref name="raw"/> itself when the rates match, otherwise a new array.</returns>
    public static float[] Resample(float[] raw, int sourceRate, int sampleRate)
    {
        if (sourceRate == sampleRate)
        {
            return raw;
        }

        var ratio = (double)sampleRate / sourceRate;
        var length = Math.Max(1, (int)(raw.Length * ratio));
        var resampled = new float[length];

        for (var i = 0; i < length; i++)
        {
            var position = i / ratio;
            var index = (int)position;
            var fraction = (float)(position - index);
            var a = index < raw.Length ? raw[index] : 0f;
            var b = index + 1 < raw.Length ? raw[index + 1] : 0f;
            resampled[i] = a + (b - a) * fraction;
        }

        return resampled;
    }

    // The forward transform carries a 1/N scale, so the round trip through a spectrum product needs an N
    // back. Folding it into the impulse response spectra once means the render path never pays for it.
    private static FloatComplex[][] Partition(
        float[] impulse, int partitions, int blockFrames, int fftSize, int bins)
    {
        var fft = new RealFft(fftSize);
        var frame = new float[fftSize];
        var spectra = new FloatComplex[partitions][];

        for (var p = 0; p < partitions; p++)
        {
            Array.Clear(frame, 0, frame.Length);

            var start = p * blockFrames;
            var take = Math.Min(blockFrames, impulse.Length - start);
            if (take > 0)
            {
                Array.Copy(impulse, start, frame, 0, take);
            }

            var spectrum = new FloatComplex[bins];
            fft.Forward(frame, spectrum);

            for (var k = 0; k < bins; k++)
            {
                spectrum[k].X *= fftSize;
                spectrum[k].Y *= fftSize;
            }

            spectra[p] = spectrum;
        }

        return spectra;
    }
}

/// <summary>
/// Uniformly partitioned overlap-save convolution, stereo, with a wet/dry mix - the convolution mode of
/// the one reverb, and the engine of the Decent Sampler convolution effect.
/// </summary>
/// <remarks>
/// <para>
/// The partition length is the caller's block size, so the algorithm has ZERO latency when driven a
/// whole block at a time: each block of B new samples is transformed with the previous B (an N = 2B
/// overlap-save frame, N rounded up to a power of two), multiplied against every partition of the
/// response held in a frequency-domain delay line, and the last B samples of the inverse transform are
/// the output. A call shorter than a block is zero-padded to one.
/// </para>
/// <para>
/// Moved here verbatim from the Decent Sampler convolution effect when the reverb and the convolution
/// became one shared implementation; same bits (DecentSamplerConvolutionEffectFrozenCopyTests). DO NOT
/// TIDY THE ARITHMETIC. Allocates only in its constructor; <see cref="Process"/> allocates nothing.
/// </para>
/// </remarks>
internal sealed class PartitionedConvolver
{
    private readonly RealFft _fft;
    private readonly FloatComplex[] _blockSpectrum;
    private readonly FloatComplex[] _accumulator;
    private readonly float[] _transformed;
    private readonly float[] _historyLeft;
    private readonly float[] _historyRight;
    private readonly float[] _dryLeft;
    private readonly float[] _dryRight;

    private readonly FloatComplex[][] _delayLineLeft;
    private readonly FloatComplex[][] _delayLineRight;
    private int _delayLineHead;

    private readonly int _partitionCapacity;
    private readonly int _blockFrames;
    private readonly int _fftSize;
    private readonly int _bins;

    /// <summary>Creates a convolver.</summary>
    /// <param name="blockFrames">The block (and partition) length; at least 1.</param>
    /// <param name="partitionCapacity">
    /// How many partitions the frequency-domain delay line holds; a longer response is cut to it.
    /// </param>
    public PartitionedConvolver(int blockFrames, int partitionCapacity)
    {
        _blockFrames = blockFrames;
        _fftSize = FftSizeFor(blockFrames);
        _bins = _fftSize / 2 + 1;

        _fft = new RealFft(_fftSize);
        _blockSpectrum = new FloatComplex[_bins];
        _accumulator = new FloatComplex[_bins];
        _transformed = new float[_fftSize];
        _historyLeft = new float[_fftSize];
        _historyRight = new float[_fftSize];
        _dryLeft = new float[_blockFrames];
        _dryRight = new float[_blockFrames];

        _partitionCapacity = partitionCapacity;
        _delayLineLeft = NewDelayLine(partitionCapacity, _bins);
        _delayLineRight = NewDelayLine(partitionCapacity, _bins);
        _delayLineHead = 0;
    }

    /// <summary>The block (and partition) length.</summary>
    public int BlockFrames => _blockFrames;

    /// <summary>How many partitions the delay line holds.</summary>
    public int PartitionCapacity => _partitionCapacity;

    /// <summary>The transform size for a block length: the next power of two at or above twice it.</summary>
    /// <param name="blockFrames">The block length.</param>
    /// <returns>The transform size.</returns>
    public static int FftSizeFor(int blockFrames) => NextPowerOfTwo(blockFrames * 2);

    /// <summary>Clears the input history and the delay line, so no tail survives.</summary>
    public void Reset()
    {
        Array.Clear(_historyLeft, 0, _historyLeft.Length);
        Array.Clear(_historyRight, 0, _historyRight.Length);

        for (var i = 0; i < _delayLineLeft.Length; i++)
        {
            Array.Clear(_delayLineLeft[i], 0, _delayLineLeft[i].Length);
            Array.Clear(_delayLineRight[i], 0, _delayLineRight[i].Length);
        }

        _delayLineHead = 0;
    }

    /// <summary>
    /// Convolves <paramref name="frames"/> samples of both channels in place: each output is
    /// <c>dry * (1 - mix) + convolved * mix</c>.
    /// </summary>
    /// <param name="impulse">The prepared response; prepared for this convolver's block length.</param>
    /// <param name="left">The left channel.</param>
    /// <param name="right">The right channel.</param>
    /// <param name="frames">How many samples.</param>
    /// <param name="mix">The wet share, 0 to 1.</param>
    public void Process(ConvolutionImpulse impulse, float[] left, float[] right, int frames, float mix)
    {
        var offset = 0;
        while (offset < frames)
        {
            var take = Math.Min(_blockFrames, frames - offset);

            Array.Copy(left, offset, _dryLeft, 0, take);
            Array.Copy(right, offset, _dryRight, 0, take);

            if (take < _blockFrames)
            {
                Array.Clear(_dryLeft, take, _blockFrames - take);
                Array.Clear(_dryRight, take, _blockFrames - take);
            }

            ProcessOneBlock(impulse, left, right, offset, take, mix);

            offset += take;
        }
    }

    private void ProcessOneBlock(ConvolutionImpulse impulse, float[] left, float[] right, int offset, int frames, float mix)
    {
        var b = _blockFrames;

        SlideHistory(_historyLeft, _dryLeft, b);
        SlideHistory(_historyRight, _dryRight, b);

        var partitions = Math.Min(impulse.Partitions, _partitionCapacity);

        // The head advances first, so slot 0 always holds the newest transform.
        _delayLineHead = _delayLineHead == 0 ? _partitionCapacity - 1 : _delayLineHead - 1;

        _fft.Forward(_historyLeft, _blockSpectrum);
        Array.Copy(_blockSpectrum, _delayLineLeft[_delayLineHead], _bins);

        _fft.Forward(_historyRight, _blockSpectrum);
        Array.Copy(_blockSpectrum, _delayLineRight[_delayLineHead], _bins);

        Convolve(_delayLineLeft, impulse.Left, partitions);
        _fft.Inverse(_accumulator, _transformed);
        Blend(left, offset, frames, _dryLeft, b, mix);

        Convolve(_delayLineRight, impulse.Right, partitions);
        _fft.Inverse(_accumulator, _transformed);
        Blend(right, offset, frames, _dryRight, b, mix);
    }

    private void Convolve(FloatComplex[][] delayLine, FloatComplex[][] impulse, int partitions)
    {
        Array.Clear(_accumulator, 0, _bins);

        for (var p = 0; p < partitions; p++)
        {
            var slot = _delayLineHead + p;
            if (slot >= _partitionCapacity)
            {
                slot -= _partitionCapacity;
            }

            var x = delayLine[slot];
            var h = impulse[p];

            for (var k = 0; k < _bins; k++)
            {
                var xr = x[k].X;
                var xi = x[k].Y;
                var hr = h[k].X;
                var hi = h[k].Y;

                _accumulator[k].X += xr * hr - xi * hi;
                _accumulator[k].Y += xr * hi + xi * hr;
            }
        }
    }

    // Overlap-save: the useful output is the last block of the inverse transform.
    private void Blend(float[] destination, int offset, int frames, float[] dry, int blockFrames, float mix)
    {
        var dryGain = 1f - mix;
        var start = _fftSize - blockFrames;

        for (var i = 0; i < frames; i++)
        {
            destination[offset + i] = dry[i] * dryGain + _transformed[start + i] * mix;
        }
    }

    private static void SlideHistory(float[] history, float[] block, int blockFrames)
    {
        Array.Copy(history, blockFrames, history, 0, history.Length - blockFrames);
        Array.Copy(block, 0, history, history.Length - blockFrames, blockFrames);
    }

    private static FloatComplex[][] NewDelayLine(int partitions, int bins)
    {
        var line = new FloatComplex[partitions][];
        for (var i = 0; i < partitions; i++)
        {
            line[i] = new FloatComplex[bins];
        }

        return line;
    }

    private static int NextPowerOfTwo(int value)
    {
        var size = 2;
        while (size < value)
        {
            size *= 2;
        }

        return size;
    }
}
