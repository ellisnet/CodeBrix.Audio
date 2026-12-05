namespace CodeBrix.Audio.Engine.Acoustics;

/// <summary>
/// The LOCATION ARRANGEMENT of the one reverb (<see cref="Reverberator"/>, <see cref="ReverbArrangement.Location"/>):
/// everything an <see cref="AcousticLocation"/> describes, as a send effect - a mono send in, N
/// decorrelated wet channels added to the outputs.
/// </summary>
/// <remarks>
/// <para>
/// THE SIGNAL PATH, per sample of the send:
/// </para>
/// <list type="number">
/// <item>Early reflections (plain effects only - a spatial scene renders them per emitter, from each
/// emitter's own position): the box-room image-source taps of <see cref="EarlyReflectionPattern"/>, from
/// the undelayed send.</item>
/// <item>Pre-delay: the send delayed so the tank's first output arrives at the location's pre-delay
/// (a hybrid location: at its transition time).</item>
/// <item>Diffusion: four true all-passes (no colour), their gain from the location's diffusion.</item>
/// <item>Tank: <see cref="ReverbFeedbackDelayNetwork"/> - sixteen lines, Hadamard mixing, three-band decay.</item>
/// <item>Echoes and resonances: parallel to the tank, from the undelayed send.</item>
/// <item>Convolution (convolution and hybrid locations): <see cref="ReverbConvolution"/> in place of the
/// early reflections and, for plain convolution, of the tank.</item>
/// <item>Width: the wet channels drawn towards their mean.</item>
/// </list>
/// <para>
/// HYBRID: the response is used up to the transition time and faded out across the overlap; the tank,
/// fed late enough that its first output lands at the transition, fades itself in by building up. Both
/// the tank's level and the response's fade are FITTED when the stages are built: the tank's impulse
/// response is rendered once (off the audio thread) and its energy envelope compared with an
/// exponential fitted to the response's own, so the sum carries on the response's decay without a dip
/// or a bump.
/// </para>
/// <para>
/// Building allocates (control thread); <see cref="Process"/> allocates nothing.
/// </para>
/// </remarks>
internal sealed class ReverbLocationStages
{
    private const int Chunk = 256;
    private static readonly float[] DiffuserMilliseconds = [1.31f, 2.07f, 3.71f, 5.29f];

    private readonly int _channels;
    private readonly float[][] _wet;
    private readonly ReverbDelayLine? _tankDelay;
    private readonly int _tankDelaySamples;
    private readonly ReverbDiffuserStage[] _diffusers;
    private readonly ReverbFeedbackDelayNetwork? _tank;
    private readonly ReverbEchoes _echoes;
    private readonly ReverbResonances _resonances;
    private readonly ReverbConvolution? _convolution;
    private readonly EarlyReflectionRenderer? _early;
    private readonly EarlyReflectionPattern? _pattern;
    private readonly EarlyReflectionPatternGain[] _earlyGains = new EarlyReflectionPatternGain[1];
    private readonly float _width;

    /// <summary>Builds the stages. Control thread.</summary>
    /// <param name="location">The location (not <see cref="AcousticLocation.None"/>).</param>
    /// <param name="sampleRate">The rate, Hz.</param>
    /// <param name="channels">How many wet outputs (1 to 16).</param>
    /// <param name="renderEarlyReflections">Whether to render the early reflections here (plain effects) from the location's default positions.</param>
    public ReverbLocationStages(AcousticLocation location, int sampleRate, int channels, bool renderEarlyReflections)
    {
        ArgumentNullException.ThrowIfNull(location);
        Location = location;
        SampleRate = sampleRate;
        _channels = Math.Clamp(channels, 1, ReverbFeedbackDelayNetwork.LineCount);
        _width = location.Width;
        _wet = new float[_channels][];
        for (var ch = 0; ch < _channels; ch++)
        {
            _wet[ch] = new float[Chunk];
        }

        var size = location.RoomSize;
        var meanFreePath = 4f * size.X * size.Y * size.Z / (2f * (size.X * size.Y + size.X * size.Z + size.Y * size.Z));
        var meanFreePathSeconds = meanFreePath / location.SpeedOfSound;

        // Diffusers scaled a little with the room (bigger rooms: longer, smoother build-up).
        var scale = Math.Clamp(meanFreePath / 5f, 0.5f, 3f);
        _diffusers = new ReverbDiffuserStage[DiffuserMilliseconds.Length];
        for (var i = 0; i < _diffusers.Length; i++)
        {
            _diffusers[i] = new ReverbDiffuserStage(Math.Max(1, (int)(DiffuserMilliseconds[i] * 0.001f * scale * sampleRate)))
            {
                Gain = 0.72f * location.Diffusion,
            };
        }

        _echoes = new ReverbEchoes(location.Echoes, sampleRate, _channels);
        _resonances = new ReverbResonances(location.Resonances, sampleRate);

        switch (location.Kind)
        {
            case AcousticLocationKind.Parametric:
                _tank = new ReverbFeedbackDelayNetwork(sampleRate, _channels, meanFreePathSeconds, location.DecayTimes,
                    location.LowCrossoverHz, location.HighCrossoverHz, location.Density, location.Modulation, location.WetLevel);
                _tankDelaySamples = Math.Max(0, (int)MathF.Round(location.PreDelaySeconds * sampleRate) - _tank.ShortestLine);
                break;

            case AcousticLocationKind.Convolution:
                _convolution = new ReverbConvolution(PrepareResponse(location, sampleRate, null, null));
                break;

            case AcousticLocationKind.Hybrid:
                (_tank, _tankDelaySamples, _convolution) = BuildHybrid(location, sampleRate, _channels, meanFreePathSeconds);
                break;
        }

        if (_tank != null)
        {
            _tankDelay = new ReverbDelayLine(Math.Max(1, _tankDelaySamples));
        }

        if (renderEarlyReflections && location.Kind == AcousticLocationKind.Parametric && location.EarlyReflectionLevel > 0f)
        {
            var maximum = MaximumEarlyDelay(location, sampleRate);
            _early = new EarlyReflectionRenderer(sampleRate, maximum, location.HighCrossoverHz);
            _pattern = new EarlyReflectionPattern(_channels);
            _pattern.Compute(location, location.DefaultSource, location.DefaultListener, System.Numerics.Quaternion.Identity,
                sampleRate, relativeToDirect: true, maximum);
            _earlyGains[0] = new EarlyReflectionPatternGain(_pattern, 1f, 1f);
        }
    }

    /// <summary>The location the stages were built for.</summary>
    public AcousticLocation Location { get; }

    /// <summary>The rate, Hz.</summary>
    public int SampleRate { get; }

    /// <summary>How many wet outputs.</summary>
    public int Channels => _channels;

    /// <summary>The tank, when there is one (tests and diagnostics).</summary>
    public ReverbFeedbackDelayNetwork? Tank => _tank;

    /// <summary>The convolution stage, when there is one.</summary>
    public ReverbConvolution? Convolution => _convolution;

    /// <summary>
    /// How long after its input stops the output can still sound, samples: the longest decay (plus
    /// pre-delay, echo repeats and response length) to -90 dB.
    /// </summary>
    public int TailSamples
    {
        get
        {
            var seconds = 0.0;
            if (_tank != null)
            {
                seconds = Math.Max(seconds, 1.5 * _tank.DecayTimes.Max + (double)(_tankDelaySamples + _tank.LongestLine) / SampleRate);
            }

            if (_convolution != null)
            {
                seconds = Math.Max(seconds, (double)_convolution.Length / SampleRate);
            }

            foreach (var echo in Location.Echoes)
            {
                // Repeats until 90 dB down.
                var repeats = echo.Feedback > 0f ? Math.Min(40.0, -4.5 / Math.Log10(echo.Feedback)) : 1.0;
                seconds = Math.Max(seconds, echo.DelaySeconds * (repeats + 1));
            }

            foreach (var resonance in Location.Resonances)
            {
                seconds = Math.Max(seconds, 1.5 * 2.2 * resonance.Q / resonance.FrequencyHz);
            }

            seconds = Math.Max(seconds, 0.35); // early reflections
            return (int)Math.Ceiling(Math.Min(seconds, 60.0) * SampleRate);
        }
    }

    /// <summary>The longest delay an early reflection of a location can have here, samples (capped at 0.5 s).</summary>
    public static int MaximumEarlyDelay(AcousticLocation location, int sampleRate)
    {
        var size = location.RoomSize;
        var diagonal = size.Length();
        var seconds = Math.Min(0.5f, 2.2f * diagonal / location.SpeedOfSound + 0.005f);
        return Math.Max(8, (int)(seconds * sampleRate));
    }

    /// <summary>Clears every line.</summary>
    public void Clear()
    {
        _tankDelay?.Clear();
        foreach (var d in _diffusers)
        {
            d.Clear();
        }

        _tank?.Clear();
        _echoes.Clear();
        _resonances.Clear();
        _convolution?.Clear();
        _early?.Clear();
    }

    /// <summary>
    /// Reverberates <paramref name="count"/> samples of the send and ADDS the wet channels, scaled by
    /// <paramref name="gain"/> gliding from <paramref name="gainStart"/>, into
    /// <paramref name="outputs"/>[ch] from <paramref name="offset"/>.
    /// </summary>
    public void Process(ReadOnlySpan<float> send, float[][] outputs, int offset, int count, float gainStart = 1f, float gain = 1f)
    {
        var done = 0;
        while (done < count)
        {
            var n = Math.Min(Chunk, count - done);
            for (var ch = 0; ch < _channels; ch++)
            {
                Array.Clear(_wet[ch], 0, n);
            }

            var block = send.Slice(done, n);
            if (_early != null)
            {
                _early.Render(block, _wet, 0, _earlyGains);
            }

            for (var i = 0; i < n; i++)
            {
                var x = block[i];

                if (_tank != null)
                {
                    float delayed;
                    if (_tankDelaySamples > 0)
                    {
                        _tankDelay!.Push(x);
                        delayed = _tankDelay.Read(_tankDelaySamples);
                    }
                    else
                    {
                        delayed = x;
                    }

                    for (var d = 0; d < _diffusers.Length; d++)
                    {
                        delayed = _diffusers[d].Process(delayed);
                    }

                    _tank.Process(delayed, _wet, i);
                }

                if (_echoes.Count > 0)
                {
                    _echoes.Process(x, _wet, i);
                }

                if (_resonances.Count > 0)
                {
                    var r = _resonances.Process(x);
                    for (var ch = 0; ch < _channels; ch++)
                    {
                        _wet[ch][i] += r;
                    }
                }

                _convolution?.Process(x, _wet, i);
            }

            // Width, then out with the gain.
            var channels = Math.Min(_channels, outputs.Length);
            for (var i = 0; i < n; i++)
            {
                var g = gainStart + (gain - gainStart) * (done + i + 1) / count;
                if (_channels > 1 && _width < 1f)
                {
                    var mean = 0f;
                    for (var ch = 0; ch < _channels; ch++)
                    {
                        mean += _wet[ch][i];
                    }

                    mean /= _channels;
                    for (var ch = 0; ch < channels; ch++)
                    {
                        outputs[ch][offset + done + i] += (mean + _width * (_wet[ch][i] - mean)) * g;
                    }
                }
                else
                {
                    for (var ch = 0; ch < channels; ch++)
                    {
                        outputs[ch][offset + done + i] += _wet[ch][i] * g;
                    }
                }
            }

            done += n;
        }
    }

    // ---- Preparation (control thread) ------------------------------------------------------------

    // The response at the running rate, normalised to the location's wet level (each channel's mean
    // energy = WetLevel^2), cut to `cut` samples with `fade` applied from `fadeStart`, when given.
    private static float[][] PrepareResponse(AcousticLocation location, int sampleRate, int? cut, float[]? fade, int fadeStart = 0)
    {
        var ir = location.ImpulseResponse!;
        var channels = new float[ir.ChannelCount][];
        double energy = 0;
        for (var c = 0; c < channels.Length; c++)
        {
            var resampled = ConvolutionImpulse.Resample(ir.Channels[c], ir.SampleRate, sampleRate);
            channels[c] = ReferenceEquals(resampled, ir.Channels[c]) ? (float[])resampled.Clone() : resampled;
            foreach (var v in channels[c])
            {
                energy += (double)v * v;
            }
        }

        var scale = (float)(location.WetLevel / Math.Sqrt(Math.Max(energy / channels.Length, 1e-30)));
        for (var c = 0; c < channels.Length; c++)
        {
            var samples = channels[c];
            var length = cut.HasValue ? Math.Min(cut.Value, samples.Length) : samples.Length;
            var result = new float[Math.Max(1, length)];
            for (var i = 0; i < length; i++)
            {
                var w = 1f;
                if (fade != null && i >= fadeStart)
                {
                    var k = i - fadeStart;
                    w = k < fade.Length ? fade[k] : 0f;
                }

                result[i] = samples[i] * scale * w;
            }

            channels[c] = result;
        }

        return channels;
    }

    private static (ReverbFeedbackDelayNetwork Tank, int TankDelay, ReverbConvolution Convolution) BuildHybrid(
        AcousticLocation location, int sampleRate, int channels, float meanFreePathSeconds)
    {
        var full = PrepareResponse(location, sampleRate, null, null);
        var transition = (int)MathF.Round(location.HybridTransitionSeconds!.Value * sampleRate);
        var overlap = Math.Max(1, (int)MathF.Round(location.HybridOverlapSeconds * sampleRate));
        transition = Math.Min(transition, Math.Max(1, full[0].Length - 1));

        // The tail's decay: measured from the response (mono mix), or the location's own.
        var decay = location.DecayTimes;
        if (location.HybridDecayFromResponse)
        {
            var mono = new float[full[0].Length];
            foreach (var channel in full)
            {
                for (var i = 0; i < channel.Length; i++)
                {
                    mono[i] += channel[i];
                }
            }

            var measured = ReverbDecayAnalysis.DecayTimes(mono, sampleRate, location.LowCrossoverHz, location.HighCrossoverHz);
            decay = new AcousticBands(Pick(measured.Low, decay.Low), Pick(measured.Mid, decay.Mid), Pick(measured.High, decay.High));
        }

        // A unit-level tank, fed early enough that its longest line has delivered by the transition: its
        // build-up then runs under the response, whose fade takes up exactly what the tank adds.
        ReverbFeedbackDelayNetwork NewTank(float level) => new(sampleRate, channels, meanFreePathSeconds, decay,
            location.LowCrossoverHz, location.HighCrossoverHz, location.Density, location.Modulation, level);
        var probe = NewTank(1f);
        var tankDelay = Math.Max(0, transition - probe.LongestLine);
        var fadeStart = Math.Min(transition, tankDelay + probe.ShortestLine);
        var fadeLength = transition + overlap - fadeStart;

        // The tank's energy envelope (its impulse response, mean over channels) in 5 ms windows.
        var window = Math.Max(16, sampleRate / 200);
        var span = transition + overlap + 12 * window;
        var tankEnergy = new double[span / window + 1];
        var outs = new float[channels][];
        for (var ch = 0; ch < channels; ch++)
        {
            outs[ch] = new float[1];
        }

        var diffusers = new ReverbDiffuserStage[DiffuserMilliseconds.Length];
        var scale = Math.Clamp(meanFreePathSeconds * location.SpeedOfSound / 5f, 0.5f, 3f);
        for (var i = 0; i < diffusers.Length; i++)
        {
            diffusers[i] = new ReverbDiffuserStage(Math.Max(1, (int)(DiffuserMilliseconds[i] * 0.001f * scale * sampleRate)))
            {
                Gain = 0.72f * location.Diffusion,
            };
        }

        for (var t = 0; t < span; t++)
        {
            var x = t == tankDelay ? 1f : 0f;
            for (var d = 0; d < diffusers.Length; d++)
            {
                x = diffusers[d].Process(x);
            }

            for (var ch = 0; ch < channels; ch++)
            {
                outs[ch][0] = 0f;
            }

            probe.Process(x, outs, 0);
            var e = 0.0;
            for (var ch = 0; ch < channels; ch++)
            {
                e += (double)outs[ch][0] * outs[ch][0];
            }

            tankEnergy[t / window] += e / channels;
        }

        // The response's envelope as a fitted exponential (log-linear least squares over the windows
        // from 30 ms before the transition to well after the overlap).
        var responseEnergy = new double[tankEnergy.Length];
        foreach (var channel in full)
        {
            for (var i = 0; i < Math.Min(channel.Length, span); i++)
            {
                responseEnergy[i / window] += (double)channel[i] * channel[i] / full.Length;
            }
        }

        var first = Math.Max(0, (transition - sampleRate * 3 / 100) / window);
        var last = Math.Min(responseEnergy.Length - 2, (transition + overlap) / window + 10);
        double sx = 0, sy = 0, sxx = 0, sxy = 0;
        var n = 0;
        for (var w = first; w <= last; w++)
        {
            if (responseEnergy[w] <= 0)
            {
                continue;
            }

            var y = Math.Log(responseEnergy[w]);
            sx += w;
            sy += y;
            sxx += (double)w * w;
            sxy += w * y;
            n++;
        }

        var slope = n > 2 ? (n * sxy - sx * sy) / (n * sxx - sx * sx) : -1.0;
        var intercept = n > 0 ? (sy - slope * sx) / n : 0.0;
        double Model(double w) => Math.Exp(intercept + slope * w);

        // The tank's level: equal to the response's at the end of the overlap.
        var after = (transition + overlap) / window;
        var tankAfter = 0.0;
        for (var w = after; w < Math.Min(after + 6, tankEnergy.Length - 1); w++)
        {
            tankAfter += tankEnergy[w];
        }

        var responseAfter = 0.0;
        for (var w = after; w < Math.Min(after + 6, tankEnergy.Length - 1); w++)
        {
            responseAfter += Model(w + 0.5);
        }

        var gain = tankAfter > 0 ? Math.Sqrt(responseAfter / tankAfter) : 0.0;

        // The response's fade, from the tank's first output to the end of the overlap: the share of the
        // envelope the tank does not yet supply, never rising again, and never slower than a raised
        // cosine (so it is gone by the end however the tank builds up).
        var fade = new float[fadeLength];
        var previous = 1f;
        for (var k = 0; k < fadeLength; k++)
        {
            var position = (fadeStart + k) / (double)window;
            var w0 = Math.Min((int)position, tankEnergy.Length - 2);
            var frac = position - w0;
            var tank = tankEnergy[w0] + (tankEnergy[w0 + 1] - tankEnergy[w0]) * frac;
            var share = 1.0 - gain * gain * tank / Math.Max(Model(position), 1e-30);
            var ramp = 0.5 + 0.5 * Math.Cos(Math.PI * (k + 0.5) / fadeLength);
            var w = (float)Math.Sqrt(Math.Clamp(Math.Min(share, ramp), 0.0, 1.0));
            w = Math.Min(w, previous);
            fade[k] = w;
            previous = w;
        }

        var response = PrepareResponse(location, sampleRate, transition + overlap, fade, fadeStart);
        return (NewTank((float)gain), tankDelay, new ReverbConvolution(response));
    }

    private static float Pick(float measured, float fallback) =>
        float.IsFinite(measured) && measured > 0f ? Math.Clamp(measured, 0.05f, 30f) : fallback;
}
