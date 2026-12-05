using System;
using CodeBrix.Audio.Spatial.Hrtf;

namespace CodeBrix.Audio.Sofa.Internal.Rendering;

/// <summary>
/// Direct (time-domain) convolution of the mono input with the left and right filters. When the
/// target moves, the filter for the new target is built (the weighted blend of the measured
/// responses) and the call is rendered with BOTH the previous and the new filter, crossfaded
/// linearly across the call - which is the same as moving the filter's taps linearly from old to
/// new sample by sample - so a moving source neither clicks nor zippers. A target that does not
/// move keeps its filter, and the renderer is then a fixed linear filter. Adds no latency of its
/// own.
/// </summary>
internal sealed class TimeDomainSofaRenderer : SofaHrtfRendererBase
{
    private readonly int _stride;
    private readonly float[] _history;
    private float[] _left;
    private float[] _right;
    private float[] _oldLeft;
    private float[] _oldRight;
    private readonly float[] _firLeft;
    private readonly float[] _firRight;
    private float _delayLeft;
    private float _delayRight;
    private bool _started;

    internal TimeDomainSofaRenderer(SofaHrtf model, PreparedHrirSet set, int maxFrames)
        : base(model, set, maxFrames)
    {
        _stride = set.Stride;
        _history = new float[_stride - 1 + maxFrames];
        _left = new float[_stride];
        _right = new float[_stride];
        _oldLeft = new float[_stride];
        _oldRight = new float[_stride];
        if (set.Delays != null)
        {
            _firLeft = new float[maxFrames];
            _firRight = new float[maxFrames];
        }
    }

    /// <inheritdoc />
    public override void Reset()
    {
        Array.Clear(_history);
        DelayLeft?.Clear();
        DelayRight?.Clear();
        ForgetPairs();
        _started = false;
    }

    /// <inheritdoc />
    public override void Process(ReadOnlySpan<float> input, in HrtfRenderParameters target, Span<float> left, Span<float> right)
    {
        int n = Math.Min(input.Length, Math.Min(left.Length, right.Length));
        int done = 0;
        while (done < n)
        {
            int count = Math.Min(MaxFrames, n - done);
            Block(input.Slice(done, count), target, left.Slice(done, count), right.Slice(done, count));
            done += count;
        }
    }

    private void Block(ReadOnlySpan<float> input, in HrtfRenderParameters target, Span<float> left, Span<float> right)
    {
        int n = input.Length;
        LookUp(target);
        bool crossfade = false;
        float fromLeft = _delayLeft;
        float fromRight = _delayRight;
        if (!_started || NextDiffers())
        {
            crossfade = _started;
            (_left, _oldLeft) = (_oldLeft, _left);
            (_right, _oldRight) = (_oldRight, _right);
            Commit();
            Blend(Set.Reversed, _stride, 0, _left);
            Blend(Set.Reversed, _stride, 1, _right);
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

        int tail = _stride - 1;
        input.CopyTo(new Span<float>(_history, tail, n));
        bool delayed = Set.Delays != null;
        Span<float> outLeft = delayed ? new Span<float>(_firLeft, 0, n) : left;
        Span<float> outRight = delayed ? new Span<float>(_firRight, 0, n) : right;
        if (delayed)
        {
            outLeft.Clear();
            outRight.Clear();
        }
        ReadOnlySpan<float> history = _history;
        if (crossfade)
        {
            float step = 1f / n;
            for (int i = 0; i < n; i++)
            {
                Kernels.Dot4(history.Slice(i, _stride), _left, _right, _oldLeft, _oldRight, out float l, out float r, out float previousL, out float previousR);
                float t = (i + 1) * step;
                outLeft[i] += previousL + (l - previousL) * t;
                outRight[i] += previousR + (r - previousR) * t;
            }
        }
        else
        {
            for (int i = 0; i < n; i++)
            {
                Kernels.Dot2(history.Slice(i, _stride), _left, _right, out float l, out float r);
                outLeft[i] += l;
                outRight[i] += r;
            }
        }
        Array.Copy(_history, n, _history, 0, tail);

        if (delayed)
        {
            Delay(DelayLeft, outLeft, fromLeft, _delayLeft, left);
            Delay(DelayRight, outRight, fromRight, _delayRight, right);
        }
    }
}
