using System;
using System.Runtime.InteropServices;
using System.Text;
using CodeBrix.Audio.Engine.Backends.MiniAudio;
using SilverAssertions;
using SilverAssertions.Numeric;
using SilverAssertions.Primitives;
using SilverAssertions.Specialized;
using Xunit;

namespace CodeBrix.Audio.Engine.Tests;

/// <summary>
/// Tests for <see cref="MiniAudioDeviceIdStore"/> - the fence for DeviceInfo.Id pointing into miniaudio's own
/// enumeration list, which the next enumeration reallocates and reorders.
/// </summary>
public class MiniAudioDeviceIdStoreTests
{
    private static IntPtr NativeId(string value)
    {
        var pointer = Marshal.AllocHGlobal(MiniAudioDeviceId.SizeInBytes);
        var bytes = new byte[MiniAudioDeviceId.SizeInBytes];
        Encoding.UTF8.GetBytes(value).CopyTo(bytes, 0);
        Marshal.Copy(bytes, 0, pointer, bytes.Length);
        return pointer;
    }

    [Fact]
    public void Intern_returns_a_copy_that_survives_the_source_being_overwritten_and_freed()
    {
        //Arrange
        using var store = new MiniAudioDeviceIdStore();
        var source = NativeId("alsa_input.usb-webcam");

        //Act
        var copy = store.Intern(source, "alsa_input.usb-webcam");
        Marshal.Copy(new byte[MiniAudioDeviceId.SizeInBytes], 0, source, MiniAudioDeviceId.SizeInBytes);
        Marshal.FreeHGlobal(source);

        //Assert
        copy.Should().NotBe(IntPtr.Zero);
        copy.Should().NotBe(source);
        Marshal.PtrToStringUTF8(copy).Should().Be("alsa_input.usb-webcam");
    }

    [Fact]
    public void Intern_returns_the_same_pointer_when_the_same_device_is_enumerated_again()
    {
        //Arrange
        using var store = new MiniAudioDeviceIdStore();
        var first = NativeId("alsa_input.usb-webcam");
        var second = NativeId("alsa_input.usb-webcam");
        try
        {
            //Act
            var a = store.Intern(first, "alsa_input.usb-webcam");
            var b = store.Intern(second, "alsa_input.usb-webcam");

            //Assert
            a.Should().Be(b);
            store.Count.Should().Be(1);
        }
        finally
        {
            Marshal.FreeHGlobal(first);
            Marshal.FreeHGlobal(second);
        }
    }

    [Fact]
    public void Intern_keeps_different_devices_apart()
    {
        //Arrange
        using var store = new MiniAudioDeviceIdStore();
        var first = NativeId("source-one");
        var second = NativeId("source-two");
        try
        {
            //Act
            var a = store.Intern(first, "source-one");
            var b = store.Intern(second, "source-two");

            //Assert
            a.Should().NotBe(b);
            store.Count.Should().Be(2);
            Marshal.PtrToStringUTF8(b).Should().Be("source-two");
        }
        finally
        {
            Marshal.FreeHGlobal(first);
            Marshal.FreeHGlobal(second);
        }
    }

    [Fact]
    public void Intern_keys_an_undecodable_id_by_its_bytes()
    {
        //Arrange
        using var store = new MiniAudioDeviceIdStore();
        var first = NativeId("x");
        var same = NativeId("x");
        var other = NativeId("y");
        try
        {
            //Act
            var a = store.Intern(first, null);
            var b = store.Intern(same, null);
            var c = store.Intern(other, null);

            //Assert
            a.Should().Be(b);
            c.Should().NotBe(a);
        }
        finally
        {
            Marshal.FreeHGlobal(first);
            Marshal.FreeHGlobal(same);
            Marshal.FreeHGlobal(other);
        }
    }

    [Fact]
    public void Intern_maps_a_null_pointer_to_null()
    {
        //Arrange
        using var store = new MiniAudioDeviceIdStore();

        //Act
        var copy = store.Intern(IntPtr.Zero, null);

        //Assert
        copy.Should().Be(IntPtr.Zero);
        store.Count.Should().Be(0);
    }

    [Fact]
    public void Intern_refuses_after_dispose()
    {
        //Arrange
        var store = new MiniAudioDeviceIdStore();
        store.Dispose();

        //Act
        var act = () => store.Intern(new IntPtr(1), "x");

        //Assert
        act.Should().Throw<ObjectDisposedException>();
    }
}
