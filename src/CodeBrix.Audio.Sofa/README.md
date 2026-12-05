# CodeBrix.Audio.Sofa

Measured head-related transfer functions (HRTFs) for [CodeBrix.Audio](https://github.com/ellisnet/CodeBrix.Audio): load a SOFA / AES69 HRTF file (SimpleFreeFieldHRIR) and use it in place of the built-in analytic head model wherever CodeBrix.Audio renders for headphones - a spatial scene (direct or through its Ambisonic bus), Ambisonic sound-field playback, and surround beds through virtual speakers. Every sound source in a spatial scene is then filtered through the measured ears of a real person or dummy head - usually a clearer sense of front and back, above and below, and of sounds outside the head. The add-on reads the files with its own fully managed reader for the part of HDF5 that SOFA writers use; there is no native code.
CodeBrix.Audio.Sofa depends only on .NET and CodeBrix.Audio, and is provided as a .NET 10 library and associated `CodeBrix.Audio.Sofa.MitLicenseForever` NuGet package.

CodeBrix.Audio.Sofa supports applications and assemblies that target Microsoft .NET version 10.0 and later.
Microsoft .NET version 10.0 is a Long-Term Supported (LTS) version of .NET, and was released on Nov 11, 2025; and will be actively supported by Microsoft until Nov 14, 2028.
Please update your C#/.NET code and projects to the latest LTS version of Microsoft .NET.

## Installation

```
dotnet add package CodeBrix.Audio.Sofa.MitLicenseForever
```

Note that the NuGet package ID and the namespace are different - there is no package named plain `CodeBrix.Audio.Sofa`:

* NuGet package ID: `CodeBrix.Audio.Sofa.MitLicenseForever`
* Assembly and namespace: `CodeBrix.Audio.Sofa` - i.e. `using CodeBrix.Audio.Sofa;`

XML documentation (IntelliSense) ships alongside the assembly. The package targets `net10.0`.

The package pulls in the following automatically; no version pinning is needed in the consuming project:

* `CodeBrix.Audio.Core.MitLicenseForever` - the shared audio library whose spatial scene and head-related rendering seam this package plugs into. Both packages are MIT and are published together at the same version.

To play a scene through speakers or headphones, the application references `CodeBrix.Audio.MitLicenseForever` (Windows, Linux, macOS) as usual. Rendering a scene to a file needs only this package.

### No HRTF data is included

The package contains no measured data. You supply the SOFA files: many public HRTF databases publish them, each under its own licence - some free for any use, some for non-commercial use only, some with attribution requirements. **Check the licence of every file you use or ship** (`SofaFile.License` shows what the file itself says).

## CodeBrix.Audio.Sofa supports:

* Loading - `SofaHrtf.Load(path)` or `Load(stream)` returns a head-related model ready to set on a `SpatialScene`; `SofaHrtf.FromFile` builds models with different settings from one opened file.
* Any output rate - the responses are converted to the scene's sample rate with a high-quality band-limited resampler, once per rate, cached and thread-safe; the file's own delays are applied exactly.
* Smooth movement - the responses of the measurements around a source are blended by direction (or the nearest one is used), and filter changes are crossfaded, so moving sources and turning heads neither click nor "zipper".
* Arrival-time handling - interaural time differences stay inside the responses by default; an option takes each response's arrival time out and interpolates it separately, which keeps the timbre between the measurements of coarse grids.
* Even loudness - sets are normalised so a source straight ahead is as loud as through the analytic head model, so switching between models or files at run time does not jump in level; an extra gain in dB is available.
* Files measured at several distances - the source's distance selects and blends the measured distances.
* Non-conformant files - `MirrorLeftRight` corrects files whose azimuth runs the wrong way round.
* Efficient rendering - direct convolution for short responses and partitioned FFT convolution for long ones, no allocation and no locks on the audio thread; a moving source costs well under one percent of one CPU core at 48 kHz.
* Reading SOFA files - `SofaFile` exposes the responses, delays, sampling rate, measurement positions and global attributes; `SofaDirectionLookup` finds the nearest measurement and interpolation weights for any direction. Files in other SOFA conventions, or using HDF5 features outside the supported set, are refused with a message that names the reason.

## Sample Code

### Use a measured HRTF in a scene

```csharp
using System.Numerics;
using CodeBrix.Audio.Sofa;
using CodeBrix.Audio.Spatial;
using CodeBrix.Audio.Spatial.Motion;
using CodeBrix.Audio.Wave.SampleProviders;

var hrtf = SofaHrtf.Load("my-head.sofa");   // you supply the file; check its licence

var scene = SpatialScene.CreateForSharedOutput(new SpatialSceneOptions { Hrtf = hrtf });
var rattle = SampleBuffer.FromFile("rattle.wav");
var emitter = scene.AddEmitter(rattle, null, new SamplePlaybackOptions { Loop = true });
emitter.Motion = OrbitMotion.AroundListener(radius: 2f, secondsPerTurn: 6f);

using var player = scene.Play();             // headphones
```

### Switch models at run time

```csharp
using CodeBrix.Audio.Spatial.Hrtf;

var kemar = SofaHrtf.Load("kemar.sofa");
var person = SofaHrtf.Load("subject.sofa", new SofaHrtfOptions { GainDb = -1.5f });
kemar.Prepare(scene.SampleRate);             // optional: do the one-off preparation now
person.Prepare(scene.SampleRate);

scene.Hrtf = kemar;                          // crossfades every emitter to the new model
scene.Hrtf = person;
scene.Hrtf = AnalyticHeadModel.Default;      // back to the built-in head
```

### Ambisonics and surround to headphones

```csharp
using CodeBrix.Audio.Sofa;
using CodeBrix.Audio.Spatial;
using CodeBrix.Audio.Spatial.Ambisonics;
using CodeBrix.Audio.Wave;

var hrtf = SofaHrtf.Load("my-head.sofa");

// An AmbiX sound field, rotated by the listener's head, decoded through measured ears
using var field = AmbisonicPlayback.Open("forest-ambix.wav", new AmbisonicPlaybackOptions { Hrtf = hrtf });

// A 5.1 bed on headphones through virtual speakers
using var bed = new AudioFileReader("movie-5.1.wav");
var phones = new VirtualSurroundSampleProvider(bed, new VirtualSurroundOptions { Hrtf = hrtf });
```

### Inspect a file

```csharp
var file = SofaFile.Open("subject.sofa");
Console.WriteLine($"{file.DatabaseName} {file.ListenerShortName}: {file.MeasurementCount} directions, " +
                  $"{file.SampleCount} taps at {file.SamplingRate} Hz. Licence: {file.License}");
var model = SofaHrtf.FromFile(file);
Console.WriteLine(model.Prepare(48000));     // length, convolution, latency, memory and cost
```

## Documentation

The NuGet package includes `AGENT-README.txt`, a complete API reference and usage guide written for AI coding agents - point your agent at that file when it is writing code against this library.

CodeBrix.Audio's own `AGENT-README.txt` covers the spatial scene, emitters, listener, motion, distance and the analytic head model this package plugs into; read that one for them.

Additional sample code and usage examples are available in the `CodeBrix.Audio.Sofa.Tests` project:
https://github.com/ellisnet/CodeBrix.Audio/tree/main/tests/CodeBrix.Audio.Sofa.Tests

## License

CodeBrix.Audio.Sofa is licensed under the MIT License - see the
[LICENSE](https://github.com/ellisnet/CodeBrix.Audio/blob/main/LICENSE) file.

For licensing and provenance information about the open source code included in
this package, see [THIRD-PARTY-NOTICES.txt](https://github.com/ellisnet/CodeBrix.Audio/blob/main/THIRD-PARTY-NOTICES.txt).
