namespace CodeBrix.Audio.Engine.Enums;

/// <summary>
/// How an audio device's hardware is attached to the computer, as reported in
/// <see cref="Structs.DeviceInfo.Transport"/>.
/// </summary>
public enum DeviceTransport
{
    /// <summary>
    /// Not known: the engine or the platform does not say, or the device is not a piece of hardware
    /// (a sound server's virtual device, a plugin, the default-device alias).
    /// </summary>
    Unknown = 0,

    /// <summary>
    /// A USB device. <see cref="Structs.DeviceInfo.UsbVendorId"/> and <see cref="Structs.DeviceInfo.UsbProductId"/>
    /// carry its USB ids where the platform reports them.
    /// </summary>
    Usb = 1,

    /// <summary>
    /// A PCI or PCI Express device - on most computers the built-in sound chip and the graphics card's HDMI or
    /// DisplayPort audio.
    /// </summary>
    Pci = 2,

    /// <summary>
    /// A Bluetooth device. <see cref="Structs.DeviceInfo.BluetoothAddress"/> carries its Bluetooth device address
    /// where the platform reports it.
    /// </summary>
    Bluetooth = 3,

    /// <summary>
    /// A FireWire (IEEE 1394) device.
    /// </summary>
    FireWire = 4,

    /// <summary>
    /// Hardware on some other bus the platform names (for example a system-on-chip's own audio block).
    /// </summary>
    Other = 5
}
