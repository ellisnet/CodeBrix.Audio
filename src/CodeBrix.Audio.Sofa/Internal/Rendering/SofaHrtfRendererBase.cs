using System;
using System.Numerics;
using CodeBrix.Audio.Spatial.Hrtf;

namespace CodeBrix.Audio.Sofa.Internal.Rendering;

/// <summary>
/// What both convolution paths share: turning a target into (measurement, weight) pairs through
/// the direction lookup, telling whether the filter has to change, and the per-ear delay lines of
/// <see cref="SofaHrtfDelayHandling.ExtractOnsets"/>.
/// </summary>
internal abstract class SofaHrtfRendererBase : HrtfRenderer
{
    private readonly SofaDirectionLookup _lookup;
    private readonly bool _nearest;
    private readonly bool _useDistance;
    private readonly bool _mirror;

    private readonly int[] _nextIndices = new int[SofaDirectionLookup.MaxInterpolationPoints];
    private readonly float[] _nextWeights = new float[SofaDirectionLookup.MaxInterpolationPoints];
    private int _nextCount;
    private readonly int[] _indices = new int[SofaDirectionLookup.MaxInterpolationPoints];
    private readonly float[] _weights = new float[SofaDirectionLookup.MaxInterpolationPoints];
    private int _count;

    protected SofaHrtfRendererBase(SofaHrtf model, PreparedHrirSet set, int maxFrames)
    {
        Set = set;
        MaxFrames = maxFrames;
        _lookup = model.Lookup;
        _nearest = model.InterpolationMode == SofaHrtfInterpolation.Nearest;
        _useDistance = model.UsesDistance;
        _mirror = model.Mirrored;
        if (set.Delays != null)
        {
            DelayLeft = new OnsetDelayLine(set.MaxDelay);
            DelayRight = new OnsetDelayLine(set.MaxDelay);
        }
    }

    protected PreparedHrirSet Set { get; }

    protected int MaxFrames { get; }

    protected OnsetDelayLine DelayLeft { get; }

    protected OnsetDelayLine DelayRight { get; }

    /// <summary>The (measurement, weight) pairs the current filter was built from.</summary>
    protected ReadOnlySpan<int> Indices => new ReadOnlySpan<int>(_indices, 0, _count);

    /// <summary>The weights of <see cref="Indices"/>.</summary>
    protected ReadOnlySpan<float> Weights => new ReadOnlySpan<float>(_weights, 0, _count);

    /// <inheritdoc />
    public override int LatencyFrames => Set.LatencyFrames;

    /// <summary>Looks the target up; the result waits in the "next" pairs.</summary>
    protected void LookUp(in HrtfRenderParameters target)
    {
        Vector3 direction = target.Direction;
        if (_mirror)
        {
            direction.X = -direction.X;
        }
        if (_nearest)
        {
            _nextIndices[0] = _useDistance ? _lookup.FindNearest(direction, target.Distance) : _lookup.FindNearest(direction);
            _nextWeights[0] = 1f;
            _nextCount = 1;
        }
        else
        {
            _nextCount = _useDistance
                ? _lookup.Interpolate(direction, target.Distance, _nextIndices, _nextWeights)
                : _lookup.Interpolate(direction, _nextIndices, _nextWeights);
        }
    }

    /// <summary>True when the looked-up pairs differ from the current ones.</summary>
    protected bool NextDiffers()
    {
        if (_nextCount != _count)
        {
            return true;
        }
        for (int i = 0; i < _count; i++)
        {
            if (_nextIndices[i] != _indices[i] || _nextWeights[i] != _weights[i])
            {
                return true;
            }
        }
        return false;
    }

    /// <summary>Makes the looked-up pairs the current ones.</summary>
    protected void Commit()
    {
        Array.Copy(_nextIndices, _indices, _nextCount);
        Array.Copy(_nextWeights, _weights, _nextCount);
        _count = _nextCount;
    }

    /// <summary>Forgets the current pairs.</summary>
    protected void ForgetPairs()
    {
        _count = 0;
        _nextCount = 0;
    }

    /// <summary>The blended extracted delay of one ear for the current pairs.</summary>
    protected float CurrentDelay(int ear)
    {
        float[] delays = Set.Delays;
        float sum = 0f;
        for (int i = 0; i < _count; i++)
        {
            sum += _weights[i] * delays[_indices[i] * 2 + ear];
        }
        return sum;
    }

    /// <summary>
    /// Runs one ear's FIR output through its delay line, moving the delay linearly from
    /// <paramref name="from"/> to <paramref name="to"/> across the block, and ADDS the result.
    /// </summary>
    protected static void Delay(OnsetDelayLine line, ReadOnlySpan<float> fir, float from, float to, Span<float> output)
    {
        int n = fir.Length;
        float step = (to - from) / n;
        bool moving = from != to;
        for (int i = 0; i < n; i++)
        {
            line.Push(fir[i]);
            output[i] += line.Read(moving ? from + step * (i + 1) : to);
        }
    }

    /// <summary>
    /// Writes <c>sum w_i * response_i</c> over the current pairs into <paramref name="destination"/>,
    /// where response (m, ear) is the <paramref name="perResponse"/> floats at <c>(m*2+ear)*perResponse</c>.
    /// </summary>
    protected void Blend(float[] source, int perResponse, int ear, float[] destination)
    {
        Span<float> target = new Span<float>(destination, 0, perResponse);
        if (_count == 1 && _weights[0] == 1f)
        {
            new ReadOnlySpan<float>(source, (_indices[0] * 2 + ear) * perResponse, perResponse).CopyTo(target);
            return;
        }
        target.Clear();
        for (int i = 0; i < _count; i++)
        {
            Kernels.AddScaled(new ReadOnlySpan<float>(source, (_indices[i] * 2 + ear) * perResponse, perResponse), _weights[i], target);
        }
    }
}
