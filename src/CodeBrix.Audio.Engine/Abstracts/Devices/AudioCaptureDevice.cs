using System.Diagnostics;
using CodeBrix.Audio.Engine.Structs;
using CodeBrix.Audio.Engine.Utils;

namespace CodeBrix.Audio.Engine.Abstracts.Devices;  //was previously: SoundFlow.Abstracts.Devices

/// <summary>
/// Represents a capture (input) audio device.
/// </summary>
/// <remarks>
/// Every buffer the device delivers is stamped with an <see cref="AudioCaptureTimestamp"/> - when its first
/// frame was sampled, on the <see cref="Stopwatch"/> timebase, derived from the running frame count - before
/// any event is raised. Subscribe to <see cref="OnAudioCaptured"/> to receive it with the samples, or read
/// <see cref="LastCaptureTimestamp"/> from inside an <see cref="OnAudioProcessed"/> handler. The stamping lives
/// here, in the base class, so every backend reports the same thing: a backend only has to hand its buffers to
/// <see cref="InvokeOnAudioProcessed(Span{float})"/>, and may improve the result through
/// <see cref="InvokeOnAudioProcessed(Span{float}, long)"/>, <see cref="CaptureLatency"/> and
/// <see cref="ResetCaptureClock"/>.
/// </remarks>
public abstract class AudioCaptureDevice : AudioDevice
{
    private readonly CaptureClock _clock = new();
    private int _clockResetRequested;
    private long _captureLatencyTicks;

    /// <summary>
    /// Occurs when new audio samples are captured from this device.
    /// </summary>
    public event AudioProcessCallback? OnAudioProcessed;

    /// <summary>
    /// Occurs when new audio samples are captured from this device, with when they were sampled. Raised for
    /// the same buffers as <see cref="OnAudioProcessed"/>, immediately after it, on the capture thread.
    /// </summary>
    public event AudioCaptureCallback? OnAudioCaptured;

    /// <summary>
    /// The timestamp of the most recently captured buffer - the one being delivered while an
    /// <see cref="OnAudioProcessed"/> or <see cref="OnAudioCaptured"/> handler runs. It is updated on the
    /// capture thread before those events are raised; read it from a handler, not from another thread.
    /// </summary>
    public AudioCaptureTimestamp LastCaptureTimestamp { get; private set; }

    /// <summary>
    /// The device's known capture latency - from the moment a frame is sampled to the moment its buffer would
    /// arrive with no callback delay - which is subtracted from every <see cref="AudioCaptureTimestamp.Timestamp"/>.
    /// Zero when the backend does not know it (the miniaudio backend: miniaudio exposes no capture latency).
    /// Backends set it, ideally before the device starts; a change applies from the next buffer on.
    /// </summary>
    public TimeSpan CaptureLatency
    {
        get => TimeSpan.FromTicks(Volatile.Read(ref _captureLatencyTicks));
        protected set => Volatile.Write(ref _captureLatencyTicks, Math.Max(0, value.Ticks));
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="AudioCaptureDevice"/> class.
    /// </summary>
    /// <param name="engine">The parent audio engine.</param>
    /// <param name="format">The desired audio format.</param>
    /// <param name="config">The device configuration.</param>
    protected AudioCaptureDevice(AudioEngine engine, AudioFormat format, DeviceConfig config) : base(engine, format, config) { }

    /// <summary>
    /// Stamps the captured samples, then invokes the <see cref="OnAudioProcessed"/> and
    /// <see cref="OnAudioCaptured"/> events. The buffer's arrival time is taken now.
    /// This method is intended to be called by the backend implementation.
    /// </summary>
    /// <param name="samples">The captured audio samples.</param>
    protected virtual void InvokeOnAudioProcessed(Span<float> samples)
    {
        InvokeOnAudioProcessed(samples, Stopwatch.GetTimestamp());
    }

    /// <summary>
    /// Stamps the captured samples using an arrival time the backend took itself - as early as it can, for
    /// example on entry to its native callback before any conversion - then invokes the
    /// <see cref="OnAudioProcessed"/> and <see cref="OnAudioCaptured"/> events.
    /// </summary>
    /// <param name="samples">The captured interleaved audio samples, in this device's <see cref="AudioDevice.Format"/>.</param>
    /// <param name="arrivalTimestamp">When the buffer arrived, from <see cref="Stopwatch.GetTimestamp"/>.</param>
    protected void InvokeOnAudioProcessed(Span<float> samples, long arrivalTimestamp)
    {
        if (Interlocked.Exchange(ref _clockResetRequested, 0) != 0) _clock.Reset();

        var channels = Math.Max(1, Format.Channels);
        var latencyTicks = (long)((Int128)Volatile.Read(ref _captureLatencyTicks) * Stopwatch.Frequency / TimeSpan.TicksPerSecond);
        var timestamp = _clock.Next(samples.Length / channels, Format.SampleRate, arrivalTimestamp, latencyTicks);
        LastCaptureTimestamp = timestamp;

        OnAudioProcessed?.Invoke(samples, Capability);
        OnAudioCaptured?.Invoke(samples, Capability, timestamp);
    }

    /// <summary>
    /// Starts the capture timeline afresh: the next buffer is frame 0 and is flagged
    /// <see cref="AudioCaptureTimestamp.IsDiscontinuity"/>. This happens automatically whenever the device
    /// stops (<see cref="AudioDevice.IsRunning"/> becomes false); a backend calls it itself when its stream
    /// restarts behind the device's back, for example after an audio route change. Safe from any thread.
    /// </summary>
    protected void ResetCaptureClock() => Interlocked.Exchange(ref _clockResetRequested, 1);

    /// <inheritdoc />
    private protected override void OnStoppedRunning() => ResetCaptureClock();

    /// <summary>
    /// Gets the invocation lists of the OnAudioProcessed and OnAudioCaptured events. For internal engine use only.
    /// </summary>
    /// <returns>An array of delegates subscribed to the events.</returns>
    internal Delegate[] GetEventSubscribers()
    {
        return [.. OnAudioProcessed?.GetInvocationList() ?? [], .. OnAudioCaptured?.GetInvocationList() ?? []];
    }
}
