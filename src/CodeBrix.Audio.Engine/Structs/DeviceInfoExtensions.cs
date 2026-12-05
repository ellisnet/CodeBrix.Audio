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
}
