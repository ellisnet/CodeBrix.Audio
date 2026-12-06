using System.Globalization;
using CodeBrix.Audio.Engine.Enums;
using CodeBrix.Audio.Engine.Structs;

namespace CodeBrix.Audio.Engine.Backends.MiniAudio.Identity;

/// <summary>
/// The hardware identity of one sound card, as copied onto the <see cref="DeviceInfo"/> of each of its devices.
/// </summary>
/// <param name="Transport">How the hardware is attached.</param>
/// <param name="UsbVendorId">The USB vendor id, or null.</param>
/// <param name="UsbProductId">The USB product id, or null.</param>
/// <param name="UsbSerialNumber">The USB serial number string, or empty.</param>
/// <param name="HardwarePath">The hardware's folder in the device tree, or empty.</param>
/// <param name="BluetoothAddress">The Bluetooth device address, normalised (see
/// <see cref="DeviceInfo.NormalizeBluetoothAddress"/>), or empty.</param>
internal readonly record struct HardwareIdentity(
    DeviceTransport Transport,
    ushort? UsbVendorId,
    ushort? UsbProductId,
    string UsbSerialNumber,
    string HardwarePath,
    string BluetoothAddress)
{
    /// <summary>Nothing known.</summary>
    public static HardwareIdentity Unknown { get; } = new(DeviceTransport.Unknown, null, null, string.Empty, string.Empty, string.Empty);

    /// <summary>Whether anything at all is known.</summary>
    public bool IsKnown => Transport != DeviceTransport.Unknown || UsbVendorId.HasValue || UsbProductId.HasValue
                           || UsbSerialNumber.Length > 0 || HardwarePath.Length > 0 || BluetoothAddress.Length > 0;

    /// <summary>A copy of <paramref name="device"/> carrying this identity.</summary>
    public DeviceInfo ApplyTo(DeviceInfo device) => device with
    {
        Transport = Transport,
        UsbVendorId = UsbVendorId,
        UsbProductId = UsbProductId,
        UsbSerialNumber = UsbSerialNumber,
        HardwarePath = HardwarePath,
        BluetoothAddress = BluetoothAddress
    };

    /// <summary>
    /// The transport a Linux bus or subsystem name stands for: the value of a sound server's
    /// <c>device.bus</c> property, or the name of a sysfs device's <c>subsystem</c> link.
    /// </summary>
    public static DeviceTransport TransportFromBusName(string bus)
    {
        if (string.IsNullOrWhiteSpace(bus)) return DeviceTransport.Unknown;
        return bus.Trim().ToLowerInvariant() switch
        {
            "usb" => DeviceTransport.Usb,
            "pci" => DeviceTransport.Pci,
            "bluetooth" => DeviceTransport.Bluetooth,
            "firewire" or "ieee1394" => DeviceTransport.FireWire,
            _ => DeviceTransport.Other
        };
    }

    /// <summary>
    /// Reads a 16-bit hardware id written in hexadecimal, with or without a <c>0x</c> prefix (PipeWire writes
    /// <c>0x04e8</c>, PulseAudio and sysfs <c>04e8</c>); null when it is not one.
    /// </summary>
    public static ushort? ParseHexId(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var span = text.AsSpan().Trim();
        if (span.StartsWith("0x", StringComparison.OrdinalIgnoreCase)) span = span[2..];
        if (span.Length is 0 or > 4) return null;
        return ushort.TryParse(span, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var value)
            ? value
            : null;
    }
}
