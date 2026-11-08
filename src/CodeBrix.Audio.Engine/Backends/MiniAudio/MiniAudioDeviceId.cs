using System.Buffers.Binary;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using CodeBrix.Audio.Engine.Backends.MiniAudio.Enums;

namespace CodeBrix.Audio.Engine.Backends.MiniAudio;

/// <summary>
/// Reads miniaudio's native <c>ma_device_id</c> union as an operating-system device id string.
/// </summary>
/// <remarks>
/// <c>ma_device_id</c> (miniaudio.h) is a union with one member per backend, and which member is live
/// depends only on the backend the context was initialised with - which <see cref="Native.ContextGetBackend"/>
/// reports. Every member is a fixed-size inline buffer or an integer at offset 0, so the id is decoded here
/// from a copy of its bytes and no native helper is needed. The layout is pinned by the vendored miniaudio
/// header; re-check it whenever miniaudio is re-vendored (MAINTAINER-README.txt says how).
/// </remarks>
internal static class MiniAudioDeviceId
{
    /// <summary>
    /// <c>sizeof(ma_device_id)</c>: the largest members are the 256-byte char arrays (alsa, pulse,
    /// coreaudio, sndio, audio4, custom.s); WASAPI's 64 UTF-16 code units are 128 bytes.
    /// </summary>
    public const int SizeInBytes = 256;

    private const int WasapiCodeUnits = 64;
    private const int OssBytes = 64;
    private const int WebAudioBytes = 32;

    /// <summary>
    /// The stable lower-case name reported as <see cref="CodeBrix.Audio.Engine.Structs.DeviceInfo.OsDeviceIdBackend"/>.
    /// </summary>
    public static string BackendName(MiniAudioBackend backend) => backend switch
    {
        MiniAudioBackend.Wasapi => "wasapi",
        MiniAudioBackend.DirectSound => "directsound",
        MiniAudioBackend.WinMm => "winmm",
        MiniAudioBackend.CoreAudio => "coreaudio",
        MiniAudioBackend.Sndio => "sndio",
        MiniAudioBackend.Audio4 => "audio4",
        MiniAudioBackend.Oss => "oss",
        MiniAudioBackend.PulseAudio => "pulseaudio",
        MiniAudioBackend.Alsa => "alsa",
        MiniAudioBackend.Jack => "jack",
        MiniAudioBackend.AAudio => "aaudio",
        MiniAudioBackend.OpenSl => "opensl",
        MiniAudioBackend.WebAudio => "webaudio",
        MiniAudioBackend.Custom => "custom",
        MiniAudioBackend.Null => "null",
        _ => ((int)backend).ToString(CultureInfo.InvariantCulture)
    };

    /// <summary>
    /// Decodes the live member of a <c>ma_device_id</c> for <paramref name="backend"/>.
    /// </summary>
    /// <param name="id">The id's bytes; at least the live member must be present.</param>
    /// <param name="backend">The backend the owning context runs on.</param>
    /// <returns>The operating-system id, or null for an empty id or a backend whose id has no fixed meaning.</returns>
    public static string? Decode(ReadOnlySpan<byte> id, MiniAudioBackend backend)
    {
        switch (backend)
        {
            case MiniAudioBackend.Wasapi:
                return DecodeUtf16(id, WasapiCodeUnits);

            case MiniAudioBackend.DirectSound:
                if (id.Length < 16) return null;
                // A GUID in its native (Data1/Data2/Data3 little-endian) layout - exactly what Guid(bytes) reads.
                // The all-zero GUID is how miniaudio records the primary (default) DirectSound device.
                return new Guid(id[..16]).ToString("B");

            case MiniAudioBackend.WinMm:
            case MiniAudioBackend.OpenSl:
                return id.Length < 4 ? null : BinaryPrimitives.ReadUInt32LittleEndian(id).ToString(CultureInfo.InvariantCulture);

            case MiniAudioBackend.Jack:
            case MiniAudioBackend.AAudio:
            case MiniAudioBackend.Null:
                return id.Length < 4 ? null : BinaryPrimitives.ReadInt32LittleEndian(id).ToString(CultureInfo.InvariantCulture);

            case MiniAudioBackend.Alsa:
                return NormaliseAlsa(DecodeUtf8(id, SizeInBytes));

            case MiniAudioBackend.PulseAudio:
            case MiniAudioBackend.CoreAudio:
            case MiniAudioBackend.Sndio:
            case MiniAudioBackend.Audio4:
                return DecodeUtf8(id, SizeInBytes);

            case MiniAudioBackend.Oss:
                return DecodeUtf8(id, OssBytes);

            case MiniAudioBackend.WebAudio:
                return DecodeUtf8(id, WebAudioBytes);

            default:
                // Custom backends may store an int, a string or a pointer - there is no way to tell which.
                return null;
        }
    }

    /// <summary>
    /// Copies <see cref="SizeInBytes"/> bytes from a native <c>ma_device_id*</c> and decodes them.
    /// </summary>
    public static unsafe string? Decode(nint pDeviceId, MiniAudioBackend backend)
    {
        if (pDeviceId == nint.Zero) return null;
        return Decode(new ReadOnlySpan<byte>((void*)pDeviceId, SizeInBytes), backend);
    }

    /// <summary>
    /// miniaudio's default ("simplified") ALSA enumeration stores a hardware device as ":card,device" - an
    /// internal shorthand it expands again when opening, choosing the plugin itself. The operating system
    /// knows that device as "hw:card,device", so that is what is reported. Every other ALSA name ("default",
    /// "pipewire", a verbose "plughw:CARD=...,DEV=0" name) is already an ALSA PCM name and is reported as is.
    /// </summary>
    internal static string? NormaliseAlsa(string? alsaId)
    {
        if (alsaId is null) return null;
        if (alsaId.Length > 1 && alsaId[0] == ':' && char.IsAsciiDigit(alsaId[1])) return "hw" + alsaId;
        return alsaId;
    }

    private static string? DecodeUtf8(ReadOnlySpan<byte> id, int capacity)
    {
        var span = id.Length > capacity ? id[..capacity] : id;
        var length = span.IndexOf((byte)0);
        if (length < 0) length = span.Length;
        return length == 0 ? null : Encoding.UTF8.GetString(span[..length]);
    }

    private static string? DecodeUtf16(ReadOnlySpan<byte> id, int capacityCodeUnits)
    {
        var bytes = Math.Min(id.Length, capacityCodeUnits * 2) & ~1;
        var units = MemoryMarshal.Cast<byte, char>(id[..bytes]);
        var length = units.IndexOf('\0');
        if (length < 0) length = units.Length;
        if (length == 0) return null;
        if (BitConverter.IsLittleEndian) return new string(units[..length]);

        var swapped = new char[length];
        for (var i = 0; i < length; i++) swapped[i] = (char)BinaryPrimitives.ReverseEndianness(units[i]);
        return new string(swapped);
    }
}
