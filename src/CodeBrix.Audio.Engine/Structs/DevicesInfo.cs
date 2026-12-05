using CodeBrix.Audio.Engine.Enums;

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

    private readonly string _usbSerialNumber;
    private readonly string _hardwarePath;

    /// <summary>
    /// How the device's hardware is attached (USB, PCI, Bluetooth...), or <see cref="DeviceTransport.Unknown"/>
    /// when the engine or the platform does not say.
    /// </summary>
    /// <remarks>
    /// This and the other hardware-identity members (<see cref="UsbVendorId"/>, <see cref="UsbProductId"/>,
    /// <see cref="UsbSerialNumber"/>, <see cref="HardwarePath"/>) let an application recognise a particular piece
    /// of hardware - a headset's own sound card, say - whatever its name and whichever port it is in. For the
    /// miniaudio engine they are filled on Linux, for the <c>pulseaudio</c> backend (PulseAudio, and PipeWire
    /// through its PulseAudio server) from the sound server's own device properties and for the <c>alsa</c>
    /// backend from the sound card's entry in sysfs. On other platforms, for other backends, and for devices
    /// that are not a sound card (the default-device alias, a plugin, a virtual or network device) they keep
    /// their unknown values.
    /// </remarks>
    public DeviceTransport Transport { get; init; }

    /// <summary>
    /// The USB vendor id (<c>idVendor</c>) of the device's hardware when it is a USB device, or null when it is
    /// not one or the id is not known.
    /// </summary>
    /// <remarks>
    /// USB ids are written in hexadecimal: a device listed as <c>04e8:7083</c> has a vendor id of
    /// <c>0x04e8</c> and a product id of <c>0x7083</c>. See <see cref="Transport"/> for where the identity
    /// comes from, and <see cref="IsUsbDevice"/> or <see cref="DeviceInfoExtensions.FindByUsbId"/> for finding a
    /// device by it.
    /// </remarks>
    public ushort? UsbVendorId { get; init; }

    /// <summary>
    /// The USB product id (<c>idProduct</c>) of the device's hardware when it is a USB device, or null when it is
    /// not one or the id is not known.
    /// </summary>
    public ushort? UsbProductId { get; init; }

    /// <summary>
    /// The serial number the USB device reports for itself (its <c>iSerialNumber</c> string), or an empty
    /// string when it reports none, it is not a USB device, or it is not known. Never null.
    /// </summary>
    /// <remarks>
    /// Tells apart two devices of the same model (same vendor and product id). Many devices report no serial
    /// number, and some cheap ones report the same one for every unit, so treat it as a tie-breaker rather than
    /// as a guaranteed unique key.
    /// </remarks>
    public string UsbSerialNumber
    {
        get => _usbSerialNumber ?? string.Empty;
        init => _usbSerialNumber = value;
    }

    /// <summary>
    /// Where the device's hardware sits in the operating system's device tree, or an empty string when it is not
    /// known. Never null.
    /// </summary>
    /// <remarks>
    /// On Linux this is the hardware's sysfs folder: the USB device for a USB sound card (for example
    /// <c>/sys/devices/pci0000:00/0000:00:14.0/usb1/1-8/1-8.2</c>), the PCI function for a built-in or graphics
    /// card's sound (for example <c>/sys/devices/pci0000:00/0000:00:1f.3</c>), otherwise the device the sound card
    /// belongs to. It stays the same for the same hardware in the same port, across reboots and re-plugging, and
    /// changes if the hardware moves to another port - so it tells apart two identical devices that report no
    /// serial number. All the playback and capture devices of one sound card share it.
    /// </remarks>
    public string HardwarePath
    {
        get => _hardwarePath ?? string.Empty;
        init => _hardwarePath = value;
    }

    /// <summary>
    /// Whether the device's hardware is the USB device with the given vendor and product id.
    /// </summary>
    /// <param name="vendorId">The USB vendor id, for example <c>0x04e8</c>.</param>
    /// <param name="productId">The USB product id, for example <c>0x7083</c>.</param>
    /// <returns>True when <see cref="UsbVendorId"/> and <see cref="UsbProductId"/> are both known and match;
    /// false otherwise, including when the identity is unknown.</returns>
    public bool IsUsbDevice(ushort vendorId, ushort productId) =>
        UsbVendorId == vendorId && UsbProductId == productId;
}
