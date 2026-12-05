// This reverb implementation is based on Freeverb, a public domain reverb
// implementation by Jezar at Dreampoint.

namespace CodeBrix.Audio.Engine.Acoustics; //was previously: MeltySynth and SoundFlow.Modifiers

/// <summary>
/// Freeverb's Schroeder all-pass diffuser - the four in series after the combs in both reverb
/// arrangements of <see cref="Reverberator"/>.
/// </summary>
/// <remarks>
/// DO NOT TIDY THE ARITHMETIC: each kernel is, operation for operation, the code one of the two
/// reverbs had before they were merged (the block kernel <c>Synth.Reverb</c>'s, with its optional
/// denormal guard; the sample kernel the Engine modifier's), and the frozen-copy fences demand the same
/// bits.
/// </remarks>
internal sealed class ReverbAllPassFilter
{
    private const float DenormalFloor = 1.0E-6F;

    private readonly float[] _buffer;
    private readonly bool _flushDenormals;
    private int _bufferIndex;
    private float _feedback;

    /// <summary>Creates an all-pass.</summary>
    /// <param name="length">The delay in samples, used as given.</param>
    /// <param name="flushDenormals">Whether a delayed value under 1e-6 is flushed to zero.</param>
    /// <param name="feedback">The diffusion gain; Freeverb's is 0.5.</param>
    public ReverbAllPassFilter(int length, bool flushDenormals, float feedback)
    {
        _buffer = new float[length];
        _flushDenormals = flushDenormals;
        _feedback = feedback;
    }

    /// <summary>The delay in samples.</summary>
    public int Length => _buffer.Length;

    /// <summary>The diffusion gain.</summary>
    public float Feedback
    {
        get => _feedback;
        set => _feedback = value;
    }

    /// <summary>Clears the line. The write position is kept, as it always was.</summary>
    public void Mute()
    {
        Array.Clear(_buffer, 0, _buffer.Length);
    }

    /// <summary>The block kernel: diffuses the first <paramref name="count"/> samples in place.</summary>
    public void Process(float[] block, int count)
    {
        var buffer = _buffer;
        var blockIndex = 0;
        while (blockIndex < count)
        {
            if (_bufferIndex == buffer.Length)
            {
                _bufferIndex = 0;
            }

            var srcRem = buffer.Length - _bufferIndex;
            var dstRem = count - blockIndex;
            var rem = Math.Min(srcRem, dstRem);

            for (var t = 0; t < rem; t++)
            {
                var blockPos = blockIndex + t;
                var bufferPos = _bufferIndex + t;

                var input = block[blockPos];

                var bufout = buffer[bufferPos];
                if (_flushDenormals && MathF.Abs(bufout) < DenormalFloor)
                {
                    bufout = 0F;
                }

                block[blockPos] = bufout - input;
                buffer[bufferPos] = input + (bufout * _feedback);
            }

            _bufferIndex += rem;
            blockIndex += rem;
        }
    }

    /// <summary>The sample kernel: one sample in, the diffused sample out.</summary>
    public float Process(float input)
    {
        var buffer = _buffer;
        var index = _bufferIndex;
        if (index >= buffer.Length)
        {
            index = 0; // only after the block kernel left it at the end
        }

        var buffered = buffer[index];
        if (_flushDenormals && MathF.Abs(buffered) < DenormalFloor)
        {
            buffered = 0F;
        }

        var output = -input + buffered;
        buffer[index] = input + buffered * _feedback;

        index++;
        _bufferIndex = index == buffer.Length ? 0 : index;
        return output;
    }
}
