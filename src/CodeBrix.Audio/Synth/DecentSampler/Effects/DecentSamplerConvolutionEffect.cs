using System;
using System.Collections.Generic;
using System.Threading;
using CodeBrix.Audio.Engine.Acoustics;
using CodeBrix.Audio.Synth.DecentSampler.Engine;
using CodeBrix.Audio.Synth.DecentSampler.Samples;

namespace CodeBrix.Audio.Synth.DecentSampler.Effects;

// The convolution effect: uniformly partitioned overlap-save convolution with an impulse response read
// from a WAV or AIFF file beside the preset. The convolution itself is the family's one shared
// implementation (CodeBrix.Audio.Engine.Acoustics.PartitionedConvolver - the convolution mode of the
// one reverb); this file owns what is Decent Sampler's: reading the file, the mix parameter, and the
// FX_IR_FILE rebinding.
//
// FROM THE GUIDE: irFile is required and is "the path of the WAV or AIFF to use as an Impulse Response
// (IR) file"; mix is the wet/dry crossfade, default 0.5, where 1.0 is just convolution. The guide also
// warns that a long impulse response costs substantial CPU, which is exactly what partition count
// means here.
//
// THE TRANSFORM. The partition length is the engine's own block size, so the algorithm has ZERO
// latency when the effect is driven a whole block at a time, which is how the engine drives it: each
// block of B new samples is transformed with the previous B (an N = 2B overlap-save frame), multiplied
// against every partition of the impulse response held in a frequency-domain delay line, and the last
// B samples of the inverse transform are the output. A caller that renders in some other size gets the
// same audio delayed by up to one block.
//
// A MONO impulse response is applied to both channels. A STEREO one applies its left channel to the
// left and its right to the right - the true-stereo form. An impulse response recorded at a different
// sample rate is resampled linearly when it is loaded.
//
// FX_IR_FILE REBINDING. The parameter is bindable, so a preset can switch impulse responses from a
// menu. Reading a file is not something a render callback may do, so the change is NOTICED on the
// audio thread and the load runs on the thread pool; the new response is swapped in atomically when it
// is ready and the old one keeps playing until then.
internal sealed class DecentSamplerConvolutionEffect : DecentSamplerEffectBase, IThreadPoolWorkItem
{
    // Longer than this and the partition count makes the effect useless in real time; the tail beyond
    // it is dropped and the drop is reported.
    private const double MaximumImpulseSeconds = 10.0;

    private readonly List<string> _problems = [];
    private readonly object _loadGate = new object();

    private PartitionedConvolver _convolver;

    private ImpulseResponse _active;
    private string _requestedPath;
    private int _loading;

    private float _mix;

    public DecentSamplerConvolutionEffect(EffectContext context)
        : base(context, "FX_MIX", "FX_IR_FILE")
    {
        _requestedPath = Effect.IrFile;
        _active = Load(Effect.IrFile, _problems);
    }

    // Everything that could not be honoured while loading an impulse response. The chain drains this
    // into the synthesizer's own Problems once, after the effect is built.
    public IReadOnlyList<string> Problems => _problems;

    // How many partitions the loaded impulse response occupies, which is what its CPU cost is
    // proportional to. Zero when nothing loaded.
    public int PartitionCount => _active == null ? 0 : _active.Kernel.Partitions;

    // The file the loaded impulse response came from, or null.
    public string ImpulsePath => _active == null ? null : _active.Path;

    // Whether a background reload is in flight. Only the tests wait on it.
    public bool IsLoading => Volatile.Read(ref _loading) != 0;

    protected override void OnPrepare()
    {
        // Room for the impulse response that is loaded plus a generous margin, so a rebind to a longer
        // file does not have to allocate on the audio thread.
        var wanted = Math.Max(8, PartitionCount * 2);
        _convolver = new PartitionedConvolver(Math.Max(1, BlockSize), wanted);
    }

    protected override void OnReset()
    {
        _convolver?.Reset();
    }

    protected override void Refresh(bool force)
    {
        _mix = (float)Math.Clamp(Effect.Mix ?? 0.5, 0.0, 1.0);

        var path = Effect.IrFile;

        if (string.Equals(path, _requestedPath, StringComparison.Ordinal))
        {
            return;
        }

        // A binding moved FX_IR_FILE. Notice it here, load it there.
        _requestedPath = path;

        if (Interlocked.CompareExchange(ref _loading, 1, 0) == 0)
        {
            ThreadPool.UnsafeQueueUserWorkItem(this, preferLocal: false);
        }
    }

    protected override void ProcessCore(float[] left, float[] right, int frames)
    {
        var impulse = Volatile.Read(ref _active);

        if (impulse == null)
        {
            return;
        }

        _convolver.Process(impulse.Kernel, left, right, frames, _mix);
    }

    void IThreadPoolWorkItem.Execute()
    {
        try
        {
            // Loop, because the path may have moved again while this load was running.
            while (true)
            {
                var wanted = Volatile.Read(ref _requestedPath);

                if (string.Equals(wanted, ImpulsePath, StringComparison.Ordinal))
                {
                    return;
                }

                var problems = new List<string>();
                var loaded = Load(wanted, problems);

                lock (_loadGate)
                {
                    foreach (var problem in problems)
                    {
                        _problems.Add(problem);
                    }
                }

                Volatile.Write(ref _active, loaded);

                if (string.Equals(Volatile.Read(ref _requestedPath), wanted, StringComparison.Ordinal))
                {
                    return;
                }
            }
        }
        catch (Exception exception)
        {
            // Nothing may escape a thread-pool work item, and the instrument this reads through can be
            // disposed while a load is in flight. The old impulse response keeps playing.
            lock (_loadGate)
            {
                _problems.Add("convolution impulse response failed to load: " + exception.Message);
            }
        }
        finally
        {
            Volatile.Write(ref _loading, 0);
        }
    }

    // Reads the file, resamples it if it was recorded at another rate, and transforms it into the
    // partitioned spectra the render path multiplies against. Runs off the audio thread.
    private ImpulseResponse Load(string path, List<string> problems)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            problems.Add("the convolution effect has no irFile");
            return null;
        }

        var instrument = Context.Instrument;

        if (instrument == null)
        {
            problems.Add($"the convolution effect cannot resolve '{path}' without an instrument");
            return null;
        }

        var source = instrument.LoadAuxiliaryFile(path, out var problem);

        if (source == null)
        {
            problems.Add($"convolution impulse response: {problem}");
            return null;
        }

        var left = ReadChannel(source, 0, SampleRate, problems, path);
        var right = source.ChannelCount > 1 ? ReadChannel(source, 1, SampleRate, problems, path) : left;

        if (left == null || left.Length == 0)
        {
            problems.Add($"convolution impulse response is empty: {path}");
            return null;
        }

        return new ImpulseResponse
        {
            Path = path,
            Kernel = ConvolutionImpulse.Prepare(left, right, Math.Max(1, BlockSize)),
        };
    }

    private static float[] ReadChannel(
        ISampleSource source, int channel, int sampleRate, List<string> problems, string path)
    {
        var frames = source.Frames;
        var limit = (long)(MaximumImpulseSeconds * source.SampleRate);

        if (frames > limit)
        {
            problems.Add(
                $"convolution impulse response is longer than {MaximumImpulseSeconds:0} seconds and was " +
                $"truncated: {path}");
            frames = limit;
        }

        var raw = new float[frames];
        source.Read(channel, 0, raw);

        // Linear resampling is enough for an impulse response: the error it introduces is far below
        // the difference between one room recording and another.
        return ConvolutionImpulse.Resample(raw, source.SampleRate, sampleRate);
    }

    private sealed class ImpulseResponse
    {
        public string Path;
        public ConvolutionImpulse Kernel;
    }
}
