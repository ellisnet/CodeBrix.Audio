using System.Globalization;
using CodeBrix.Audio.Engine.Backends.MiniAudio.Enums;
using CodeBrix.Audio.Engine.Enums;
using CodeBrix.Audio.Engine.Structs;

namespace CodeBrix.Audio.Engine.Backends.MiniAudio.Identity;

/// <summary>
/// Fills the hardware-identity members of <see cref="DeviceInfo"/> (<see cref="DeviceInfo.Transport"/>,
/// <see cref="DeviceInfo.UsbVendorId"/>, <see cref="DeviceInfo.UsbProductId"/>, <see cref="DeviceInfo.UsbSerialNumber"/>,
/// <see cref="DeviceInfo.HardwarePath"/>, <see cref="DeviceInfo.BluetoothAddress"/>) for the miniaudio engine on Linux.
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item><description><c>pulseaudio</c> backend (PulseAudio, or PipeWire through its PulseAudio server): the
/// sound server's own properties for the sink or source named by the device's operating-system id
/// (<see cref="PulseAudioDeviceProperties"/>): <c>device.bus</c> gives the transport, <c>device.vendor.id</c> and
/// <c>device.product.id</c> the USB ids of a USB device. The serial number and the hardware path, which the server
/// does not carry as such, come from the sound card's sysfs entry the server names (<c>sysfs.path</c>, else its
/// <c>alsa.card</c>). A Bluetooth device (<c>device.bus</c> <c>bluetooth</c>, or <c>device.api</c> <c>bluez</c> /
/// <c>bluez5</c>) has no sound card; its address comes from <c>api.bluez5.address</c> (PipeWire), else
/// <c>device.string</c> (PulseAudio), else the sink or source name, which both servers build from it
/// (<c>bluez_output.00_1B_66_AB_CD_EF.1</c>, <c>bluez_sink.00_1B_66_AB_CD_EF.a2dp_sink</c>).</description></item>
/// <item><description><c>alsa</c> backend: the device's operating-system id is an ALSA PCM name; the card it names
/// (<c>hw:N,M</c>, <c>plughw:CARD=id,DEV=M</c>...) is read from sysfs (<see cref="LinuxSoundCardSysfs"/>), which is
/// where ALSA's own card information lives. Plugin names (<c>default</c>, <c>pipewire</c>...) name no card and stay
/// unknown; Bluetooth devices are not ALSA sound cards, so no Bluetooth address is filled here.</description></item>
/// </list>
/// Every other backend, and every other platform, leaves the members unknown. Best effort: nothing here throws,
/// and a device whose identity cannot be read is left as it was enumerated.
/// </remarks>
internal static class LinuxDeviceIdentity
{
    private static readonly TimeSpan PulseQueryTimeout = TimeSpan.FromSeconds(2);

    /// <summary>Fills the identity of freshly enumerated devices in place.</summary>
    public static void Fill(DeviceInfo[] playback, DeviceInfo[] capture, MiniAudioBackend backend)
    {
        if (!OperatingSystem.IsLinux()) return;
        try
        {
            switch (backend)
            {
                case MiniAudioBackend.PulseAudio:
                    if (playback.Length == 0 && capture.Length == 0) return;
                    var (sinks, sources) = PulseAudioDeviceProperties.Query(PulseQueryTimeout);
                    FillFromPulse(playback, sinks, LinuxSoundCardSysfs.DefaultRoot);
                    FillFromPulse(capture, sources, LinuxSoundCardSysfs.DefaultRoot);
                    break;

                case MiniAudioBackend.Alsa:
                    FillFromAlsa(playback, LinuxSoundCardSysfs.DefaultRoot);
                    FillFromAlsa(capture, LinuxSoundCardSysfs.DefaultRoot);
                    break;
            }
        }
        catch (Exception)
        {
            // Identity is best effort and must never make enumeration fail.
        }
    }

    /// <summary>
    /// Fills devices whose operating-system id is a PulseAudio sink or source name, from that sink's or source's
    /// properties (<paramref name="properties"/>, keyed by name) and the sysfs tree under <paramref name="sysRoot"/>.
    /// </summary>
    public static void FillFromPulse(DeviceInfo[] devices, IReadOnlyDictionary<string, Dictionary<string, string>> properties,
        string sysRoot)
    {
        for (var i = 0; i < devices.Length; i++)
        {
            var name = devices[i].OsDeviceId;
            if (string.IsNullOrEmpty(name) || !properties.TryGetValue(name, out var deviceProperties)) continue;
            var identity = FromPulseProperties(deviceProperties, sysRoot, name);
            if (identity.IsKnown) devices[i] = identity.ApplyTo(devices[i]);
        }
    }

    /// <summary>
    /// Fills devices whose operating-system id is an ALSA PCM name from the sysfs tree under
    /// <paramref name="sysRoot"/>.
    /// </summary>
    public static void FillFromAlsa(DeviceInfo[] devices, string sysRoot)
    {
        var cards = new Dictionary<int, HardwareIdentity>();
        for (var i = 0; i < devices.Length; i++)
        {
            var name = devices[i].OsDeviceId;
            if (string.IsNullOrEmpty(name)) continue;
            var card = LinuxSoundCardSysfs.CardFromAlsaPcmName(name, sysRoot);
            if (card < 0) continue;
            if (!cards.TryGetValue(card, out var identity))
            {
                identity = LinuxSoundCardSysfs.FromCardNumber(card, sysRoot);
                cards[card] = identity;
            }
            if (identity.IsKnown) devices[i] = identity.ApplyTo(devices[i]);
        }
    }

    /// <summary>
    /// The identity a sink's or source's properties give: the server's own <c>device.bus</c> and USB ids first,
    /// completed (serial number, hardware path) from the card's sysfs entry; for a Bluetooth device, its address.
    /// </summary>
    /// <param name="properties">The sink's or source's properties.</param>
    /// <param name="sysRoot">The root of the sysfs tree.</param>
    /// <param name="deviceName">The sink or source name, the last place a Bluetooth address is looked for; empty
    /// when not known.</param>
    public static HardwareIdentity FromPulseProperties(IReadOnlyDictionary<string, string> properties, string sysRoot,
        string deviceName = "")
    {
        var card = HardwareIdentity.Unknown;
        if (properties.TryGetValue("sysfs.path", out var sysfsPath))
        {
            card = LinuxSoundCardSysfs.FromSysfsPath(sysfsPath, sysRoot);
        }
        if (!card.IsKnown)
        {
            var cardNumber = CardNumber(properties, "alsa.card");
            if (cardNumber < 0) cardNumber = CardNumber(properties, "api.alsa.card");
            card = LinuxSoundCardSysfs.FromCardNumber(cardNumber, sysRoot);
        }

        properties.TryGetValue("device.bus", out var bus);
        var transport = HardwareIdentity.TransportFromBusName(bus ?? string.Empty);
        if (transport == DeviceTransport.Unknown && IsBluetoothApi(properties)) transport = DeviceTransport.Bluetooth;
        if (transport == DeviceTransport.Unknown) transport = card.Transport;
        if (transport == DeviceTransport.Unknown) return HardwareIdentity.Unknown;

        // The vendor and product ids a server reports are the bus's own (a PCI sound chip reports PCI ids), so they
        // are USB ids only on a USB device.
        ushort? vendor = null;
        ushort? product = null;
        if (transport == DeviceTransport.Usb)
        {
            vendor = properties.TryGetValue("device.vendor.id", out var vendorText) ? HardwareIdentity.ParseHexId(vendorText) : null;
            product = properties.TryGetValue("device.product.id", out var productText) ? HardwareIdentity.ParseHexId(productText) : null;
            vendor ??= card.UsbVendorId;
            product ??= card.UsbProductId;
        }

        // The sysfs entry only completes the identity when it describes the same kind of hardware.
        var sameHardware = card.Transport == transport;
        return new HardwareIdentity(
            transport,
            vendor,
            product,
            sameHardware ? card.UsbSerialNumber : string.Empty,
            sameHardware ? card.HardwarePath : string.Empty,
            transport == DeviceTransport.Bluetooth ? BluetoothAddress(properties, deviceName) : string.Empty);
    }

    // Whether the sink or source belongs to the server's Bluetooth support: PulseAudio's bluez5 modules set
    // device.api "bluez", PipeWire "bluez5" and api.bluez5.address on each Bluetooth node.
    private static bool IsBluetoothApi(IReadOnlyDictionary<string, string> properties) =>
        (properties.TryGetValue("device.api", out var api)
         && (api.Equals("bluez", StringComparison.OrdinalIgnoreCase) || api.Equals("bluez5", StringComparison.OrdinalIgnoreCase)))
        || (properties.TryGetValue("api.bluez5.address", out var address)
            && DeviceInfo.NormalizeBluetoothAddress(address).Length > 0);

    /// <summary>
    /// The normalised address of a Bluetooth sink or source, or empty: PipeWire's <c>api.bluez5.address</c>, else
    /// PulseAudio's <c>device.string</c>, else the address both servers put in the name, with <c>_</c> for
    /// <c>:</c> (<c>bluez_output.00_1B_66_AB_CD_EF.1</c>, <c>bluez_sink.00_1B_66_AB_CD_EF.a2dp_sink</c>).
    /// </summary>
    internal static string BluetoothAddress(IReadOnlyDictionary<string, string> properties, string deviceName)
    {
        foreach (var key in BluetoothAddressKeys)
        {
            if (!properties.TryGetValue(key, out var value)) continue;
            var address = DeviceInfo.NormalizeBluetoothAddress(value);
            if (address.Length > 0) return address;
        }

        if (string.IsNullOrEmpty(deviceName) || !deviceName.StartsWith("bluez_", StringComparison.Ordinal)) return string.Empty;
        var parts = deviceName.Split('.');
        return parts.Length < 2 ? string.Empty : DeviceInfo.NormalizeBluetoothAddress(parts[1].Replace('_', ':'));
    }

    private static readonly string[] BluetoothAddressKeys = ["api.bluez5.address", "device.string"];

    private static int CardNumber(IReadOnlyDictionary<string, string> properties, string key) =>
        properties.TryGetValue(key, out var text)
        && int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var card)
            ? card
            : -1;
}
