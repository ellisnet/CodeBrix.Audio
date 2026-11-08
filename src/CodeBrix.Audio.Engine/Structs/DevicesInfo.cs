namespace CodeBrix.Audio.Engine.Structs;  //was previously: SoundFlow.Structs

/// <summary>
/// Represents device information including ID, name, default status, and data formats.
/// </summary>
public record struct DeviceInfo
{
    /// <summary>
    /// The unique identifier for the device.
    /// </summary>
    /// <remarks>
    /// An opaque, engine-specific handle that is passed back to the engine to open the device. For the
    /// miniaudio engine it points at a copy of the native device id that the engine owns, so it stays valid
    /// for the life of the engine even after <see cref="Abstracts.AudioEngine.UpdateAudioDevicesInfo"/> runs
    /// again. To recognise a device by its operating-system identity, use <see cref="OsDeviceId"/> instead.
    /// </remarks>
    public IntPtr Id { get; init; }

    /// <summary>
    /// The name of the device.
    /// </summary>
    public string Name { get; init; }

    /// <summary>
    /// Indicates whether the device is set as default.
    /// </summary>
    public bool IsDefault { get; init; }

    /// <summary>
    /// Gets the supported native data formats for the device.
    /// </summary>
    public NativeDataFormat[] SupportedDataFormats { get; init; }

    /// <summary>
    /// The operating system's own identifier for this device, as a string, or null when the engine
    /// cannot supply one.
    /// </summary>
    /// <remarks>
    /// This is the identifier the operating system's audio API uses for the device, so it can be matched
    /// against an id learned elsewhere from the same API (for example, the microphone the operating system
    /// pairs with a webcam). <see cref="OsDeviceIdBackend"/> names the API it came from; compare ids only
    /// when that matches too. For the miniaudio engine:
    /// <list type="bullet">
    /// <item><description><c>wasapi</c> (Windows): the endpoint id string, e.g.
    /// <c>{0.0.1.00000000}.{guid}</c>.</description></item>
    /// <item><description><c>pulseaudio</c> (Linux, including PipeWire through its PulseAudio
    /// server): the source or sink name, e.g. <c>alsa_input.pci-0000_00_1f.3.analog-stereo</c>.</description></item>
    /// <item><description><c>alsa</c> (Linux): the ALSA PCM name, e.g. <c>hw:1,0</c> or
    /// <c>default</c>.</description></item>
    /// <item><description><c>coreaudio</c> (macOS): the device UID
    /// (<c>kAudioDevicePropertyDeviceUID</c>).</description></item>
    /// <item><description><c>directsound</c>: the device GUID in <c>{...}</c> form; <c>winmm</c>,
    /// <c>jack</c>, <c>aaudio</c>, <c>opensl</c> and <c>null</c>: the integer id in decimal; the other
    /// string-identified backends (<c>oss</c>, <c>sndio</c>, <c>audio4</c>, <c>webaudio</c>): their device
    /// name.</description></item>
    /// </list>
    /// </remarks>
    public string? OsDeviceId { get; init; }

    /// <summary>
    /// The lower-case name of the audio API that <see cref="OsDeviceId"/> belongs to - for the miniaudio
    /// engine one of <c>wasapi</c>, <c>directsound</c>, <c>winmm</c>, <c>coreaudio</c>, <c>pulseaudio</c>,
    /// <c>alsa</c>, <c>jack</c>, <c>oss</c>, <c>sndio</c>, <c>audio4</c>, <c>aaudio</c>, <c>opensl</c>,
    /// <c>webaudio</c>, <c>custom</c> or <c>null</c> - or null when the engine does not say.
    /// </summary>
    public string? OsDeviceIdBackend { get; init; }
}
