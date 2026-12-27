# CodeBrix.Audio.MidiConnect.Android

Android support for [CodeBrix.Audio.MidiConnect](https://github.com/ellisnet/CodeBrix.Audio/blob/main/src/CodeBrix.Audio.MidiConnect/README.md): discover MIDI devices, receive and record the notes a player performs, and send messages or play MIDI files out to hardware instruments, through the MIDI service built into Android.
CodeBrix.Audio.MidiConnect.Android depends only on .NET for Android and CodeBrix.Audio.MidiConnect, and is provided as a .NET for Android library and associated `CodeBrix.Audio.MidiConnect.Android.MitLicenseForever` NuGet package.

CodeBrix.Audio.MidiConnect.Android supports Android applications that target `net11.0-android37.1` and later, running on Android 13 (API 33) and later, on ARM64 and x64.

## Installation

Add this package to your **Android application**:

```
dotnet add package CodeBrix.Audio.MidiConnect.Android.MitLicenseForever
```

It pulls in the following automatically; no version pinning is needed in the consuming project:

* `CodeBrix.Audio.MidiConnect.MitLicenseForever` - the MIDI device library itself, with the whole public API. Both packages are MIT and are published together at the same version; always use the same version of both.

There is nothing to call, register or configure. A `net10.0` library shared between desktop and Android applications references only `CodeBrix.Audio.MidiConnect.MitLicenseForever`; the Android application adds this package.

Windows, macOS and Linux applications do not need this package.

## Sample Code

The code is the same as on every other platform:

```csharp
using System.Linq;
using CodeBrix.Audio.MidiConnect;

using var devices = new MidiDeviceManager();
var selected = devices.GetInputs().First(); // In an app, let the user choose; handle an empty list.
using var input = await devices.OpenInputAsync(selected.Id);
input.MessageReceived += (_, e) => { /* e.Message, e.Timestamp - on a background thread */ };
input.Start();
```

Two things are specific to Android:

* The device must advertise the `android.software.midi` feature. If it does not, finding devices throws a `MidiDeviceException` that says so.
* If this package is missing, creating a `MidiDeviceManager` on Android throws a `PlatformNotSupportedException` that names it.

To also play audio through the device's speakers, the application references `CodeBrix.Audio.Android.ApacheLicenseForever`. MIDI device communication does not need it.

## Documentation

The NuGet package includes `AGENT-README.txt`, a usage guide written for AI coding agents. The API itself is documented in the `AGENT-README.txt` of `CodeBrix.Audio.MidiConnect.MitLicenseForever`:
https://github.com/ellisnet/CodeBrix.Audio/blob/main/src/CodeBrix.Audio.MidiConnect/AGENT-README.txt

## License

CodeBrix.Audio.MidiConnect.Android is licensed under the MIT License - see the
[LICENSE](https://github.com/ellisnet/CodeBrix.Audio/blob/main/LICENSE) file.

For licensing and provenance information about the open source code included in
this package, see [THIRD-PARTY-NOTICES.txt](https://github.com/ellisnet/CodeBrix.Audio/blob/main/THIRD-PARTY-NOTICES.txt).
