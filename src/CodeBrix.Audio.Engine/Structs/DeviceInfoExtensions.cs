namespace CodeBrix.Audio.Engine.Structs;

/// <summary>
/// Finds a device in a device list (<see cref="Abstracts.AudioEngine.PlaybackDevices"/>,
/// <see cref="Abstracts.AudioEngine.CaptureDevices"/>) by its hardware identity.
/// </summary>
public static class DeviceInfoExtensions
{
    /// <summary>
    /// The first device in <paramref name="devices"/> whose hardware is the USB device with the given vendor and
    /// product id, or null when there is none.
    /// </summary>
    /// <param name="devices">The devices to search, in the engine's enumeration order.</param>
    /// <param name="vendorId">The USB vendor id, for example <c>0x04e8</c>.</param>
    /// <param name="productId">The USB product id, for example <c>0x7083</c>.</param>
    /// <returns>The first matching device, or null - also when no device's identity is known on this platform
    /// (see <see cref="DeviceInfo.Transport"/>).</returns>
    /// <exception cref="ArgumentNullException"><paramref name="devices"/> is null.</exception>
    /// <remarks>
    /// One USB sound card can appear more than once in a list (the <c>alsa</c> backend lists each of its PCM
    /// devices, and a card can have several outputs), so when the choice matters, filter on the other members
    /// too. Run <see cref="Abstracts.AudioEngine.UpdateAudioDevicesInfo"/> first: the lists are empty until it has.
    /// <code>
    /// engine.UpdateAudioDevicesInfo();
    /// DeviceInfo? headset = engine.PlaybackDevices.FindByUsbId(0x04e8, 0x7083);
    /// using var device = engine.InitializePlaybackDevice(headset, format);   // null: the default device
    /// </code>
    /// </remarks>
    public static DeviceInfo? FindByUsbId(this IEnumerable<DeviceInfo> devices, ushort vendorId, ushort productId)
    {
        ArgumentNullException.ThrowIfNull(devices);
        foreach (var device in devices)
        {
            if (device.IsUsbDevice(vendorId, productId)) return device;
        }
        return null;
    }

    /// <summary>
    /// The first device in <paramref name="devices"/> whose hardware is the Bluetooth device with the given
    /// address, or null when there is none.
    /// </summary>
    /// <param name="devices">The devices to search, in the engine's enumeration order.</param>
    /// <param name="address">The Bluetooth device address, for example <c>00:1B:66:AB:CD:EF</c>; upper or lower
    /// case, with <c>:</c> or <c>-</c> between the bytes.</param>
    /// <returns>The first matching device, or null - also when <paramref name="address"/> is not a full, valid
    /// address (see <see cref="DeviceInfo.NormalizeBluetoothAddress"/>) and when no device's address is known on
    /// this platform (see <see cref="DeviceInfo.BluetoothAddress"/>).</returns>
    /// <exception cref="ArgumentNullException"><paramref name="devices"/> or <paramref name="address"/> is
    /// null.</exception>
    /// <remarks>
    /// The address stays the same when the device reconnects, while its operating-system id may not, so it is the
    /// thing to remember. A Bluetooth headset appears in both <see cref="Abstracts.AudioEngine.PlaybackDevices"/>
    /// and <see cref="Abstracts.AudioEngine.CaptureDevices"/> with the same address (search the list for the
    /// direction wanted), and is missing from both while it is disconnected.
    /// <code>
    /// engine.UpdateAudioDevicesInfo();
    /// DeviceInfo? headphones = engine.PlaybackDevices.FindByBluetoothAddress("00:1B:66:AB:CD:EF");
    /// using var device = engine.InitializePlaybackDevice(headphones, format);   // null: the default device
    /// </code>
    /// </remarks>
    public static DeviceInfo? FindByBluetoothAddress(this IEnumerable<DeviceInfo> devices, string address)
    {
        ArgumentNullException.ThrowIfNull(devices);
        ArgumentNullException.ThrowIfNull(address);
        var normalized = DeviceInfo.NormalizeBluetoothAddress(address);
        if (normalized.Length == 0) return null;
        foreach (var device in devices)
        {
            if (device.MatchesBluetoothAddress(normalized)) return device;
        }
        return null;
    }
}
