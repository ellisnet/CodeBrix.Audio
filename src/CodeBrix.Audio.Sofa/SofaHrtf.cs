using System;
using System.Collections.Concurrent;
using System.IO;
using System.Numerics;
using System.Threading;
using CodeBrix.Audio.Sofa.Internal.Rendering;
using CodeBrix.Audio.Spatial.Hrtf;

namespace CodeBrix.Audio.Sofa;

/// <summary>
/// A measured head-related transfer function from a SOFA (AES69) SimpleFreeFieldHRIR file, as an
/// <see cref="HrtfModel"/>: set it on a <c>SpatialScene</c> (<c>scene.Hrtf = SofaHrtf.Load(path)</c>)
/// and every emitter, and everything else that renders to headphones through the HRTF seam, uses
/// the measured responses instead of the analytic head.
/// </summary>
/// <remarks>
/// <para>
/// LOADING reads the whole file and measures its level (on the calling thread). PREPARING, once
/// per output rate, converts every response to the output rate with a band-limited resampler,
/// applies the file's Data.Delay, scales the set (normalisation and gain), trims the leading
/// silence and the inaudible tail common to every response, and lays the responses out for the
/// chosen convolution. It happens on the first <see cref="CreateRenderer"/> at a rate, or ahead of
/// time through <see cref="Prepare"/>, is cached, and is thread-safe; every later renderer at that
/// rate is cheap to create (a scene switching to this model creates one per emitter).
/// </para>
/// <para>
/// RENDERING, per source: the direction lookup gives the measurements around the source and
/// their weights; the left and right filters are the weighted blend of those responses
/// (<see cref="SofaHrtfInterpolation"/>); the mono input is convolved with both, directly for
/// short responses or with partitioned FFT convolution for long ones
/// (<see cref="SofaHrtfConvolution"/>). When the source moves, each block is rendered with the
/// previous and the new filter and crossfaded, so movement is click-free. The interaural time
/// difference is part of the responses (<see cref="SofaHrtfDelayHandling"/>).
/// </para>
/// <para>
/// LATENCY (<see cref="HrtfRenderer.LatencyFrames"/>, constant per model and rate): where the
/// sound of a source straight ahead arrives in the prepared responses (the mean of the two ears'
/// peak positions after trimming), plus <see cref="SofaHrtfOptions.PartitionFrames"/> on the
/// partitioned path, plus <see cref="ExtractedDelayLatencyFrames"/> with
/// <see cref="SofaHrtfDelayHandling.ExtractOnsets"/>. A scene uses it to line up unspatialised
/// sound with the rendered sound. <see cref="Prepare"/> reports it.
/// </para>
/// <para>
/// No HRTF data ships with this library: the developer supplies the SOFA file. Check the licence
/// of every file you use (<see cref="SofaFile.License"/>); many measured sets carry conditions.
/// The model is immutable and thread-safe.
/// </para>
/// </remarks>
public sealed class SofaHrtf : HrtfModel
{
    /// <summary>The latency <see cref="SofaHrtfDelayHandling.ExtractOnsets"/> adds (the look-ahead of its fractional delay lines), frames.</summary>
    public const int ExtractedDelayLatencyFrames = OnsetDelayLine.BaseDelayFrames;

    private static readonly Lazy<double> AnalyticFrontalLevel = new Lazy<double>(MeasureAnalyticFrontalLevel, LazyThreadSafetyMode.ExecutionAndPublication);

    private readonly SofaHrtfOptions _options;
    private readonly string _name;
    private readonly double[] _scales;
    private readonly ConcurrentDictionary<int, Lazy<PreparedHrirSet>> _prepared = new ConcurrentDictionary<int, Lazy<PreparedHrirSet>>();

    private SofaHrtf(SofaFile file, SofaHrtfOptions options, string fallbackName)
    {
        if (file == null)
        {
            throw new ArgumentNullException(nameof(file));
        }
        SofaHrtfOptions copy = (options ?? new SofaHrtfOptions()).Clone();
        copy.Validate();
        _options = copy;
        File = file;
        Lookup = file.CreateDirectionLookup();
        UsesDistance = copy.UseMeasuredDistances && Lookup.ShellCount > 1;
        _name = !string.IsNullOrWhiteSpace(copy.Name) ? copy.Name
            : !string.IsNullOrWhiteSpace(fallbackName) ? fallbackName
            : !string.IsNullOrWhiteSpace(file.Title) ? file.Title
            : "Measured HRTF (SOFA)";
        _scales = ComputeScales(out double primaryScale);
        NormalizationGainDb = 20.0 * Math.Log10(primaryScale);
    }

    /// <summary>Loads a SOFA file from disk as a model.</summary>
    /// <param name="path">Path of the .sofa file.</param>
    /// <param name="options">Settings; null for the defaults.</param>
    /// <returns>The model; its name is the file name without extension unless <see cref="SofaHrtfOptions.Name"/> is set.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="path"/> is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException">An option is out of range.</exception>
    /// <exception cref="SofaException">The file cannot be used (see <see cref="SofaFile.Open(string)"/> for the kinds).</exception>
    /// <exception cref="IOException">The file cannot be read.</exception>
    public static SofaHrtf Load(string path, SofaHrtfOptions options = null)
    {
        if (path == null)
        {
            throw new ArgumentNullException(nameof(path));
        }
        options?.Validate();
        return new SofaHrtf(SofaFile.Open(path), options, Path.GetFileNameWithoutExtension(path));
    }

    /// <summary>Loads a SOFA file from a readable, seekable stream as a model. The stream is left open.</summary>
    /// <param name="stream">The stream holding the file.</param>
    /// <param name="options">Settings; null for the defaults.</param>
    /// <returns>The model.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="stream"/> is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException">An option is out of range.</exception>
    /// <exception cref="SofaException">The file cannot be used.</exception>
    public static SofaHrtf Load(Stream stream, SofaHrtfOptions options = null)
    {
        if (stream == null)
        {
            throw new ArgumentNullException(nameof(stream));
        }
        options?.Validate();
        return new SofaHrtf(SofaFile.Open(stream), options, null);
    }

    /// <summary>Makes a model from an opened file (several models with different options may share one file).</summary>
    /// <param name="file">The opened file.</param>
    /// <param name="options">Settings; null for the defaults.</param>
    /// <returns>The model.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="file"/> is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException">An option is out of range.</exception>
    /// <exception cref="SofaException">The file cannot be used (for example, every response is silent).</exception>
    public static SofaHrtf FromFile(SofaFile file, SofaHrtfOptions options = null) => new SofaHrtf(file, options, null);

    /// <inheritdoc />
    public override string Name => _name;

    /// <summary>Gets the file the model renders from.</summary>
    public SofaFile File { get; }

    /// <summary>Gets the direction lookup over the file's measurements.</summary>
    public SofaDirectionLookup Lookup { get; }

    /// <summary>Gets a copy of the model's settings.</summary>
    public SofaHrtfOptions Options => _options.Clone();

    /// <summary>
    /// Gets the gain the normalisation applied, in decibels (for a file measured at several distances
    /// with <see cref="SofaHrtfOptions.UseMeasuredDistances"/>, the gain of the primary shell).
    /// 0 when <see cref="SofaHrtfNormalization.None"/>. <see cref="SofaHrtfOptions.GainDb"/> is not included.
    /// </summary>
    public double NormalizationGainDb { get; }

    /// <summary>
    /// Gets the loudness gain (a power ratio, see <see cref="MeasureLoudnessGain"/>) that
    /// normalisation brings a set to: the loudness gain of a source straight ahead through the
    /// library's default analytic head model (<see cref="AnalyticHeadModel.Default"/>), averaged
    /// over the two ears and measured through the HRTF seam at 48 kHz - about -2.4 dB. Matching it
    /// is what keeps the loudness steady when a scene switches between the analytic head and a
    /// measured set, or between measured sets.
    /// </summary>
    public static double ReferenceLoudnessGain => AnalyticFrontalLevel.Value;

    internal SofaHrtfInterpolation InterpolationMode => _options.Interpolation;

    internal bool UsesDistance { get; }

    internal bool Mirrored => _options.MirrorLeftRight;

    /// <summary>
    /// The loudness gain of an impulse response as the normalisation measures it: its power gain
    /// for pink noise as a loudness meter hears it - weighted with the K-weighting of broadcast
    /// loudness meters (a high shelf of about +4 dB above 2 kHz and a high-pass that is -3 dB near
    /// 60 Hz) - computed as the weighted mean of <c>|H(f)|^2</c> over frequencies a sixth of an
    /// octave apart from 20 Hz to 20 kHz (or to 0.45 times the sampling rate, if lower). 1 (0 dB)
    /// leaves the loudness of pink noise unchanged; a response that only cuts deep bass loses
    /// little, one that lifts the presence region gains.
    /// </summary>
    /// <param name="impulseResponse">The response.</param>
    /// <param name="sampleRate">Its sampling rate, Hz.</param>
    /// <returns>The loudness gain as a power ratio.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="sampleRate"/> is not positive.</exception>
    public static double MeasureLoudnessGain(ReadOnlySpan<float> impulseResponse, double sampleRate)
    {
        if (!(sampleRate > 0) || double.IsInfinity(sampleRate))
        {
            throw new ArgumentOutOfRangeException(nameof(sampleRate), sampleRate, "The sample rate must be positive.");
        }
        if (impulseResponse.Length == 0)
        {
            return 0.0;
        }
        return new LoudnessMeter(impulseResponse.Length, sampleRate).Measure(impulseResponse);
    }

    /// <summary>
    /// Prepares the model for an output rate now (on the calling thread) instead of on the first
    /// <see cref="CreateRenderer"/> at that rate, and reports what was prepared and what one
    /// source costs. Preparing a rate twice returns the cached work.
    /// </summary>
    /// <param name="sampleRate">The output rate, Hz.</param>
    /// <returns>The preparation's figures.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="sampleRate"/> is not positive.</exception>
    /// <exception cref="SofaException">The responses cannot be prepared (too large, or all silent).</exception>
    public SofaHrtfPreparation Prepare(int sampleRate)
    {
        if (sampleRate <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(sampleRate), sampleRate, "The sample rate must be positive.");
        }
        PreparedHrirSet set = GetSet(sampleRate);
        const int block = 32;
        long rendererBytes;
        double macs;
        int pairs = Lookup.ShellCount > 1 && UsesDistance ? 6 : 3;
        if (set.Partitioned)
        {
            int p = set.PartitionFrames;
            long spectrum = (long)set.PartitionCount * set.BinStride;
            rendererBytes = (10L * spectrum + 2L * set.BinStride + 12L * p) * sizeof(float);
            double fft = p * Math.Log2(2.0 * p) * 2.0;
            double complexMacs = 2.0 * 2.0 * spectrum * 4.0;
            double blend = 4.0 * pairs * spectrum;
            macs = (5.0 * fft + complexMacs + blend) / p;
        }
        else
        {
            rendererBytes = (5L * set.Stride + block) * sizeof(float);
            macs = 4.0 * set.Stride + 2.0 * pairs * set.Stride / block;
        }
        if (set.Delays != null)
        {
            rendererBytes += 2L * (long)Math.Ceiling(set.MaxDelay + 3 * OnsetDelayLine.BaseDelayFrames + 4) * sizeof(float) * 2;
            macs += 2.0 * 2.0 * OnsetDelayLine.BaseDelayFrames * 2.0;
        }
        return new SofaHrtfPreparation(sampleRate, set.Length, set.FramesBeforeTrimming, set.LeadingFramesTrimmed, set.Truncated,
            set.Partitioned ? SofaHrtfConvolution.Partitioned : SofaHrtfConvolution.TimeDomain, set.PartitionFrames, set.LatencyFrames,
            set.MemoryBytes, rendererBytes, macs);
    }

    /// <inheritdoc />
    /// <exception cref="ArgumentException">The setup's rate or block size is not positive.</exception>
    /// <exception cref="SofaException">The responses cannot be prepared at the setup's rate.</exception>
    public override HrtfRenderer CreateRenderer(HrtfRendererSetup setup)
    {
        if (setup.SampleRate <= 0 || setup.MaxFramesPerCall <= 0)
        {
            throw new ArgumentException("The setup must have a positive sample rate and block size.", nameof(setup));
        }
        PreparedHrirSet set = GetSet(setup.SampleRate);
        HrtfRenderer renderer = set.Partitioned
            ? new PartitionedSofaRenderer(this, set, setup.MaxFramesPerCall)
            : new TimeDomainSofaRenderer(this, set, setup.MaxFramesPerCall);
        renderer.Reset();
        return renderer;
    }

    internal PreparedHrirSet GetSet(int sampleRate)
    {
        Lazy<PreparedHrirSet> lazy = _prepared.GetOrAdd(sampleRate,
            rate => new Lazy<PreparedHrirSet>(() => PreparedHrirSet.Build(File, Lookup, _scales, _options, rate), LazyThreadSafetyMode.ExecutionAndPublication));
        try
        {
            return lazy.Value;
        }
        catch
        {
            // A failed preparation is not cached: the next call tries again (and throws again).
            _prepared.TryRemove(new System.Collections.Generic.KeyValuePair<int, Lazy<PreparedHrirSet>>(sampleRate, lazy));
            throw;
        }
    }

    private static double MeasureAnalyticFrontalLevel()
    {
        const int rate = 48000;
        const int block = 32;
        const int length = 4096;
        HrtfRenderer renderer = AnalyticHeadModel.Default.CreateRenderer(new HrtfRendererSetup(rate, block));
        float[] input = new float[length];
        input[0] = 1f;
        float[] left = new float[length];
        float[] right = new float[length];
        HrtfRenderParameters ahead = new HrtfRenderParameters(-Vector3.UnitZ, 2f);
        for (int i = 0; i < length; i += block)
        {
            renderer.Process(new ReadOnlySpan<float>(input, i, block), ahead, new Span<float>(left, i, block), new Span<float>(right, i, block));
        }
        double level = 0.5 * (MeasureLoudnessGain(left, rate) + MeasureLoudnessGain(right, rate));
        return level > 0 && double.IsFinite(level) ? level : 1.0;
    }

    // The per-measurement scale: normalisation (per distance shell when distances are used) times
    // the gain.
    private double[] ComputeScales(out double primaryScale)
    {
        int m = File.MeasurementCount;
        double gain = Math.Pow(10.0, _options.GainDb / 20.0);
        double[] scales = new double[m];
        int shells = Lookup.ShellCount;
        int[] shellOf = new int[m];
        for (int i = 0; i < m; i++)
        {
            double distance = File.GetSourceDistance(i);
            int best = Lookup.PrimaryShell;
            double bestGap = double.PositiveInfinity;
            for (int s = 0; s < shells; s++)
            {
                double gap = Math.Abs(Lookup.GetShellRadius(s) - distance);
                if (gap < bestGap)
                {
                    bestGap = gap;
                    best = s;
                }
            }
            shellOf[i] = best;
        }

        double[] shellScale = new double[shells];
        for (int s = 0; s < shells; s++)
        {
            shellScale[s] = 1.0;
        }
        if (_options.Normalization != SofaHrtfNormalization.None)
        {
            LoudnessMeter meter = new LoudnessMeter(File.SampleCount, File.SamplingRate);
            double[] levels = new double[m];
            for (int i = 0; i < m; i++)
            {
                levels[i] = double.NaN;
            }
            double Level(int i)
            {
                if (double.IsNaN(levels[i]))
                {
                    levels[i] = 0.5 * (meter.Measure(File.GetImpulseResponse(i, SofaFile.LeftReceiver)) + meter.Measure(File.GetImpulseResponse(i, SofaFile.RightReceiver)));
                }
                return levels[i];
            }
            int[] indices = new int[SofaDirectionLookup.MaxInterpolationPoints];
            float[] weights = new float[SofaDirectionLookup.MaxInterpolationPoints];
            for (int s = 0; s < shells; s++)
            {
                if (!UsesDistance && s != Lookup.PrimaryShell)
                {
                    continue;
                }
                double level = 0.0;
                if (_options.Normalization == SofaHrtfNormalization.Frontal)
                {
                    int count = UsesDistance
                        ? Lookup.Interpolate(-Vector3.UnitZ, Lookup.GetShellRadius(s), indices, weights)
                        : Lookup.Interpolate(-Vector3.UnitZ, indices, weights);
                    for (int j = 0; j < count; j++)
                    {
                        level += weights[j] * Level(indices[j]);
                    }
                }
                else
                {
                    int members = 0;
                    for (int i = 0; i < m; i++)
                    {
                        if (shellOf[i] == s)
                        {
                            level += Level(i);
                            members++;
                        }
                    }
                    level = members > 0 ? level / members : 0.0;
                }
                shellScale[s] = level > 0 && double.IsFinite(level) ? Math.Sqrt(ReferenceLoudnessGain / level) : 1.0;
            }
            if (!UsesDistance)
            {
                for (int s = 0; s < shells; s++)
                {
                    shellScale[s] = shellScale[Lookup.PrimaryShell];
                }
            }
        }
        for (int i = 0; i < m; i++)
        {
            scales[i] = shellScale[shellOf[i]] * gain;
        }
        primaryScale = shellScale[Lookup.PrimaryShell];
        return scales;
    }
}
