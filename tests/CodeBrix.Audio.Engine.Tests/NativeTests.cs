using System;
using System.Linq;
using CodeBrix.Audio.Engine.Backends.MiniAudio;
using CodeBrix.Audio.Engine.Backends.MiniAudio.Enums;
using SilverAssertions;
using SilverAssertions.Collections;
using SilverAssertions.Numeric;
using SilverAssertions.Primitives;
using Xunit;

namespace CodeBrix.Audio.Engine.Tests;

/// <summary>
/// Tests for the backend translation in <see cref="Native"/>: <see cref="MiniAudioBackend"/>'s values are one
/// higher than miniaudio's ma_backend (Null wrapped to 0), and passing them straight through used to ask for
/// the wrong backend and report the wrong one.
/// </summary>
public class NativeTests
{
    [Theory]
    [InlineData(MiniAudioBackend.Wasapi, 0)]
    [InlineData(MiniAudioBackend.DirectSound, 1)]
    [InlineData(MiniAudioBackend.WinMm, 2)]
    [InlineData(MiniAudioBackend.CoreAudio, 3)]
    [InlineData(MiniAudioBackend.Sndio, 4)]
    [InlineData(MiniAudioBackend.Audio4, 5)]
    [InlineData(MiniAudioBackend.Oss, 6)]
    [InlineData(MiniAudioBackend.PulseAudio, 7)]
    [InlineData(MiniAudioBackend.Alsa, 8)]
    [InlineData(MiniAudioBackend.Jack, 9)]
    [InlineData(MiniAudioBackend.AAudio, 10)]
    [InlineData(MiniAudioBackend.OpenSl, 11)]
    [InlineData(MiniAudioBackend.WebAudio, 12)]
    [InlineData(MiniAudioBackend.Custom, 13)]
    [InlineData(MiniAudioBackend.Null, 14)]
    public void BackendToNative_matches_miniaudios_ma_backend(MiniAudioBackend backend, int maBackend)
    {
        //Act / Assert
        Native.BackendToNative(backend).Should().Be(maBackend);
        Native.BackendFromNative(maBackend).Should().Be(backend);
    }

    [Fact]
    public void BackendFromNative_round_trips_every_backend()
    {
        //Act
        var roundTripped = Enum.GetValues<MiniAudioBackend>().Select(b => Native.BackendFromNative(Native.BackendToNative(b)));

        //Assert
        roundTripped.Should().Equal(Enum.GetValues<MiniAudioBackend>());
    }
}
