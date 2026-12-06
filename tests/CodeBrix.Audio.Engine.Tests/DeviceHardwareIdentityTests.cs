using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using CodeBrix.Audio.Engine.Backends.MiniAudio;
using CodeBrix.Audio.Engine.Backends.MiniAudio.Identity;
using CodeBrix.Audio.Engine.Enums;
using CodeBrix.Audio.Engine.Structs;
using SilverAssertions;
using SilverAssertions.Collections;
using SilverAssertions.Numeric;
using SilverAssertions.Primitives;
using Xunit;

namespace CodeBrix.Audio.Engine.Tests;

/// <summary>
/// Tests for the hardware identity of enumerated devices (<see cref="DeviceInfo.Transport"/>,
/// <see cref="DeviceInfo.UsbVendorId"/>, <see cref="DeviceInfo.UsbProductId"/>, <see cref="DeviceInfo.UsbSerialNumber"/>,
/// <see cref="DeviceInfo.HardwarePath"/>, <see cref="DeviceInfo.BluetoothAddress"/>), <see cref="DeviceInfoExtensions.FindByUsbId"/>,
/// <see cref="DeviceInfoExtensions.FindByBluetoothAddress"/> and the Linux readers
/// behind them. The readers run against a fixture sysfs tree and fixture sound-server properties, so no device and
/// no particular hardware is needed; the one test that enumerates real devices opens none and asserts only rules
/// every device must follow.
/// </summary>
public class DeviceHardwareIdentityTests
{
    private const string UsbCardSysfsPath = "/devices/pci0000:00/0000:00:14.0/usb1/1-8/1-8.2/1-8.2:1.0/sound/card0";
    private const string PciCardSysfsPath = "/devices/pci0000:00/0000:00:1f.3/sound/card1";
    private const string FixtureSerial = "TEST0001";

    [Fact]
    public void A_default_DeviceInfo_has_an_unknown_identity()
    {
        //Arrange
        var device = default(DeviceInfo);

        //Act / Assert
        device.Transport.Should().Be(DeviceTransport.Unknown);
        device.UsbVendorId.Should().BeNull();
        device.UsbProductId.Should().BeNull();
        device.UsbSerialNumber.Should().Be(string.Empty);
        device.HardwarePath.Should().Be(string.Empty);
        device.IsUsbDevice(0x04e8, 0x7083).Should().BeFalse();
        device.BluetoothAddress.Should().Be(string.Empty);
        device.IsBluetoothDevice("C8:7B:23:09:CF:26").Should().BeFalse();
    }

    [Fact]
    public void FindByUsbId_returns_the_first_device_with_both_ids_or_null()
    {
        //Arrange
        var devices = new[]
        {
            new DeviceInfo { Name = "built-in", Transport = DeviceTransport.Pci },
            new DeviceInfo { Name = "other usb", Transport = DeviceTransport.Usb, UsbVendorId = 0x04e8, UsbProductId = 0x7310 },
            new DeviceInfo { Name = "headset", Transport = DeviceTransport.Usb, UsbVendorId = 0x04e8, UsbProductId = 0x7083 },
            new DeviceInfo { Name = "headset second pcm", Transport = DeviceTransport.Usb, UsbVendorId = 0x04e8, UsbProductId = 0x7083 }
        };

        //Act
        var found = devices.FindByUsbId(0x04e8, 0x7083);
        var absent = devices.FindByUsbId(0x1234, 0x7083);

        //Assert
        found.HasValue.Should().BeTrue();
        found.Value.Name.Should().Be("headset");
        absent.HasValue.Should().BeFalse();
        Assert.Throws<ArgumentNullException>(() => ((IEnumerable<DeviceInfo>)null).FindByUsbId(1, 2));
    }

    [Theory]
    [InlineData("C8:7B:23:09:CF:26", "C8:7B:23:09:CF:26")]
    [InlineData("c8:7b:23:09:cf:26", "C8:7B:23:09:CF:26")]
    [InlineData("C8-7B-23-09-CF-26", "C8:7B:23:09:CF:26")]
    [InlineData("c8-7B-23-09-cF-26", "C8:7B:23:09:CF:26")]
    [InlineData("  00:1b:66:ab:cd:ef\n", "00:1B:66:AB:CD:EF")]
    public void NormalizeBluetoothAddress_returns_upper_case_colon_separated_addresses(string address, string expected) =>
        DeviceInfo.NormalizeBluetoothAddress(address).Should().Be(expected);

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("XX:XX:XX:XX:CF:26")]          // Android without BLUETOOTH_CONNECT
    [InlineData("C8:7B:23:09:CF")]             // too short
    [InlineData("C8:7B:23:09:CF:26:00")]       // too long
    [InlineData("C87B2309CF26")]               // no separators
    [InlineData("C8:7B-23:09:CF:26")]          // mixed separators
    [InlineData("C8_7B_23_09_CF_26")]          // not a separator platforms report
    [InlineData("C8:7B:23:09:CF:2G")]          // not hexadecimal
    [InlineData("C87:B2:30:9C:F2:6")]          // misplaced separators
    [InlineData("00:00:00:00:00:00")]
    [InlineData("FF:FF:FF:FF:FF:FF")]
    [InlineData("02:00:00:00:00:00")]          // Android's placeholder
    public void NormalizeBluetoothAddress_returns_empty_for_anything_but_a_full_valid_address(string address) =>
        DeviceInfo.NormalizeBluetoothAddress(address).Should().Be(string.Empty);

    [Fact]
    public void BluetoothAddress_stores_only_a_normalised_full_address()
    {
        //Arrange / Act
        var lowerCase = new DeviceInfo { BluetoothAddress = "c8-7b-23-09-cf-26" };
        var masked = new DeviceInfo { BluetoothAddress = "XX:XX:XX:XX:CF:26" };
        var cleared = lowerCase with { BluetoothAddress = null };

        //Assert
        lowerCase.BluetoothAddress.Should().Be("C8:7B:23:09:CF:26");
        masked.BluetoothAddress.Should().Be(string.Empty);
        cleared.BluetoothAddress.Should().Be(string.Empty);
    }

    [Fact]
    public void IsBluetoothDevice_matches_the_address_whatever_its_case_and_separator()
    {
        //Arrange
        var headphones = new DeviceInfo { Transport = DeviceTransport.Bluetooth, BluetoothAddress = "C8:7B:23:09:CF:26" };
        var unknown = new DeviceInfo { Transport = DeviceTransport.Bluetooth, BluetoothAddress = "XX:XX:XX:XX:CF:26" };

        //Act / Assert
        headphones.IsBluetoothDevice("C8:7B:23:09:CF:26").Should().BeTrue();
        headphones.IsBluetoothDevice("c8-7b-23-09-cf-26").Should().BeTrue();
        headphones.IsBluetoothDevice("C8:7B:23:09:CF:27").Should().BeFalse();
        headphones.IsBluetoothDevice("XX:XX:XX:XX:CF:26").Should().BeFalse();
        headphones.IsBluetoothDevice(string.Empty).Should().BeFalse();
        unknown.IsBluetoothDevice("XX:XX:XX:XX:CF:26").Should().BeFalse();
        unknown.IsBluetoothDevice("C8:7B:23:09:CF:26").Should().BeFalse();
        Assert.Throws<ArgumentNullException>(() => headphones.IsBluetoothDevice(null));
    }

    [Fact]
    public void FindByBluetoothAddress_returns_the_first_device_with_the_address_or_null()
    {
        //Arrange
        var devices = new[]
        {
            new DeviceInfo { Name = "built-in", Transport = DeviceTransport.Pci },
            new DeviceInfo { Name = "unknown address", Transport = DeviceTransport.Bluetooth },
            new DeviceInfo { Name = "speaker", Transport = DeviceTransport.Bluetooth, BluetoothAddress = "00:1B:66:AB:CD:EF" },
            new DeviceInfo { Name = "headphones", Transport = DeviceTransport.Bluetooth, BluetoothAddress = "C8:7B:23:09:CF:26" },
            new DeviceInfo { Name = "headphones again", Transport = DeviceTransport.Bluetooth, BluetoothAddress = "C8:7B:23:09:CF:26" }
        };

        //Act
        var found = devices.FindByBluetoothAddress("c8-7b-23-09-cf-26");
        var absent = devices.FindByBluetoothAddress("C8:7B:23:09:CF:27");
        var invalid = devices.FindByBluetoothAddress("XX:XX:XX:XX:CF:26");
        var empty = devices.FindByBluetoothAddress(string.Empty);

        //Assert
        found.HasValue.Should().BeTrue();
        found.Value.Name.Should().Be("headphones");
        absent.HasValue.Should().BeFalse();
        invalid.HasValue.Should().BeFalse();
        empty.HasValue.Should().BeFalse();
        Assert.Throws<ArgumentNullException>(() => ((IEnumerable<DeviceInfo>)null).FindByBluetoothAddress("C8:7B:23:09:CF:26"));
        Assert.Throws<ArgumentNullException>(() => devices.FindByBluetoothAddress(null));
    }

    [Theory]
    [InlineData("0x04e8", 0x04e8)]
    [InlineData("04E8", 0x04e8)]
    [InlineData(" 7083\n", 0x7083)]
    [InlineData("0xffff", 0xffff)]
    public void ParseHexId_reads_sound_server_and_sysfs_ids(string text, int expected) =>
        HardwareIdentity.ParseHexId(text).Should().Be((ushort)expected);

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("0x")]
    [InlineData("12345")]
    [InlineData("usb")]
    public void ParseHexId_returns_null_for_anything_else(string text) =>
        HardwareIdentity.ParseHexId(text).Should().BeNull();

    [Theory]
    [InlineData("usb", DeviceTransport.Usb)]
    [InlineData("PCI", DeviceTransport.Pci)]
    [InlineData("bluetooth", DeviceTransport.Bluetooth)]
    [InlineData("firewire", DeviceTransport.FireWire)]
    [InlineData("platform", DeviceTransport.Other)]
    [InlineData("", DeviceTransport.Unknown)]
    [InlineData(null, DeviceTransport.Unknown)]
    public void TransportFromBusName_maps_linux_bus_names(string bus, DeviceTransport expected) =>
        HardwareIdentity.TransportFromBusName(bus).Should().Be(expected);

    [Theory]
    [InlineData("hw:0,0", 0)]
    [InlineData("plughw:1,3", 1)]
    [InlineData("hw:12", 12)]
    [InlineData("hw:CARD=1,DEV=0", 1)]
    [InlineData("front:CARD=Audio,DEV=0", 0)]
    [InlineData("plughw:CARD=\"PCH\",DEV=3", 1)]
    [InlineData("front:CARD=Missing,DEV=0", -1)]
    [InlineData("default", -1)]
    [InlineData("pipewire", -1)]
    [InlineData("sysdefault", -1)]
    public void CardFromAlsaPcmName_finds_the_card_a_pcm_name_refers_to(string pcmName, int expected)
    {
        //Arrange
        using var sysfs = FixtureSysfs.Create();

        //Act
        var card = LinuxSoundCardSysfs.CardFromAlsaPcmName(pcmName, sysfs.Root);

        //Assert
        card.Should().Be(expected);
    }

    [Fact]
    public void FromCardNumber_reads_a_usb_sound_card_from_its_usb_device()
    {
        //Arrange
        using var sysfs = FixtureSysfs.Create();

        //Act
        var identity = LinuxSoundCardSysfs.FromCardNumber(0, sysfs.Root);

        //Assert
        identity.Transport.Should().Be(DeviceTransport.Usb);
        identity.UsbVendorId.Should().Be((ushort)0x04e8);
        identity.UsbProductId.Should().Be((ushort)0x7083);
        identity.UsbSerialNumber.Should().Be(FixtureSerial);
        identity.HardwarePath.Should().Be(sysfs.PathOf("/devices/pci0000:00/0000:00:14.0/usb1/1-8/1-8.2"));
    }

    [Fact]
    public void FromCardNumber_reads_a_pci_sound_card_without_usb_ids()
    {
        //Arrange
        using var sysfs = FixtureSysfs.Create();

        //Act
        var identity = LinuxSoundCardSysfs.FromCardNumber(1, sysfs.Root);

        //Assert
        identity.Transport.Should().Be(DeviceTransport.Pci);
        identity.UsbVendorId.Should().BeNull();
        identity.UsbProductId.Should().BeNull();
        identity.UsbSerialNumber.Should().Be(string.Empty);
        identity.HardwarePath.Should().Be(sysfs.PathOf("/devices/pci0000:00/0000:00:1f.3"));
        identity.BluetoothAddress.Should().Be(string.Empty);
    }

    [Fact]
    public void FromCardNumber_is_unknown_for_a_card_that_does_not_exist()
    {
        //Arrange
        using var sysfs = FixtureSysfs.Create();

        //Act / Assert
        LinuxSoundCardSysfs.FromCardNumber(7, sysfs.Root).IsKnown.Should().BeFalse();
        LinuxSoundCardSysfs.FromCardNumber(-1, sysfs.Root).IsKnown.Should().BeFalse();
        LinuxSoundCardSysfs.FromSysfsPath("/devices/nowhere/sound/card9", sysfs.Root).IsKnown.Should().BeFalse();
    }

    [Fact]
    public void FillFromAlsa_gives_every_pcm_of_a_card_its_identity_and_leaves_plugins_unknown()
    {
        //Arrange
        using var sysfs = FixtureSysfs.Create();
        var devices = new[]
        {
            AlsaDevice("default"),
            AlsaDevice("hw:0,0"),
            AlsaDevice("hw:1,0"),
            AlsaDevice("hw:1,3"),
            AlsaDevice("pipewire")
        };

        //Act
        LinuxDeviceIdentity.FillFromAlsa(devices, sysfs.Root);

        //Assert
        devices[0].Transport.Should().Be(DeviceTransport.Unknown);
        devices[1].IsUsbDevice(0x04e8, 0x7083).Should().BeTrue();
        devices[1].UsbSerialNumber.Should().Be(FixtureSerial);
        devices[2].Transport.Should().Be(DeviceTransport.Pci);
        devices[3].HardwarePath.Should().Be(devices[2].HardwarePath);
        devices[4].Transport.Should().Be(DeviceTransport.Unknown);
        devices[1].OsDeviceId.Should().Be("hw:0,0");
        devices[1].Name.Should().Be("hw:0,0 name");
        devices.FindByUsbId(0x04e8, 0x7083).Value.OsDeviceId.Should().Be("hw:0,0");
    }

    [Theory]
    [InlineData("0x04e8", "0x7083")]   // PipeWire's PulseAudio server
    [InlineData("04e8", "7083")]       // PulseAudio
    public void FillFromPulse_takes_usb_ids_from_the_sound_server_and_completes_them_from_sysfs(string vendor, string product)
    {
        //Arrange
        using var sysfs = FixtureSysfs.Create();
        const string sink = "alsa_output.usb-Generic_USB_Audio_TEST0001-00.analog-stereo";
        var properties = new Dictionary<string, Dictionary<string, string>>
        {
            [sink] = new()
            {
                ["device.bus"] = "usb",
                ["device.vendor.id"] = vendor,
                ["device.product.id"] = product,
                ["sysfs.path"] = UsbCardSysfsPath,
                ["api.alsa.card"] = "0"
            }
        };
        var devices = new[] { PulseDevice(sink), PulseDevice("alsa_output.unknown-sink") };

        //Act
        LinuxDeviceIdentity.FillFromPulse(devices, properties, sysfs.Root);

        //Assert
        devices[0].Transport.Should().Be(DeviceTransport.Usb);
        devices[0].UsbVendorId.Should().Be((ushort)0x04e8);
        devices[0].UsbProductId.Should().Be((ushort)0x7083);
        devices[0].UsbSerialNumber.Should().Be(FixtureSerial);
        devices[0].HardwarePath.Should().Be(sysfs.PathOf("/devices/pci0000:00/0000:00:14.0/usb1/1-8/1-8.2"));
        devices[1].Transport.Should().Be(DeviceTransport.Unknown);
    }

    [Fact]
    public void FromPulseProperties_never_reports_pci_ids_as_usb_ids()
    {
        //Arrange
        using var sysfs = FixtureSysfs.Create();
        var properties = new Dictionary<string, string>
        {
            ["device.bus"] = "pci",
            ["device.vendor.id"] = "0x8086",
            ["device.product.id"] = "0x7ad0",
            ["sysfs.path"] = PciCardSysfsPath
        };

        //Act
        var identity = LinuxDeviceIdentity.FromPulseProperties(properties, sysfs.Root);

        //Assert
        identity.Transport.Should().Be(DeviceTransport.Pci);
        identity.UsbVendorId.Should().BeNull();
        identity.UsbProductId.Should().BeNull();
        identity.HardwarePath.Should().Be(sysfs.PathOf("/devices/pci0000:00/0000:00:1f.3"));
    }

    [Fact]
    public void FromPulseProperties_uses_the_alsa_card_when_there_is_no_sysfs_path()
    {
        //Arrange
        using var sysfs = FixtureSysfs.Create();
        var properties = new Dictionary<string, string> { ["alsa.card"] = "0" };

        //Act
        var identity = LinuxDeviceIdentity.FromPulseProperties(properties, sysfs.Root);

        //Assert
        identity.Transport.Should().Be(DeviceTransport.Usb);
        identity.UsbVendorId.Should().Be((ushort)0x04e8);
        identity.UsbProductId.Should().Be((ushort)0x7083);
    }

    [Fact]
    public void FromPulseProperties_reports_a_bluetooth_device_without_a_sound_card()
    {
        //Arrange
        var properties = new Dictionary<string, string> { ["device.bus"] = "bluetooth" };

        //Act
        var identity = LinuxDeviceIdentity.FromPulseProperties(properties, "/nonexistent-sysfs-root");

        //Assert
        identity.Transport.Should().Be(DeviceTransport.Bluetooth);
        identity.UsbVendorId.Should().BeNull();
        identity.HardwarePath.Should().Be(string.Empty);
        identity.BluetoothAddress.Should().Be(string.Empty);
    }

    [Fact]
    public void FillFromPulse_reads_the_bluetooth_address_of_pipewire_and_pulseaudio_devices()
    {
        //Arrange - PipeWire's PulseAudio server names the node after api.bluez5.address and may carry no device.bus;
        // PulseAudio's bluez5 modules set device.bus, device.api "bluez" and device.string to the address.
        const string pipeWireSink = "bluez_output.C8_7B_23_09_CF_26.1";
        const string pulseSink = "bluez_sink.00_1B_66_AB_CD_EF.a2dp_sink";
        var properties = new Dictionary<string, Dictionary<string, string>>
        {
            [pipeWireSink] = new()
            {
                ["device.api"] = "bluez5",
                ["api.bluez5.address"] = "C8:7B:23:09:CF:26"
            },
            [pulseSink] = new()
            {
                ["device.bus"] = "bluetooth",
                ["device.api"] = "bluez",
                ["device.string"] = "00:1b:66:ab:cd:ef"
            }
        };
        var devices = new[] { PulseDevice(pipeWireSink), PulseDevice(pulseSink) };

        //Act
        LinuxDeviceIdentity.FillFromPulse(devices, properties, "/nonexistent-sysfs-root");

        //Assert
        devices[0].Transport.Should().Be(DeviceTransport.Bluetooth);
        devices[0].BluetoothAddress.Should().Be("C8:7B:23:09:CF:26");
        devices[1].Transport.Should().Be(DeviceTransport.Bluetooth);
        devices[1].BluetoothAddress.Should().Be("00:1B:66:AB:CD:EF");
        devices.FindByBluetoothAddress("c8:7b:23:09:cf:26").Value.OsDeviceId.Should().Be(pipeWireSink);
    }

    [Theory]
    [InlineData("bluez_output.C8_7B_23_09_CF_26.1", "C8:7B:23:09:CF:26")]
    [InlineData("bluez_input.C8_7B_23_09_CF_26.0", "C8:7B:23:09:CF:26")]
    [InlineData("bluez_output_internal.C8_7B_23_09_CF_26.2", "C8:7B:23:09:CF:26")]
    [InlineData("bluez_sink.c8_7b_23_09_cf_26.a2dp_sink", "C8:7B:23:09:CF:26")]
    [InlineData("bluez_output.bluez_card_Headphones.1", "")]   // node named after device.name: no address
    [InlineData("alsa_output.pci-0000_00_1f.3.analog-stereo", "")]
    [InlineData("", "")]
    public void FromPulseProperties_falls_back_to_the_address_in_a_bluetooth_device_name(string name, string expected)
    {
        //Arrange
        var properties = new Dictionary<string, string> { ["device.bus"] = "bluetooth" };

        //Act
        var identity = LinuxDeviceIdentity.FromPulseProperties(properties, "/nonexistent-sysfs-root", name);

        //Assert
        identity.Transport.Should().Be(DeviceTransport.Bluetooth);
        identity.BluetoothAddress.Should().Be(expected);
    }

    [Fact]
    public void FromPulseProperties_prefers_the_address_property_and_skips_invalid_values()
    {
        //Arrange
        var properties = new Dictionary<string, string>
        {
            ["device.bus"] = "bluetooth",
            ["api.bluez5.address"] = "not an address",
            ["device.string"] = "C8:7B:23:09:CF:26"
        };

        //Act
        var identity = LinuxDeviceIdentity.FromPulseProperties(properties, "/nonexistent-sysfs-root",
            "bluez_output.00_1B_66_AB_CD_EF.1");

        //Assert
        identity.BluetoothAddress.Should().Be("C8:7B:23:09:CF:26");
    }

    [Fact]
    public void FromPulseProperties_never_reads_a_bluetooth_address_for_other_hardware()
    {
        //Arrange - an ALSA sink's device.string is its card, and a name could look like anything
        using var sysfs = FixtureSysfs.Create();
        var properties = new Dictionary<string, string>
        {
            ["device.bus"] = "pci",
            ["device.api"] = "alsa",
            ["device.string"] = "C8:7B:23:09:CF:26",
            ["sysfs.path"] = PciCardSysfsPath
        };

        //Act
        var identity = LinuxDeviceIdentity.FromPulseProperties(properties, sysfs.Root, "bluez_output.C8_7B_23_09_CF_26.1");

        //Assert
        identity.Transport.Should().Be(DeviceTransport.Pci);
        identity.BluetoothAddress.Should().Be(string.Empty);
    }

    [Fact]
    public void FromPulseProperties_is_unknown_for_a_virtual_sink()
    {
        //Act
        var identity = LinuxDeviceIdentity.FromPulseProperties(new Dictionary<string, string>(), "/nonexistent-sysfs-root");

        //Assert
        identity.IsKnown.Should().BeFalse();
    }

    [Fact]
    public void Pulse_device_info_prefix_matches_the_client_library_layout()
    {
        Assert.SkipUnless(IntPtr.Size == 8, "The offsets below are those of a 64-bit process.");

        //Act / Assert - pa_sink_info / pa_source_info as laid out by a 64-bit C compiler (see miniaudio.h's
        // ma_pa_sink_info): name 0, index 8, description 16, sample_spec 24 (12 bytes), channel_map 36 (132),
        // owner_module 168, volume 172 (132), mute 304, monitor 308, monitor name 312, latency 320, driver 328,
        // flags 336, proplist 344.
        Marshal.OffsetOf<PulseAudioDeviceProperties.DeviceInfoHead>(nameof(PulseAudioDeviceProperties.DeviceInfoHead.ChannelMap)).ToInt32().Should().Be(36);
        Marshal.OffsetOf<PulseAudioDeviceProperties.DeviceInfoHead>(nameof(PulseAudioDeviceProperties.DeviceInfoHead.Volume)).ToInt32().Should().Be(172);
        Marshal.OffsetOf<PulseAudioDeviceProperties.DeviceInfoHead>(nameof(PulseAudioDeviceProperties.DeviceInfoHead.MonitorIndex)).ToInt32().Should().Be(308);
        Marshal.OffsetOf<PulseAudioDeviceProperties.DeviceInfoHead>(nameof(PulseAudioDeviceProperties.DeviceInfoHead.Proplist)).ToInt32().Should().Be(344);
    }

    [Fact]
    public void UpdateAudioDevicesInfo_reports_a_consistent_hardware_identity()
    {
        //Arrange - enumeration only: no device is opened
        using var engine = new MiniAudioEngine();

        //Act
        engine.UpdateAudioDevicesInfo();

        //Assert
        var output = TestContext.Current.TestOutputHelper;
        output?.WriteLine($"active backend: {engine.ActiveBackend}");
        foreach (var device in engine.PlaybackDevices.Concat(engine.CaptureDevices))
        {
            output?.WriteLine($"  {device.OsDeviceId}: {device.Transport} usb={device.UsbVendorId:x4}:{device.UsbProductId:x4} " +
                              $"serial={(device.UsbSerialNumber.Length > 0 ? "(present)" : "")} path={device.HardwarePath} " +
                              $"bluetooth={device.BluetoothAddress}");
            device.UsbSerialNumber.Should().NotBeNull();
            device.HardwarePath.Should().NotBeNull();
            device.BluetoothAddress.Should().NotBeNull();
            if (device.BluetoothAddress.Length > 0)
                device.Transport.Should().Be(DeviceTransport.Bluetooth);
            if (device.UsbVendorId.HasValue || device.UsbProductId.HasValue || device.UsbSerialNumber.Length > 0)
                device.Transport.Should().Be(DeviceTransport.Usb);
            if (device.HardwarePath.Length > 0)
                device.Transport.Should().NotBe(DeviceTransport.Unknown);
        }
    }

    private static DeviceInfo AlsaDevice(string pcm) => new() { Name = pcm + " name", OsDeviceId = pcm, OsDeviceIdBackend = "alsa" };

    private static DeviceInfo PulseDevice(string name) => new() { Name = name, OsDeviceId = name, OsDeviceIdBackend = "pulseaudio" };

    /// <summary>
    /// A miniature sysfs: one USB sound card (card0, id "Audio", USB device 04e8:7083) and one PCI sound card
    /// (card1, id "PCH"), with the class links and subsystem links laid out as Linux lays them out.
    /// </summary>
    private sealed class FixtureSysfs : IDisposable
    {
        public string Root { get; }

        private FixtureSysfs(string root) => Root = root;

        public static FixtureSysfs Create()
        {
            Assert.SkipUnless(OperatingSystem.IsLinux() || OperatingSystem.IsMacOS(),
                "The fixture is built from symbolic links, which need no privileges on Unix.");

            var root = Directory.CreateTempSubdirectory("codebrix-audio-sysfs-").FullName;
            var fixture = new FixtureSysfs(root);

            fixture.Folder("/bus/usb");
            fixture.Folder("/bus/pci");

            const string usbDevice = "/devices/pci0000:00/0000:00:14.0/usb1/1-8/1-8.2";
            fixture.File(usbDevice + "/idVendor", "04e8\n");
            fixture.File(usbDevice + "/idProduct", "7083\n");
            fixture.File(usbDevice + "/serial", FixtureSerial + "\n");
            fixture.Link(usbDevice + "/subsystem", "../../../../../../bus/usb");
            fixture.Link(usbDevice + "/1-8.2:1.0/subsystem", "../../../../../../../bus/usb");
            fixture.File(UsbCardSysfsPath + "/id", "Audio\n");
            fixture.Link(UsbCardSysfsPath + "/device", "../../../1-8.2:1.0");

            const string pciDevice = "/devices/pci0000:00/0000:00:1f.3";
            fixture.File(pciDevice + "/vendor", "0x8086\n");
            fixture.File(pciDevice + "/device", "0x7ad0\n");
            fixture.Link(pciDevice + "/subsystem", "../../../bus/pci");
            fixture.File(PciCardSysfsPath + "/id", "PCH\n");
            fixture.Link(PciCardSysfsPath + "/device", "../../../0000:00:1f.3");

            fixture.Folder("/class/sound");
            fixture.Link("/class/sound/card0", "../.." + UsbCardSysfsPath);
            fixture.Link("/class/sound/card1", "../.." + PciCardSysfsPath);
            return fixture;
        }

        public string PathOf(string sysfsPath) => Path.Combine(Root, sysfsPath.TrimStart('/'));

        public void Dispose()
        {
            try { Directory.Delete(Root, recursive: true); } catch (IOException) { /* best effort */ }
        }

        private void Folder(string sysfsPath) => Directory.CreateDirectory(PathOf(sysfsPath));

        private void File(string sysfsPath, string content)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(PathOf(sysfsPath)));
            System.IO.File.WriteAllText(PathOf(sysfsPath), content);
        }

        private void Link(string sysfsPath, string target)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(PathOf(sysfsPath)));
            System.IO.File.CreateSymbolicLink(PathOf(sysfsPath), target);
        }
    }
}
