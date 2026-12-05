using System;
using System.Numerics;
using System.Threading.Tasks;

namespace CodeBrix.Audio.Sofa.Internal.Rendering;

/// <summary>
/// Everything a <see cref="SofaHrtf"/> renders from at one output rate, built once on a control
/// thread and then only read (by any number of renderers on any threads): the impulse responses
/// at the output rate, scaled by the normalisation and gain, trimmed, and laid out for the chosen
/// convolution; the extracted arrival times when the delays are handled separately; and the
/// latency.
/// </summary>
internal sealed class PreparedHrirSet
{
    /// <summary>Filters are padded to a multiple of this many taps (and spectra to this many bins) so the vector loops need no tails.</summary>
    internal const int Padding = 16;

    /// <summary>The arrival time is the group delay fitted between these frequencies (Hz).</summary>
    internal const double ArrivalLowHz = 200.0;

    /// <summary>The upper end of the arrival-time fit (or 0.2 times the rate, if lower).</summary>
    internal const double ArrivalHighHz = 1600.0;

    /// <summary>With extracted onsets, what comes before a response's arrival is kept from where it first reaches this ratio of the response's own peak (-50 dB).</summary>
    internal const double PreArrivalRatio = 0.0031622776601683794;

    private PreparedHrirSet()
    {
    }

    internal int SampleRate { get; private set; }

    internal int MeasurementCount { get; private set; }

    /// <summary>The prepared response length, frames.</summary>
    internal int Length { get; private set; }

    /// <summary>The padded filter length (a multiple of <see cref="Padding"/>).</summary>
    internal int Stride { get; private set; }

    /// <summary>Time-domain filters, REVERSED and padded at the start: tap k of response (m, ear) is at <c>[(m*2+ear)*Stride + Stride-1-k]</c>. Null on the partitioned path.</summary>
    internal float[] Reversed { get; private set; }

    internal bool Partitioned { get; private set; }

    internal int PartitionFrames { get; private set; }

    internal int PartitionCount { get; private set; }

    /// <summary>Bins per partition spectrum, padded (at least PartitionFrames + 1).</summary>
    internal int BinStride { get; private set; }

    /// <summary>Partition spectra, planar: bin b of partition k of (m, ear) at <c>[((m*2+ear)*PartitionCount + k)*BinStride + b]</c>, unscaled forward transforms of each partition zero-padded to 2P.</summary>
    internal float[] SpectraRe { get; private set; }

    /// <summary>Imaginary parts, laid out like <see cref="SpectraRe"/>.</summary>
    internal float[] SpectraIm { get; private set; }

    /// <summary>The extracted arrival time of (m, ear) in frames, <c>[m*2+ear]</c>, relative to the earliest; null when the delays stay in the responses.</summary>
    internal float[] Delays { get; private set; }

    /// <summary>The largest value in <see cref="Delays"/> (0 when null).</summary>
    internal float MaxDelay { get; private set; }

    internal int LatencyFrames { get; private set; }

    /// <summary>With extracted onsets: sample x of a response at the output rate (before trimming) is heard at frame x + this (fractional). 0 otherwise.</summary>
    internal double ExtractedShift { get; private set; }

    internal int LeadingFramesTrimmed { get; private set; }

    internal int FramesBeforeTrimming { get; private set; }

    internal bool Truncated { get; private set; }

    internal long MemoryBytes { get; private set; }

    /// <summary>Builds the set for one output rate.</summary>
    internal static PreparedHrirSet Build(SofaFile file, SofaDirectionLookup lookup, double[] scales, SofaHrtfOptions options, int rate)
    {
        int m = file.MeasurementCount;
        int n = file.SampleCount;
        double fileRate = file.SamplingRate;

        double[] delays = new double[m * 2];
        double minDelay = double.PositiveInfinity;
        double maxDelay = double.NegativeInfinity;
        bool fractional = false;
        for (int i = 0; i < m; i++)
        {
            for (int ear = 0; ear < 2; ear++)
            {
                double d = file.GetDelay(i, ear);
                if (!double.IsFinite(d))
                {
                    d = 0.0;
                }
                delays[i * 2 + ear] = d;
                minDelay = Math.Min(minDelay, d);
                maxDelay = Math.Max(maxDelay, d);
            }
        }
        if (minDelay < 0)
        {
            for (int i = 0; i < delays.Length; i++)
            {
                delays[i] -= minDelay;
            }
            maxDelay -= minDelay;
        }
        for (int i = 0; i < delays.Length; i++)
        {
            if (delays[i] != Math.Floor(delays[i]))
            {
                fractional = true;
            }
        }

        bool exact = fileRate == rate && !fractional;
        HrirResampler resampler = exact ? null : new HrirResampler(fileRate, rate);
        long fullLong = exact ? n + (long)maxDelay : resampler.OutputLength(n, maxDelay);
        if (fullLong * m * 2 > int.MaxValue / 2 || fullLong > int.MaxValue / 4)
        {
            throw new SofaFormatException("The impulse responses are too large to prepare at " + rate + " Hz (" + m + " measurements of " + fullLong + " frames per ear).");
        }
        int full = (int)fullLong;
        float[] work = new float[m * 2 * full];
        Parallel.For(0, m, i =>
        {
            for (int ear = 0; ear < 2; ear++)
            {
                ReadOnlySpan<float> source = file.GetImpulseResponse(i, ear);
                Span<float> target = new Span<float>(work, (i * 2 + ear) * full, full);
                double d = delays[i * 2 + ear];
                if (exact)
                {
                    source.CopyTo(target.Slice((int)d));
                }
                else
                {
                    resampler.Resample(source, d, target);
                }
                // A resampled signal keeps its sample values; a resampled impulse response must
                // also keep its frequency response, which takes the ratio of the rates.
                float scale = (float)(scales[i] * (fileRate / rate));
                for (int k = 0; k < target.Length; k++)
                {
                    target[k] *= scale;
                }
            }
        });

        float peak = 0f;
        for (int i = 0; i < work.Length; i++)
        {
            peak = Math.Max(peak, Math.Abs(work[i]));
        }
        if (!(peak > 0f) || !float.IsFinite(peak))
        {
            throw new SofaFormatException("Every impulse response in the file is silent (or not finite), so it cannot be used as an HRTF.");
        }
        float threshold = peak * (float)Math.Pow(10.0, options.TrimThresholdDb / 20.0);

        bool extract = options.DelayHandling == SofaHrtfDelayHandling.ExtractOnsets;
        int count = m * 2;
        int[] starts = new int[count];
        int[] ends = new int[count];
        double[] arrivals = extract ? new double[count] : null;
        for (int r = 0; r < count; r++)
        {
            ReadOnlySpan<float> ir = new ReadOnlySpan<float>(work, r * full, full);
            int first = -1;
            int last = -1;
            float own = 0f;
            for (int k = 0; k < full; k++)
            {
                float a = Math.Abs(ir[k]);
                if (a >= threshold)
                {
                    if (first < 0)
                    {
                        first = k;
                    }
                    last = k;
                }
                own = Math.Max(own, a);
            }
            if (first < 0)
            {
                starts[r] = -1;
                ends[r] = -1;
                continue;
            }
            if (extract)
            {
                arrivals[r] = ArrivalTime(ir, rate);
                float early = Math.Max(threshold, own * (float)PreArrivalRatio);
                int from = first;
                while (from < last && Math.Abs(ir[from]) < early)
                {
                    from++;
                }
                first = from;
            }
            starts[r] = first;
            ends[r] = last + 1;
        }

        int lead = int.MaxValue;
        int tail = 0;
        for (int r = 0; r < count; r++)
        {
            if (starts[r] >= 0)
            {
                lead = Math.Min(lead, starts[r]);
                tail = Math.Max(tail, ends[r]);
            }
        }

        PreparedHrirSet set = new PreparedHrirSet
        {
            SampleRate = rate,
            MeasurementCount = m,
            FramesBeforeTrimming = full,
        };

        int length;
        double firstOnset = 0.0;
        double[] onsets = null;
        if (extract)
        {
            // Every remainder starts the same distance before its arrival time: the largest
            // distance, over the set, from a response's first sample above the trimming
            // threshold to its arrival, so nothing above the threshold is cut from any response.
            double before = 0.0;
            double earliest = double.PositiveInfinity;
            for (int r = 0; r < count; r++)
            {
                if (starts[r] >= 0)
                {
                    before = Math.Max(before, arrivals[r] - starts[r]);
                    earliest = Math.Min(earliest, arrivals[r]);
                }
            }
            before = Math.Ceiling(before) + 1.0;
            onsets = new double[count];
            firstOnset = double.PositiveInfinity;
            for (int r = 0; r < count; r++)
            {
                if (starts[r] < 0)
                {
                    arrivals[r] = earliest;
                    ends[r] = 0;
                }
                onsets[r] = arrivals[r] - before;
                firstOnset = Math.Min(firstOnset, onsets[r]);
            }
            int longest = 1;
            float[] onsetDelays = new float[count];
            float largest = 0f;
            for (int r = 0; r < count; r++)
            {
                double end = options.TrimTail ? ends[r] : full;
                longest = Math.Max(longest, (int)Math.Ceiling(end - onsets[r]));
                onsetDelays[r] = (float)(onsets[r] - firstOnset);
                largest = Math.Max(largest, onsetDelays[r]);
            }
            length = longest;
            set.Delays = onsetDelays;
            set.MaxDelay = largest;
            set.LeadingFramesTrimmed = (int)Math.Max(0.0, Math.Floor(firstOnset));
            set.ExtractedShift = OnsetDelayLine.BaseDelayFrames - firstOnset;
        }
        else
        {
            int from = options.TrimLeadingDelay ? lead : 0;
            int to = options.TrimTail ? tail : full;
            length = Math.Max(1, to - from);
            for (int r = 0; r < count; r++)
            {
                starts[r] = from;
            }
            set.LeadingFramesTrimmed = from;
        }
        if (length > options.MaxImpulseResponseFrames)
        {
            length = options.MaxImpulseResponseFrames;
            set.Truncated = true;
        }
        set.Length = length;
        set.Stride = RoundUp(length, Padding);

        // The constant latency: where the energy of a source straight ahead arrives (the mean of
        // the two ears' peak positions in the blended frontal response), on the timeline of the
        // prepared filters, plus the fixed delays of the delay lines and the partitioning.
        int[] frontIndices = new int[SofaDirectionLookup.MaxInterpolationPoints];
        float[] frontWeights = new float[SofaDirectionLookup.MaxInterpolationPoints];
        int frontCount = lookup.Interpolate(-Vector3.UnitZ, frontIndices, frontWeights);
        double peakSum = 0.0;
        double[] blended = new double[full];
        for (int ear = 0; ear < 2; ear++)
        {
            Array.Clear(blended);
            for (int j = 0; j < frontCount; j++)
            {
                int offset = (frontIndices[j] * 2 + ear) * full;
                for (int k = 0; k < full; k++)
                {
                    blended[k] += frontWeights[j] * work[offset + k];
                }
            }
            int at = 0;
            double best = -1.0;
            for (int k = 0; k < full; k++)
            {
                double a = Math.Abs(blended[k]);
                if (a > best)
                {
                    best = a;
                    at = k;
                }
            }
            peakSum += at;
        }
        int frontal = Math.Max(0, (int)Math.Round(peakSum / 2.0 - (extract ? firstOnset : set.LeadingFramesTrimmed)));
        int latency = frontal + (extract ? OnsetDelayLine.BaseDelayFrames : 0);

        // The filters, forward, one after another: response r is fir[r*length .. (r+1)*length).
        // With extracted onsets each remainder starts at its fractional onset, read band-limited.
        float[] fir = new float[(long)count * length];
        HrirResampler shifter = extract ? new HrirResampler(rate, rate) : null;
        Parallel.For(0, count, r =>
        {
            Span<float> target = new Span<float>(fir, r * length, length);
            ReadOnlySpan<float> source = new ReadOnlySpan<float>(work, r * full, full);
            double from = extract ? onsets[r] : starts[r];
            double whole = Math.Floor(from);
            if (from == whole)
            {
                for (int j = 0; j < length; j++)
                {
                    long n = (long)whole + j;
                    target[j] = n >= 0 && n < full ? source[(int)n] : 0f;
                }
            }
            else
            {
                // Output frame j is the input at time (j - lead) - delay; it must be from + j.
                shifter.Resample(source, -from - shifter.LeadFrames, target);
            }
        });

        bool partitioned = options.Convolution == SofaHrtfConvolution.Partitioned
            || (options.Convolution == SofaHrtfConvolution.Automatic && length > options.PartitionedThresholdFrames);
        set.Partitioned = partitioned;
        int stride = set.Stride;
        if (!partitioned)
        {
            float[] reversed = new float[count * stride];
            for (int r = 0; r < count; r++)
            {
                int source = r * length;
                int target = r * stride + stride - 1;
                for (int k = 0; k < length; k++)
                {
                    reversed[target - k] = fir[source + k];
                }
            }
            set.Reversed = reversed;
            set.MemoryBytes = reversed.LongLength * sizeof(float);
        }
        else
        {
            int p = options.PartitionFrames;
            int k = (length + p - 1) / p;
            int bins = RoundUp(p + 1, Padding);
            set.PartitionFrames = p;
            set.PartitionCount = k;
            set.BinStride = bins;
            latency += p;
            long total = (long)count * k * bins;
            if (total > int.MaxValue / 2)
            {
                throw new SofaFormatException("The partitioned spectra are too large to prepare at " + rate + " Hz.");
            }
            float[] re = new float[total];
            float[] im = new float[total];
            int fftSize = 2 * p;
            Parallel.For(0, count,
                () => (new RealFft(fftSize), new float[fftSize]),
                (r, _, local) =>
                {
                    (RealFft fft, float[] frame) = local;
                    for (int part = 0; part < k; part++)
                    {
                        Array.Clear(frame);
                        int from = part * p;
                        int take = Math.Min(p, length - from);
                        if (take > 0)
                        {
                            Array.Copy(fir, (long)r * length + from, frame, 0, take);
                        }
                        int at = (r * k + part) * bins;
                        fft.Forward(frame, new Span<float>(re, at, p + 1), new Span<float>(im, at, p + 1));
                    }
                    return local;
                },
                _ => { });
            set.SpectraRe = re;
            set.SpectraIm = im;
            set.MemoryBytes = 2L * total * sizeof(float);
        }
        if (set.Delays != null)
        {
            set.MemoryBytes += set.Delays.LongLength * sizeof(float);
        }
        set.LatencyFrames = latency;
        return set;
    }

    /// <summary>
    /// The arrival time of a response in (fractional) samples: its group delay at low
    /// frequencies, from a weighted straight-line fit of the phase between
    /// <see cref="ArrivalLowHz"/> and <see cref="ArrivalHighHz"/> around the peak. For a delayed
    /// pulse it is the delay exactly; for a measured response it is the low-frequency arrival
    /// that carries the interaural time difference, and it does not jump between the lobes of
    /// a ringing onset the way a level threshold does.
    /// </summary>
    internal static double ArrivalTime(ReadOnlySpan<float> ir, double rate)
    {
        int peak = 0;
        for (int k = 1; k < ir.Length; k++)
        {
            if (Math.Abs(ir[k]) > Math.Abs(ir[peak]))
            {
                peak = k;
            }
        }
        double high = Math.Min(ArrivalHighHz, 0.2 * rate);
        int points = Math.Max(3, (int)Math.Round((high - ArrivalLowHz) / 100.0) + 1);
        double previous = 0.0;
        double sw = 0, swx = 0, swy = 0, swxx = 0, swxy = 0;
        for (int j = 0; j < points; j++)
        {
            double f = ArrivalLowHz + (high - ArrivalLowHz) * j / (points - 1);
            double w = 2.0 * Math.PI * f / rate;
            double re = 0.0;
            double im = 0.0;
            for (int n = 0; n < ir.Length; n++)
            {
                double angle = w * (n - peak);
                re += ir[n] * Math.Cos(angle);
                im -= ir[n] * Math.Sin(angle);
            }
            double weight = re * re + im * im;
            double phase = Math.Atan2(im, re);
            if (j > 0)
            {
                while (phase - previous > Math.PI)
                {
                    phase -= 2.0 * Math.PI;
                }
                while (phase - previous < -Math.PI)
                {
                    phase += 2.0 * Math.PI;
                }
            }
            previous = phase;
            sw += weight;
            swx += weight * w;
            swy += weight * phase;
            swxx += weight * w * w;
            swxy += weight * w * phase;
        }
        double det = sw * swxx - swx * swx;
        if (!(sw > 0) || !(Math.Abs(det) > 1e-30 * sw * sw))
        {
            return peak;
        }
        double slope = (sw * swxy - swx * swy) / det;
        double arrival = peak - slope;
        return double.IsFinite(arrival) ? Math.Clamp(arrival, 0.0, ir.Length - 1) : peak;
    }

    internal static int RoundUp(int value, int multiple) => (value + multiple - 1) / multiple * multiple;
}
