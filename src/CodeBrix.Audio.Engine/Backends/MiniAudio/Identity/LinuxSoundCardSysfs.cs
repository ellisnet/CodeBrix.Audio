using System.Globalization;
using CodeBrix.Audio.Engine.Enums;

namespace CodeBrix.Audio.Engine.Backends.MiniAudio.Identity;

/// <summary>
/// Reads a Linux sound card's hardware identity from sysfs: the card's folder (<c>.../sound/cardN</c>), the
/// hardware device it belongs to (its <c>device</c> link), that device's bus (its <c>subsystem</c> link) and, for
/// USB, the USB device's <c>idVendor</c>, <c>idProduct</c> and <c>serial</c> files.
/// </summary>
/// <remarks>
/// Every method takes the sysfs root as a parameter (normally <see cref="DefaultRoot"/>) so the tests can run
/// against a fixture tree. Nothing here throws for a missing or unreadable entry: what cannot be read is unknown.
/// </remarks>
internal static class LinuxSoundCardSysfs
{
    /// <summary>Where sysfs is mounted.</summary>
    public const string DefaultRoot = "/sys";

    /// <summary>The identity of ALSA card number <paramref name="card"/> (<c>/sys/class/sound/cardN</c>).</summary>
    public static HardwareIdentity FromCardNumber(int card, string sysRoot)
    {
        if (card < 0) return HardwareIdentity.Unknown;
        var cardFolder = ResolveFolder(Path.Combine(sysRoot, "class", "sound", "card" + card.ToString(CultureInfo.InvariantCulture)));
        return cardFolder.Length == 0 ? HardwareIdentity.Unknown : FromCardFolder(cardFolder);
    }

    /// <summary>
    /// The identity of the card at a sysfs path as a sound server reports it (the <c>sysfs.path</c> property, for
    /// example <c>/devices/pci0000:00/0000:00:1f.3/sound/card1</c>: relative to the sysfs root).
    /// </summary>
    public static HardwareIdentity FromSysfsPath(string sysfsPath, string sysRoot)
    {
        if (string.IsNullOrWhiteSpace(sysfsPath)) return HardwareIdentity.Unknown;
        var cardFolder = ResolveFolder(Path.Combine(sysRoot, sysfsPath.Trim().TrimStart('/')));
        return cardFolder.Length == 0 ? HardwareIdentity.Unknown : FromCardFolder(cardFolder);
    }

    /// <summary>
    /// The identity of the card whose sysfs folder is <paramref name="cardFolder"/>: its real folder, with no
    /// symbolic link left in the path (<c>/sys/devices/.../sound/cardN</c>, not <c>/sys/class/sound/cardN</c>).
    /// </summary>
    public static HardwareIdentity FromCardFolder(string cardFolder)
    {
        // A card is registered in its hardware device's "sound" folder, so <device>/sound/cardN: the device is two
        // levels up (the same folder the card's "device" link points at).
        var device = Path.GetDirectoryName(Path.GetDirectoryName(cardFolder));
        if (string.IsNullOrEmpty(device) || !Directory.Exists(device)) return HardwareIdentity.Unknown;

        var transport = HardwareIdentity.TransportFromBusName(SubsystemName(device));
        switch (transport)
        {
            case DeviceTransport.Unknown:
                return HardwareIdentity.Unknown;

            case DeviceTransport.Usb:
                // A USB sound card's device is one of the USB device's interfaces (1-8.2:1.0); the ids are on the
                // USB device itself, its parent folder (1-8.2).
                var usbDevice = File.Exists(Path.Combine(device, "idVendor")) ? device : Path.GetDirectoryName(device);
                if (string.IsNullOrEmpty(usbDevice) || !File.Exists(Path.Combine(usbDevice, "idVendor")))
                    return new HardwareIdentity(DeviceTransport.Usb, null, null, string.Empty, device, string.Empty);
                return new HardwareIdentity(
                    DeviceTransport.Usb,
                    HardwareIdentity.ParseHexId(ReadValue(usbDevice, "idVendor")),
                    HardwareIdentity.ParseHexId(ReadValue(usbDevice, "idProduct")),
                    ReadValue(usbDevice, "serial"),
                    usbDevice,
                    string.Empty);

            default:
                return new HardwareIdentity(transport, null, null, string.Empty, device, string.Empty);
        }
    }

    /// <summary>
    /// The card number of the card whose ALSA id (the short name in <c>/sys/class/sound/cardN/id</c>, as used in
    /// <c>hw:CARD=Audio</c>) is <paramref name="cardId"/>, or -1.
    /// </summary>
    public static int FindCardById(string cardId, string sysRoot)
    {
        if (string.IsNullOrWhiteSpace(cardId)) return -1;
        var classFolder = Path.Combine(sysRoot, "class", "sound");
        if (!Directory.Exists(classFolder)) return -1;
        foreach (var entry in Directory.EnumerateFileSystemEntries(classFolder, "card*"))
        {
            var number = Path.GetFileName(entry).AsSpan(4);
            if (!int.TryParse(number, NumberStyles.None, CultureInfo.InvariantCulture, out var card)) continue;
            if (string.Equals(ReadValue(entry, "id"), cardId, StringComparison.Ordinal)) return card;
        }
        return -1;
    }

    /// <summary>
    /// The ALSA card an ALSA PCM name refers to: <c>hw:1,0</c>, <c>plughw:1</c>, <c>hw:CARD=1,DEV=0</c> or
    /// <c>front:CARD=Audio,DEV=0</c> (a card id is looked up in sysfs). -1 for a name that names no card
    /// (<c>default</c>, <c>pipewire</c>, <c>pulse</c>...).
    /// </summary>
    public static int CardFromAlsaPcmName(string pcmName, string sysRoot)
    {
        if (string.IsNullOrWhiteSpace(pcmName)) return -1;
        var colon = pcmName.IndexOf(':');
        if (colon < 0) return -1;
        var arguments = pcmName[(colon + 1)..];

        var card = string.Empty;
        var cardKey = arguments.IndexOf("CARD=", StringComparison.Ordinal);
        if (cardKey >= 0)
        {
            card = arguments[(cardKey + 5)..];
        }
        else if (arguments.Length > 0 && char.IsAsciiDigit(arguments[0]))
        {
            card = arguments;
        }
        var end = card.IndexOf(',');
        if (end >= 0) card = card[..end];
        card = card.Trim().Trim('"', '\'');
        if (card.Length == 0) return -1;

        return int.TryParse(card, NumberStyles.None, CultureInfo.InvariantCulture, out var number)
            ? number
            : FindCardById(card, sysRoot);
    }

    // The name of a sysfs device's bus: the last part of its "subsystem" link (../../bus/usb -> usb).
    private static string SubsystemName(string device)
    {
        try
        {
            var target = new FileInfo(Path.Combine(device, "subsystem")).LinkTarget;
            return string.IsNullOrEmpty(target) ? string.Empty : Path.GetFileName(target.TrimEnd('/'));
        }
        catch (Exception)
        {
            return string.Empty;
        }
    }

    // A folder, itself followed if it is a symbolic link (the links in /sys/class point into /sys/devices), as a
    // full path; empty when it does not exist.
    private static string ResolveFolder(string path)
    {
        try
        {
            var folder = new DirectoryInfo(path);
            if (!folder.Exists) return string.Empty;
            var target = folder.ResolveLinkTarget(returnFinalTarget: true);
            return Path.GetFullPath(target is null ? folder.FullName : target.FullName);
        }
        catch (Exception)
        {
            return string.Empty;
        }
    }

    // One line of a sysfs attribute file, trimmed; empty when it is missing or unreadable.
    private static string ReadValue(string folder, string name)
    {
        try
        {
            var path = Path.Combine(folder, name);
            return File.Exists(path) ? File.ReadAllText(path).Trim() : string.Empty;
        }
        catch (Exception)
        {
            return string.Empty;
        }
    }
}
