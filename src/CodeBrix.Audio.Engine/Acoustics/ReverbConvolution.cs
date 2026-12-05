namespace CodeBrix.Audio.Engine.Acoustics;

/// <summary>
/// The location arrangement's CONVOLUTION stage: a mono send convolved with a mono or stereo impulse
/// response, with NO added latency, a sample at a time.
/// </summary>
/// <remarks>
/// <para>
/// The first <see cref="HeadLength"/> samples of the response are convolved directly (a short FIR); the
/// rest goes through <see cref="PartitionedConvolver"/> in blocks of that same length. A block's
/// partitioned result is exactly what the response's remainder - which starts one block in - contributes
/// over the NEXT block, so it is played out during the next block and the whole is a plain linear
/// convolution from the first sample. The response is prepared (resampled, normalised, cut, transformed)
/// before this object exists, on the thread that assigned the location; <see cref="Process"/> allocates
/// nothing.
/// </para>
/// <para>
/// Output channel <c>k</c> takes response channel <c>k</c> modulo the response's channel count: a mono
/// response gives the same signal everywhere, a stereo one its own left and right.
/// </para>
/// </remarks>
internal sealed class ReverbConvolution
{
    /// <summary>The direct part's length, and the partition length.</summary>
    public const int HeadLength = 128;

    private readonly int _responseChannels;
    private readonly float[][] _headReversed;
    private readonly float[] _history;
    private int _historyPosition;

    private readonly PartitionedConvolver? _convolver;
    private readonly ConvolutionImpulse? _tail;
    private readonly float[] _block;
    private readonly float[] _left;
    private readonly float[] _right;
    private readonly float[][] _playing;
    private int _blockPosition;

    /// <summary>Prepares the stage. Control thread; allocates.</summary>
    /// <param name="response">The response at the running rate, one or two channels, already scaled.</param>
    public ReverbConvolution(float[][] response)
    {
        _responseChannels = Math.Clamp(response.Length, 1, 2);
        var length = response[0].Length;
        Length = length;

        _headReversed = new float[_responseChannels][];
        for (var c = 0; c < _responseChannels; c++)
        {
            var head = new float[HeadLength];
            for (var k = 0; k < HeadLength && k < response[c].Length; k++)
            {
                head[HeadLength - 1 - k] = response[c][k];
            }

            _headReversed[c] = head;
        }

        _history = new float[2 * HeadLength];
        _block = new float[HeadLength];
        _left = new float[HeadLength];
        _right = new float[HeadLength];
        _playing = [new float[HeadLength], new float[HeadLength]];

        if (length > HeadLength)
        {
            var left = new float[length - HeadLength];
            Array.Copy(response[0], HeadLength, left, 0, left.Length);
            var right = left;
            if (_responseChannels == 2)
            {
                right = new float[length - HeadLength];
                Array.Copy(response[1], HeadLength, right, 0, Math.Min(right.Length, Math.Max(0, response[1].Length - HeadLength)));
            }

            _tail = ConvolutionImpulse.Prepare(left, right, HeadLength);
            _convolver = new PartitionedConvolver(HeadLength, _tail.Partitions);
        }
    }

    /// <summary>The response's length at the running rate, samples.</summary>
    public int Length { get; }

    /// <summary>How many FFT partitions the remainder occupies (the stage's cost grows with it).</summary>
    public int Partitions => _tail?.Partitions ?? 0;

    /// <summary>Clears all history.</summary>
    public void Clear()
    {
        Array.Clear(_history);
        Array.Clear(_block);
        Array.Clear(_playing[0]);
        Array.Clear(_playing[1]);
        _convolver?.Reset();
        _blockPosition = 0;
    }

    /// <summary>One sample in; ADDS the convolution to every output channel at <paramref name="index"/>.</summary>
    public void Process(float input, float[][] outputs, int index)
    {
        // The direct part: a history written twice, so the last HeadLength samples are contiguous.
        var p = _historyPosition;
        _history[p] = input;
        _history[p + HeadLength] = input;
        _historyPosition = p + 1 == HeadLength ? 0 : p + 1;
        var window = _history.AsSpan(p + 1, HeadLength);

        var leftHead = Dot(_headReversed[0], window);
        var rightHead = _responseChannels == 2 ? Dot(_headReversed[1], window) : leftHead;

        var position = _blockPosition;
        var left = leftHead + _playing[0][position];
        var right = rightHead + _playing[_responseChannels == 2 ? 1 : 0][position];

        for (var ch = 0; ch < outputs.Length; ch++)
        {
            outputs[ch][index] += (ch & 1) == 0 ? left : right;
        }

        // The partitioned remainder, a block behind.
        _block[position] = input;
        position++;
        if (position == HeadLength)
        {
            position = 0;
            if (_convolver != null)
            {
                Array.Copy(_block, _left, HeadLength);
                Array.Copy(_block, _right, HeadLength);
                _convolver.Process(_tail!, _left, _right, HeadLength, 1f);
                Array.Copy(_left, _playing[0], HeadLength);
                Array.Copy(_right, _playing[1], HeadLength);
            }
        }

        _blockPosition = position;
    }

    private static float Dot(float[] a, Span<float> b)
    {
        var sum = 0f;
        for (var i = 0; i < a.Length; i++)
        {
            sum += a[i] * b[i];
        }

        return sum;
    }
}
