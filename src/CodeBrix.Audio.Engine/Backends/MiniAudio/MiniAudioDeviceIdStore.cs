using System.Runtime.InteropServices;

namespace CodeBrix.Audio.Engine.Backends.MiniAudio;

/// <summary>
/// Engine-owned copies of native <c>ma_device_id</c> values, so a <see cref="CodeBrix.Audio.Engine.Structs.DeviceInfo.Id"/> never
/// points into miniaudio's own device list.
/// </summary>
/// <remarks>
/// <c>sf_get_devices</c> hands back pointers into the context's internal enumeration array, which
/// <c>ma_context_get_devices</c> reallocates and reorders on every enumeration: a DeviceInfo kept from an
/// earlier enumeration could dangle, or silently name a different device, once the list was refreshed (a
/// webcam plugged in, say). Each id is therefore copied into native memory owned here the moment it is
/// enumerated, deduplicated by content so re-enumerating the same device returns the same pointer, and freed
/// only when the engine is disposed. Not thread-safe: enumeration is not either.
/// </remarks>
internal sealed class MiniAudioDeviceIdStore : IDisposable
{
    private readonly Dictionary<string, nint> _copies = new(StringComparer.Ordinal);
    private bool _disposed;

    /// <summary>The number of distinct ids held.</summary>
    public int Count => _copies.Count;

    /// <summary>
    /// Returns an engine-owned copy of the <c>ma_device_id</c> at <paramref name="pDeviceId"/>.
    /// </summary>
    /// <param name="pDeviceId">A native <c>ma_device_id*</c>, valid for <see cref="MiniAudioDeviceId.SizeInBytes"/> bytes.</param>
    /// <param name="key">What identifies the device: its decoded OS id when it has one.</param>
    /// <returns>A pointer that stays valid until this store is disposed; zero for a zero input.</returns>
    public unsafe nint Intern(nint pDeviceId, string? key)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (pDeviceId == nint.Zero) return nint.Zero;

        var source = new ReadOnlySpan<byte>((void*)pDeviceId, MiniAudioDeviceId.SizeInBytes);
        // Without a decodable id the raw bytes are the identity. With one, the bytes past the live member may
        // be uninitialised and differ between enumerations of the same device, so the id is the better key.
        key = key is null ? "raw:" + Convert.ToHexString(source) : "id:" + key;

        if (_copies.TryGetValue(key, out var existing)) return existing;

        var copy = (nint)NativeMemory.AllocZeroed(MiniAudioDeviceId.SizeInBytes);
        source.CopyTo(new Span<byte>((void*)copy, MiniAudioDeviceId.SizeInBytes));
        _copies.Add(key, copy);
        return copy;
    }

    /// <summary>Frees every copy. Any DeviceInfo.Id handed out is invalid afterwards.</summary>
    public unsafe void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        foreach (var copy in _copies.Values) NativeMemory.Free((void*)copy);
        _copies.Clear();
    }
}
