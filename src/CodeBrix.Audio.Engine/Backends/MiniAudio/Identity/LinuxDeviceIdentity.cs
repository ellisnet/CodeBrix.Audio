using System.Globalization;
using CodeBrix.Audio.Engine.Backends.MiniAudio.Enums;
using CodeBrix.Audio.Engine.Enums;
using CodeBrix.Audio.Engine.Structs;

namespace CodeBrix.Audio.Engine.Backends.MiniAudio.Identity;

/// <summary>
/// Fills the hardware-identity members of <see cref="DeviceInfo"/> (<see cref="DeviceInfo.Transport"/>,
/// <see cref="DeviceInfo.UsbVendorId"/>, <see cref="DeviceInfo.UsbProductId"/>, <see cref="DeviceInfo.UsbSerialNumber"/>,
/// <see cref="DeviceInfo.HardwarePath"/>) for the miniaudio engine on Linux.
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item><description><c>pulseaudio</c> backend (PulseAudio, or PipeWire through its PulseAudio server): the
/// sound server's own properties for the sink or source named by the device's operating-system id
/// (<see cref="PulseAudioDeviceProperties"/>): <c>device.bus</c> gives the transport, <c>device.vendor.id</c> and
/// <c>device.product.id</c> the USB ids of a USB device. The serial number and the hardware path, which the server
/// does not carry as such, come from the sound card's sysfs entry the server names (<c>sysfs.path</c>, else its
/// <c>alsa.card</c>).</description></item>
/// <item><description><c>alsa</c> backend: the device's operating-system id is an ALSA PCM name; the card it names
/// (<c>hw:N,M</c>, <c>plughw:CARD=id,DEV=M</c>...) is read from sysfs (<see cref="LinuxSoundCardSysfs"/>), which is
/// where ALSA's own card information lives. Plugin names (<c>default</c>, <c>pipewire</c>...) name no card and stay
/// unknown.</description></item>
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
            var identity = FromPulseProperties(deviceProperties, sysRoot);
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
    /// completed (serial number, hardware path) from the card's sysfs entry.
    /// </summary>
    public static HardwareIdentity FromPulseProperties(IReadOnlyDictionary<string, string> properties, string sysRoot)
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
            sameHardware ? card.HardwarePath : string.Empty);
    }

    private static int CardNumber(IReadOnlyDictionary<string, string> properties, string key) =>
        properties.TryGetValue(key, out var text)
        && int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var card)
            ? card
            : -1;
}
