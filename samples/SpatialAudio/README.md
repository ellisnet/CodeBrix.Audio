# SpatialAudio

A console sample for hearing two parts of CodeBrix.Audio:

* the **variable-rate sample player** - one recording loaded once into a `SampleBuffer` and
  played many times, each play at its own rate and gain, mixed by a `SamplePlaybackPool`;
* **spatial (3D) sound** - a `SpatialScene` with a listener and emitters placed and moved in
  space, rendered binaurally for headphones (distance, air absorption, directivity, Doppler,
  occlusion, spatial blend, built-in motions);
* **acoustic locations** - the scene put in a place (a cathedral, a canyon, a car, under water...):
  early reflections from each emitter's position, one shared reverb per place, echoes, room
  resonances, convolution with an impulse response and the hybrid of the two - and the
  heard-from-inside places, where the sound is outside and the listener inside something (the next
  room through a wall, a closed car, under blankets, in the womb...), muffled by a barrier;
* **loudspeakers, Ambisonics and surround to headphones** - the scene panned onto a speaker layout
  (stereo up to 7.1.4) by the 3D panner, Ambisonic sound fields (files or made in code) rotated by
  the head and decoded, many sounds through one Ambisonic bus, a 5.1 bed heard on headphones through
  virtual speakers with head tracking, and perspective correction for flat-screen games;
* **measured HRTFs** - SOFA files you point it at (`--sofa`), switched with the analytic head while
  a scene plays. No HRTF data comes with the sample.

Each **scene** shows one thing. You can listen live and change the scene with keys, or render any
scene to a WAV file. **Use headphones** for the spatial scenes: they are binaural, and their
front/back/above cues mean nothing on loudspeakers.

The sounds are made in code, so the sample carries no audio. You can also point it at a WAV, MP3,
FLAC or Ogg Vorbis file of your own, which then replaces the generated sound in every scene.

## Running it

From the repository root, using the installed .NET 10 SDK:

```sh
dotnet build samples/SpatialAudio -p:GeneratePackageOnBuild=false
dotnet run --project samples/SpatialAudio --no-build -- list
dotnet run --project samples/SpatialAudio --no-build -- play footsteps
dotnet run --project samples/SpatialAudio --no-build -- play many --file ~/sounds/knock.wav
dotnet run --project samples/SpatialAudio --no-build -- play interpolation --device "headset"
dotnet run --project samples/SpatialAudio --no-build -- play orbit --device "headset"
dotnet run --project samples/SpatialAudio --no-build -- render all --output ~/SpatialAudioRenders
dotnet run --project samples/SpatialAudio --no-build -- render footsteps --output ~/SpatialAudioRenders --seconds 10 --seed 7
dotnet run --project samples/SpatialAudio --no-build -- play locations
dotnet run --project samples/SpatialAudio --no-build -- play convolution --ir ~/sounds/hall-ir.wav
dotnet run --project samples/SpatialAudio --no-build -- render-locations --output ~/SpatialAudioRenders/locations
dotnet run --project samples/SpatialAudio --no-build -- play heard-inside --location "Inside a helmet"
dotnet run --project samples/SpatialAudio --no-build -- render-heard-inside --output ~/SpatialAudioRenders/heard-inside
dotnet run --project samples/SpatialAudio --no-build -- render speakers --layout 7.1 --output ~/SpatialAudioRenders
dotnet run --project samples/SpatialAudio --no-build -- play speakers --layout 5.1 --fold
dotnet run --project samples/SpatialAudio --no-build -- play speakers --layout 5.1 --device "USB Audio"
dotnet run --project samples/SpatialAudio --no-build -- fold ~/SpatialAudioRenders/speakers-7.1.wav --output ~/SpatialAudioRenders
dotnet run --project samples/SpatialAudio --no-build -- play ambix-file --ambix ~/sounds/field-ambix.wav
dotnet run --project samples/SpatialAudio --no-build -- play hrtf --sofa ~/hrtf/subject.sofa --sofa ~/hrtf/kemar.sofa
dotnet run --project samples/SpatialAudio --no-build -- play surround51 --sofa-folder ~/hrtf
```

`help` (or no arguments) prints the full command list.

* **play** listens live through the shared output. Each scene prints its keys (`h` prints them
  again); `q`, Escape or Ctrl+C stops. `--device` plays on the first playback device whose name
  contains the text given, and prints the devices it saw; without it the system default is used.
* **render** writes `<scene>.wav` (stereo, 32-bit float) and `<scene>.txt` - what happens when in
  the render, which is what a listener needs when the console is not in front of them - to the
  folder given. Each scene's render runs through a fixed script of the same changes its keys make
  live. The same seed always renders exactly the same file. The output folder must be outside
  this repository; the sample refuses one inside it.
* **render-locations** writes one short `<location>.wav` per built-in acoustic location - the same
  dry phrase, once, then its tail - and `locations.txt` listing them, to the folder given.
* **render-heard-inside** writes one `<location>.wav` per heard-from-inside location as a
  before-and-after: a two-second sampler (kick, hat, snare, two speech-like syllables, a pluck,
  chirps) DRY, then inside the location the same sampler, the broadband phrase, speech-like
  syllables and a drum pattern, and the tail - with `heard-inside.txt` listing each one's barrier
  and levels.
* `--location <name>` starts the `locations` and `heard-inside` scenes at a location, by its name
  (`"Inside a helmet"`) or its file name (`inside-a-helmet`).
* `--ir` gives the convolution and hybrid scenes an impulse-response file of your own (its direct
  sound, taken to be its loudest sample, is trimmed off); without it they use a synthetic
  response made in code, so they need no files.
* **fold** takes a multichannel bed file (a speaker scene's render, or any quad / 5.1 / 7.1 / 5.1.4 /
  7.1.4 file - the layout by channel count, or `--layout`) and writes `<name>-headphones.wav`: the
  bed through virtual speakers for headphones, with the first `--sofa` model if one is given.
* `--layout` picks the loudspeaker layout of the `speakers` scene: `stereo`, `quad`, `5.1`, `7.1`,
  `5.1.2`, `5.1.4` or `7.1.4` (default `5.1`). Its render is `speakers-<layout>.wav`, one channel
  per speaker in WAV channel order (WAVE_FORMAT_EXTENSIBLE with the channel mask). Played live it
  opens the `--device` (or the default device) with that many channels through the bundled engine
  (the shared output is stereo); `--fold` instead hears it on headphones through virtual speakers,
  live or rendered (`speakers-<layout>-headphones.wav`).
* `--sofa <file>` (repeatable) and `--sofa-folder <folder>` load SOFA files as measured HRTFs; in
  the scenes that use a head model, `m` switches between the analytic head and each of them while
  it plays. The files stay where they are; nothing is copied.
* `--ambix <file>` gives the `ambix-file` scene an AmbiX file of your own (ACN order, SN3D; 4, 9 or
  16 channels; WAV, FLAC or Ogg Vorbis). Without it the scene makes a third-order field in code.
* `--rate` sets the output sample rate (default 48000). The generated sounds are recorded at
  44100 Hz on purpose, so every play also exercises the player's sample-rate compensation (the
  spatial scenes add their sounds as `SampleBuffer` emitters, which play through the same player).

## Scenes

| Scene | What it shows | Keys |
|-------|---------------|------|
| `footsteps` | One footstep repeated at a walking pace: identical repeats (mechanical), then with seeded variation of pitch, level and start point. | `v` variation on/off, `+`/`-` pitch range, `[`/`]` pace, `i` interpolation |
| `many` | One plucked-string recording started at a rising rate until well over a hundred plays overlap, all reading the one buffer. | `+`/`-` plays per second, `s` stop all, `i` interpolation |
| `interpolation` | A bright tone transposed up to two octaves, as an arpeggio and a slow glide, alternating Catmull-Rom (the default) and windowed-sinc interpolation. | `i` interpolation for the next phrase |
| `orbit` | A rattle circling the head on an orbit motion: around, faster, further away, then over the head. | `+`/`-` speed, `[`/`]` distance, `r` reverse, `u` horizontal/overhead, `d` Doppler |
| `approach` | Chirps coming in along a line from 30 m to 1 m and back out; then faster, with Doppler. | `+`/`-` speed, `[`/`]` start distance, `d` Doppler |
| `flyby` | An engine passing left to right at 40 m/s: four passes with Doppler, four without. | `d` Doppler, `+`/`-` speed, `[`/`]` pass distance |
| `directivity` | A rattle turning on the spot in front of the listener: sound cone, cardioid, omnidirectional. | `c` pattern, space stop/start, `+`/`-` turn speed |
| `headturn` | Three sounds fixed in the room while the listener's head turns left, stops, and turns back. | space stop/start, `b` direction, `+`/`-` turn speed |
| `crowd` | Five emitters at once, each on its own motion; one pauses and resumes, one is removed and added back. | `p` pause, `x` remove/add, `d` Doppler |
| `wall` | Occlusion: a wall toggled between the listener and a sound (wall, half, curtain, solid), then a sound walking behind a wall's edge with volumetric occlusion. | `w` wall, `o` half, `t` transmission, `v` behind the edge |
| `blend` | Spatial blend sweeping an orbiting sound between fully placed and plain centred stereo. | `b` sweep / 0 / 1 |
| `locations` | One dry phrase through every built-in acoustic location in turn, five seconds each (nearer, and turned down to the same direct level, in the small rooms), the heard-from-inside places last. | `n` next, `b` back, `i` jump to the heard-from-inside places, space stop/start stepping, `r` reverb send |
| `heard-inside` | The heard-from-inside places in turn (the sound outside, the listener inside something), each as a before-and-after: a short sampler dry, then speech-like, percussive and broadband material inside. | `n` next, `b` back (straight inside), `d` dry / inside, space stop/start stepping |
| `walk` | Footsteps and a calling sound: a living room, into a large cave (a two-second crossfade between the two reverbs), and back. | `c` cave / room |
| `custom-location` | An application's own location described physically (a vaulted wine cellar from its size and materials), registered by name; derived copies of it and of the cathedral. | `n` next |
| `convolution` | Dry, then convolution with an impulse response (yours with `--ir`, otherwise a synthetic one), then dry again. | `c` on/off |
| `hybrid` | Plain convolution, hybrid (80 ms of the response, then the parametric tank) and the tank alone. | `m` mode |
| `speakers` | The scene on LOUDSPEAKERS (`--layout`): a rattle circling, chirps flying over the top (into the top speakers on a height layout), an engine behind; then a medium room, its reverb decorrelated across the speakers. Use `--fold` for headphones. | `o` chirps, `r` orbit, `c` room |
| `ambix-file` | An AmbiX sound field (yours with `--ambix`, or one made in code) while the head turns: world-fixed (the sounds stay in the room), then head-fixed, then world-fixed again. | space stop/start turning, `w` world/head-fixed, `b` direction, `m` head model |
| `ambix-scene` | A swarm of 8, 24, then 48 circling sounds through one third-order Ambisonic bus: the head-model cost stays the same as it grows. | `+`/`-` eight more/fewer, `m` head model |
| `surround51` | A 5.1 bed made in code on headphones through virtual speakers: one sound walking round L, C, R, Rs, Ls; every channel; then head tracking (the speakers stay in the room while the head turns). | `a` all/walk, `t` tracking, `m` head model |
| `perspective` | Perspective correction for a 90-degree game camera on a screen about 25 degrees each side: sounds at the picture's edges, correction off, on, off, half. | `p` on/off, `[`/`]` screen size, `s` strength |
| `hrtf` | One scene rendered with each head model in turn - the analytic head, then every `--sofa` file - switched while it plays. | `m` next model |

Every spatial scene also takes `,` (quieter) and `.` (louder). The location scenes start at -6 dB
overall: small, hard rooms are loud. Use headphones for everything except `speakers` without
`--fold`, which is meant for the loudspeaker layout itself.

## Adding a scene

A scene is a class deriving from `Scenes/Scene` plus one line in `Scenes/SceneRegistry`. It
starts plays from `Update`, which the sample calls with the pool's own clock (output samples
rendered so far, in seconds) both live and offline; plays are started a little ahead and placed on
their exact sample with `SamplePlaybackOptions.DelaySeconds`. Keys (`AddKey`) and the offline
script (`AddStep`) usually share the same actions.

A spatial scene derives from `Scenes/SpatialSceneBase` instead. What it plays goes into the
context's `SpatialScene` (the sample mixes it with the pool, and the two are read in step, so the
pool's clock is the scene's clock too): it adds emitters in `OnBegin`, gives them built-in motions
or moves them from `OnUpdate`, and changes them from keys and script steps - the same calls an
application makes. Coordinates are the library's: +X right, +Y up, -Z ahead, in metres, with the
listener at the origin facing -Z. A location scene sets the scene's `Location` (or an emitter's);
the listener at the origin then stands near the middle of the place.

A scene that does not play through the usual stereo mix overrides `SpatialOptions` (to have the
context's `SpatialScene` created in another output mode - loudspeakers, or the Ambisonic bus)
and/or `CreateOutput` (to hand the sample something else to play or render: the scene's own N
channels, an `AmbisonicPlayback`, a `VirtualSurroundSampleProvider`). The sample takes its clock from
whatever it plays, so `Update` works the same way.

## What it needs

* For **play**, an audio output device. On Linux the desktop backend talks to PulseAudio,
  PipeWire or ALSA, whichever is running.
* For **render**, nothing but disk space: renders are about 23 MB per minute at 48 kHz.
