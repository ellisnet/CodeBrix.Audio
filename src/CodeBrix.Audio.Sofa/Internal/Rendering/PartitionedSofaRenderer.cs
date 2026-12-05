using System;
using CodeBrix.Audio.Spatial.Hrtf;

namespace CodeBrix.Audio.Sofa.Internal.Rendering;

/// <summary>
/// Uniformly partitioned FFT convolution (overlap-save with a frequency-domain delay line). The
/// input is gathered into blocks of P frames; for every block the spectrum of the last 2P input
/// frames is multiplied with each partition's spectrum of the left and right filters and summed,
/// and one inverse transform per ear gives the next P output frames. Output therefore lags input
/// by exactly P frames, whatever the call sizes. The filter (the weighted blend of the measured
/// spectra) is rebuilt at a block boundary when the target has moved, and that block is rendered
/// with both the previous and the new filter and crossfaded linearly, so moving sources do not
/// click.
/// </summary>
internal sealed class PartitionedSofaRenderer : SofaHrtfRendererBase
{
    private readonly int _p;
    private readonly int _k;
    private readonly int _bins;
    private readonly int _perResponse;
    private readonly RealFft _fft;
    private readonly float[] _frame;
    private readonly float[] _time;
    private readonly float[] _inputRe;
    private readonly float[] _inputIm;
    private readonly float[] _accRe;
    private readonly float[] _accIm;
    private float[] _leftRe;
    private float[] _leftIm;
    private float[] _rightRe;
    private float[] _rightIm;
    private float[] _oldLeftRe;
    private float[] _oldLeftIm;
    private float[] _oldRightRe;
    private float[] _oldRightIm;
    private readonly float[] _newBlock;
    private readonly float[] _oldBlock;
    private readonly float[] _firLeft;
    private readonly float[] _firRight;
    private readonly float[] _outLeft;
    private readonly float[] _outRight;
    private float _delayLeft;
    private float _delayRight;
    private int _head;
    private int _position;
    private bool _started;

    internal PartitionedSofaRenderer(SofaHrtf model, PreparedHrirSet set, int maxFrames)
        : base(model, set, maxFrames)
    {
        _p = set.PartitionFrames;
        _k = set.PartitionCount;
        _bins = set.BinStride;
        _perResponse = _k * _bins;
        _fft = new RealFft(2 * _p);
        _frame = new float[2 * _p];
        _time = new float[2 * _p];
        _inputRe = new float[_perResponse];
        _inputIm = new float[_perResponse];
        _accRe = new float[_bins];
        _accIm = new float[_bins];
        _leftRe = new float[_perResponse];
        _leftIm = new float[_perResponse];
        _rightRe = new float[_perResponse];
        _rightIm = new float[_perResponse];
        _oldLeftRe = new float[_perResponse];
        _oldLeftIm = new float[_perResponse];
        _oldRightRe = new float[_perResponse];
        _oldRightIm = new float[_perResponse];
        _newBlock = new float[_p];
        _oldBlock = new float[_p];
        _firLeft = new float[_p];
        _firRight = new float[_p];
        _outLeft = new float[_p];
        _outRight = new float[_p];
    }

    /// <inheritdoc />
    public override void Reset()
    {
        Array.Clear(_frame);
        Array.Clear(_inputRe);
        Array.Clear(_inputIm);
        Array.Clear(_outLeft);
        Array.Clear(_outRight);
        Array.Clear(_firLeft);
        Array.Clear(_firRight);
        DelayLeft?.Clear();
        DelayRight?.Clear();
        ForgetPairs();
        _head = 0;
        _position = 0;
        _started = false;
    }

    /// <inheritdoc />
    public override void Process(ReadOnlySpan<float> input, in HrtfRenderParameters target, Span<float> left, Span<float> right)
    {
        int n = Math.Min(input.Length, Math.Min(left.Length, right.Length));
        if (n == 0)
        {
            return;
        }
        LookUp(target);
        int p = _p;
        for (int i = 0; i < n; i++)
        {
            int at = _position;
            _frame[p + at] = input[i];
            left[i] += _outLeft[at];
            right[i] += _outRight[at];
            at++;
            if (at == p)
            {
                RenderBlock();
                at = 0;
            }
            _position = at;
        }
    }

    private void RenderBlock()
    {
        int p = _p;
        _head = _head + 1 == _k ? 0 : _head + 1;
        int slot = _head * _bins;
        _fft.Forward(_frame, new Span<float>(_inputRe, slot, p + 1), new Span<float>(_inputIm, slot, p + 1));
        Array.Copy(_frame, p, _frame, 0, p);

        bool crossfade = false;
        float fromLeft = _delayLeft;
        float fromRight = _delayRight;
        if (!_started || NextDiffers())
        {
            crossfade = _started;
            (_leftRe, _oldLeftRe) = (_oldLeftRe, _leftRe);
            (_leftIm, _oldLeftIm) = (_oldLeftIm, _leftIm);
            (_rightRe, _oldRightRe) = (_oldRightRe, _rightRe);
            (_rightIm, _oldRightIm) = (_oldRightIm, _rightIm);
            Commit();
            Blend(Set.SpectraRe, _perResponse, 0, _leftRe);
            Blend(Set.SpectraIm, _perResponse, 0, _leftIm);
            Blend(Set.SpectraRe, _perResponse, 1, _rightRe);
            Blend(Set.SpectraIm, _perResponse, 1, _rightIm);
            if (Set.Delays != null)
            {
                _delayLeft = CurrentDelay(0);
                _delayRight = CurrentDelay(1);
                if (!_started)
                {
                    fromLeft = _delayLeft;
                    fromRight = _delayRight;
                }
            }
            _started = true;
        }

        bool delayed = Set.Delays != null;
        Ear(_leftRe, _leftIm, _oldLeftRe, _oldLeftIm, crossfade, delayed ? _firLeft : _outLeft);
        Ear(_rightRe, _rightIm, _oldRightRe, _oldRightIm, crossfade, delayed ? _firRight : _outRight);
        if (delayed)
        {
            Array.Clear(_outLeft);
            Array.Clear(_outRight);
            Delay(DelayLeft, _firLeft, fromLeft, _delayLeft, _outLeft);
            Delay(DelayRight, _firRight, fromRight, _delayRight, _outRight);
        }
    }

    private void Ear(float[] re, float[] im, float[] oldRe, float[] oldIm, bool crossfade, float[] output)
    {
        Convolve(re, im, _newBlock);
        if (!crossfade)
        {
            Array.Copy(_newBlock, output, _p);
            return;
        }
        Convolve(oldRe, oldIm, _oldBlock);
        float step = 1f / _p;
        for (int i = 0; i < _p; i++)
        {
            float previous = _oldBlock[i];
            output[i] = previous + (_newBlock[i] - previous) * ((i + 1) * step);
        }
    }

    private void Convolve(float[] re, float[] im, float[] output)
    {
        int bins = _bins;
        Array.Clear(_accRe);
        Array.Clear(_accIm);
        int slot = _head;
        for (int part = 0; part < _k; part++)
        {
            Kernels.ComplexMultiplyAdd(
                new ReadOnlySpan<float>(_inputRe, slot * bins, bins), new ReadOnlySpan<float>(_inputIm, slot * bins, bins),
                new ReadOnlySpan<float>(re, part * bins, bins), new ReadOnlySpan<float>(im, part * bins, bins),
                _accRe, _accIm);
            slot = slot == 0 ? _k - 1 : slot - 1;
        }
        _fft.Inverse(new ReadOnlySpan<float>(_accRe, 0, _p + 1), new ReadOnlySpan<float>(_accIm, 0, _p + 1), _time);
        Array.Copy(_time, _p, output, 0, _p);
    }
}
