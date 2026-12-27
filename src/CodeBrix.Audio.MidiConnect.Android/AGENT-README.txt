================================================================================
AGENT-README: CodeBrix.Audio.MidiConnect.Android.MitLicenseForever
================================================================================

PURPOSE
=======
The Android backend of CodeBrix.Audio.MidiConnect. It has NO PUBLIC API: every
type an application uses (MidiDeviceManager, MidiInput, MidiOutput, MidiRecorder,
MidiDevicePlayer...) is in CodeBrix.Audio.MidiConnect, which this package brings
in. Read that package's guide for the API:
https://github.com/ellisnet/CodeBrix.Audio/blob/main/src/CodeBrix.Audio.MidiConnect/AGENT-README.txt

INSTALLATION
============
Add it to the ANDROID APPLICATION project (target net11.0-android37.1 or later;
minimum Android 13 / API 33; ARM64 and x64):

    dotnet add package CodeBrix.Audio.MidiConnect.Android.MitLicenseForever

  * Its only dependency is CodeBrix.Audio.MidiConnect.MitLicenseForever, at the
    same version. Always use the same version of both packages.
  * A net10.0 library shared by desktop and Android applications references only
    CodeBrix.Audio.MidiConnect.MitLicenseForever. Never add this package to it.
  * Windows, macOS and Linux applications never need this package.
  * For audio playback through the device's speakers the application also adds
    CodeBrix.Audio.Android.ApacheLicenseForever. MIDI device I/O does not need it.

USE
===
There is nothing to call, register or configure. new MidiDeviceManager() finds
the backend by itself, in trimmed applications too.

ANDROID SPECIFICS
=================
  * The device must advertise android.software.midi; otherwise enumerating or
    opening ports throws MidiDeviceException.
  * Only MIDI 1.0 byte-stream ports that Android already lists are found: USB
    devices, virtual devices of other applications, and Bluetooth devices that are
    already paired and opened. Pairing is outside the API. No MIDI 2.0 / UMP.
  * An Android OUTPUT port is an application INPUT; MidiConnect already presents
    ports from the application's point of view.
  * Opening is asynchronous in Android. Cancelling OpenInputAsync/OpenOutputAsync
    is safe: a device that opens late is closed.
  * MessageReceived runs on a background thread, never the UI thread.

COMMON MISTAKE
==============
PlatformNotSupportedException from new MidiDeviceManager() on Android, naming this
package: the application references CodeBrix.Audio.MidiConnect.MitLicenseForever
but not this package. Add it to the application project.
