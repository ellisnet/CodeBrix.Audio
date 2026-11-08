using System;
using System.Buffers.Binary;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using CodeBrix.Audio.Engine.Backends.MiniAudio;
using CodeBrix.Audio.Engine.Backends.MiniAudio.Enums;
using SilverAssertions;
using SilverAssertions.Collections;
using SilverAssertions.Primitives;
using Xunit;

namespace CodeBrix.Audio.Engine.Tests;

/// <summary>
/// Tests for <see cref="MiniAudioDeviceId"/>, against synthetic <c>ma_device_id</c> unions laid out exactly as
/// miniaudio.h declares them - so every backend is covered on every platform, with no device needed.
/// </summary>
public class MiniAudioDeviceIdTests
{
    private static byte[] NewId() => new byte[MiniAudioDeviceId.SizeInBytes];

    private static byte[] Utf8Id(string value, int capacity = MiniAudioDeviceId.SizeInBytes)
    {
        var id = NewId();
        var bytes = Encoding.UTF8.GetBytes(value);
        bytes.AsSpan(0, Math.Min(bytes.Length, capacity)).CopyTo(id);
        return id;
    }

    [Fact]
    public void Decode_reads_a_wasapi_endpoint_id_as_utf16()
    {
        //Arrange
        const string endpoint = "{0.0.1.00000000}.{8c3b2f4e-1d2a-4b5c-9e6f-0a1b2c3d4e5f}";
        var id = NewId();
        for (var i = 0; i < endpoint.Length; i++) BinaryPrimitives.WriteUInt16LittleEndian(id.AsSpan(i * 2), endpoint[i]);

        //Act
        var decoded = MiniAudioDeviceId.Decode(id, MiniAudioBackend.Wasapi);

        //Assert
        decoded.Should().Be(endpoint);
    }

    [Fact]
    public void Decode_stops_a_wasapi_id_at_its_64_code_unit_buffer()
    {
        //Arrange - 64 non-zero code units with no terminator, followed by bytes that belong to other members
        var id = NewId();
        for (var i = 0; i < 64; i++) BinaryPrimitives.WriteUInt16LittleEndian(id.AsSpan(i * 2), 'w');
        id[130] = (byte)'x';

        //Act
        var decoded = MiniAudioDeviceId.Decode(id, MiniAudioBackend.Wasapi);

        //Assert
        decoded.Should().Be(new string('w', 64));
    }

    [Fact]
    public void Decode_reads_a_pulseaudio_source_name()
    {
        //Arrange
        const string source = "alsa_input.usb-046d_HD_Pro_Webcam_C922_ABCD1234-02.analog-stereo";

        //Act
        var decoded = MiniAudioDeviceId.Decode(Utf8Id(source), MiniAudioBackend.PulseAudio);

        //Assert
        decoded.Should().Be(source);
    }

    [Fact]
    public void Decode_reads_a_coreaudio_uid()
    {
        //Arrange
        const string uid = "AppleUSBAudioEngine:Logitech:C922 Pro Stream Webcam:ABCD1234:3";

        //Act
        var decoded = MiniAudioDeviceId.Decode(Utf8Id(uid), MiniAudioBackend.CoreAudio);

        //Assert
        decoded.Should().Be(uid);
    }

    [Fact]
    public void Decode_reports_a_simplified_alsa_hardware_id_as_its_hw_name()
    {
        //Act
        var decoded = MiniAudioDeviceId.Decode(Utf8Id(":2,0"), MiniAudioBackend.Alsa);

        //Assert
        decoded.Should().Be("hw:2,0");
    }

    [Theory]
    [InlineData("default")]
    [InlineData("pipewire")]
    [InlineData("plughw:CARD=C922,DEV=0")]
    public void Decode_reports_other_alsa_names_unchanged(string name)
    {
        //Act
        var decoded = MiniAudioDeviceId.Decode(Utf8Id(name), MiniAudioBackend.Alsa);

        //Assert
        decoded.Should().Be(name);
    }

    [Fact]
    public void Decode_formats_a_directsound_guid_in_braces()
    {
        //Arrange
        var guid = Guid.Parse("01234567-89ab-cdef-0123-456789abcdef");
        var id = NewId();
        guid.TryWriteBytes(id);

        //Act
        var decoded = MiniAudioDeviceId.Decode(id, MiniAudioBackend.DirectSound);

        //Assert
        decoded.Should().Be("{01234567-89ab-cdef-0123-456789abcdef}");
    }

    [Theory]
    [InlineData(MiniAudioBackend.WinMm, 3, "3")]
    [InlineData(MiniAudioBackend.OpenSl, unchecked((int)0xFFFFFFFE), "4294967294")]
    [InlineData(MiniAudioBackend.AAudio, -1, "-1")]
    [InlineData(MiniAudioBackend.Jack, 0, "0")]
    [InlineData(MiniAudioBackend.Null, 7, "7")]
    public void Decode_formats_integer_ids_in_decimal(MiniAudioBackend backend, int raw, string expected)
    {
        //Arrange
        var id = NewId();
        BinaryPrimitives.WriteInt32LittleEndian(id, raw);

        //Act
        var decoded = MiniAudioDeviceId.Decode(id, backend);

        //Assert
        decoded.Should().Be(expected);
    }

    [Fact]
    public void Decode_stops_an_oss_id_at_its_64_byte_buffer()
    {
        //Arrange
        var id = Utf8Id(new string('d', 100));

        //Act
        var decoded = MiniAudioDeviceId.Decode(id, MiniAudioBackend.Oss);

        //Assert
        decoded.Should().Be(new string('d', 64));
    }

    [Fact]
    public void Decode_reads_an_unterminated_256_byte_string_in_full()
    {
        //Arrange
        var id = Utf8Id(new string('p', 300));

        //Act
        var decoded = MiniAudioDeviceId.Decode(id, MiniAudioBackend.PulseAudio);

        //Assert
        decoded.Should().Be(new string('p', 256));
    }

    [Theory]
    [InlineData(MiniAudioBackend.Wasapi)]
    [InlineData(MiniAudioBackend.PulseAudio)]
    [InlineData(MiniAudioBackend.Alsa)]
    [InlineData(MiniAudioBackend.CoreAudio)]
    public void Decode_returns_null_for_an_empty_string_id(MiniAudioBackend backend)
    {
        //Act
        var decoded = MiniAudioDeviceId.Decode(NewId(), backend);

        //Assert
        decoded.Should().BeNull();
    }

    [Fact]
    public void Decode_returns_null_for_a_custom_backend()
    {
        //Act
        var decoded = MiniAudioDeviceId.Decode(Utf8Id("anything"), MiniAudioBackend.Custom);

        //Assert
        decoded.Should().BeNull();
    }

    [Fact]
    public void Decode_returns_null_for_a_null_pointer()
    {
        //Act
        var decoded = MiniAudioDeviceId.Decode(IntPtr.Zero, MiniAudioBackend.PulseAudio);

        //Assert
        decoded.Should().BeNull();
    }

    [Fact]
    public void Decode_reads_a_native_id_through_a_pointer()
    {
        //Arrange
        var id = Utf8Id("alsa_input.pci-0000_00_1f.3.analog-stereo");
        var pointer = Marshal.AllocHGlobal(id.Length);
        try
        {
            Marshal.Copy(id, 0, pointer, id.Length);

            //Act
            var decoded = MiniAudioDeviceId.Decode(pointer, MiniAudioBackend.PulseAudio);

            //Assert
            decoded.Should().Be("alsa_input.pci-0000_00_1f.3.analog-stereo");
        }
        finally
        {
            Marshal.FreeHGlobal(pointer);
        }
    }

    [Fact]
    public void BackendName_is_a_distinct_lower_case_name_for_every_backend()
    {
        //Act
        var names = Enum.GetValues<MiniAudioBackend>().Select(MiniAudioDeviceId.BackendName).ToArray();

        //Assert
        names.Should().OnlyHaveUniqueItems();
        names.All(n => n.Length > 0 && n == n.ToLowerInvariant()).Should().BeTrue();
        MiniAudioDeviceId.BackendName(MiniAudioBackend.Wasapi).Should().Be("wasapi");
        MiniAudioDeviceId.BackendName(MiniAudioBackend.PulseAudio).Should().Be("pulseaudio");
        MiniAudioDeviceId.BackendName(MiniAudioBackend.Alsa).Should().Be("alsa");
        MiniAudioDeviceId.BackendName(MiniAudioBackend.CoreAudio).Should().Be("coreaudio");
    }
}
