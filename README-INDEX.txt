================================================================================
README-INDEX: CodeBrix.Audio
Map of the README files in this repository
================================================================================

If you are an AI coding agent: find the NuGet package you are consuming below
and read its AGENT-README file in full. Read MAINTAINER-README.txt only if you
are changing this repository itself.

AGENT-README FILES (consumer documentation, one per NuGet package)
------------------------------------------------------------------
  AGENT-README.txt
      CodeBrix.Audio.MitLicenseForever and CodeBrix.Audio.Core.MitLicenseForever - shared audio
      file library (WAV / MP3 / Ogg Vorbis / FLAC, MIDI, abc notation, ID3 and
      Vorbis tags, SoundFont, SFZ and Decent Sampler instruments, instrument
      libraries and per-part routing, rendering to a file through a registry of
      writers, multi-track playback, variable-rate sample playback, spatial
      (3D) sound for headphones and loudspeakers, Ambisonics, surround to
      headphones, acoustic locations and the one shared reverb, DSP
      primitives) plus the bundled
      CodeBrix.Audio.Engine assembly for device playback and recording. One
      file covers both assemblies. Core owns them; Desktop supplies native assets.
      Android integration lives in the sibling CodeBrix.Audio.Android repository.

  src/CodeBrix.Audio.ModestSynth/AGENT-README.txt
      CodeBrix.Audio.ModestSynth.MitLicenseForever - the synthesis add-on:
      oscillators that generate sound instead of playing recorded samples, a
      standalone parameter model for them, one call that hands them to the
      sampler engine, and a complete General MIDI sound set - synthesizer, bank
      and instrument library - made entirely by synthesis. Built and published
      from this repository at the same version as CodeBrix.Audio, and packed
      with its own README.md.

  src/CodeBrix.Audio.MidiConnect/AGENT-README.txt
      CodeBrix.Audio.MidiConnect.MitLicenseForever - the MIDI device add-on:
      connecting to physical MIDI devices for device control and note capture,
      and sending music out to the devices that accept it. Built and published
      from this repository at the same version as CodeBrix.Audio, and packed
      with its own README.md.

  src/CodeBrix.Audio.MidiConnect.Android/AGENT-README.txt
      CodeBrix.Audio.MidiConnect.Android.MitLicenseForever - the Android backend
      of the MIDI device add-on, added by Android applications only. Built and
      published from this repository at the same version as CodeBrix.Audio, and
      packed with its own README.md.

  src/CodeBrix.Audio.Sofa/AGENT-README.txt
      CodeBrix.Audio.Sofa.MitLicenseForever - the measured-HRTF add-on:
      reading SOFA (AES69) SimpleFreeFieldHRIR files with a managed reader for
      the HDF5 subset SOFA writers use, and rendering them through the spatial
      scene's head-related seam (and so Ambisonic decoding and surround to
      headphones) in place of the built-in analytic head. Ships
      no measured data. Built and published from this repository at the same
      version as CodeBrix.Audio, and packed with its own README.md.

MAINTAINER AND EXTRAS
---------------------
  MAINTAINER-README.txt
      Building, testing, packaging, versioning and provenance notes for
      maintainers.
  EXTRAS-README.txt
      Samples, tools and other non-package content in this repository.

GENERAL
-------
  README.md
      Human-facing overview shown on GitHub and on the nuget.org page of the
      desktop package, CodeBrix.Audio.MitLicenseForever.
  src/CodeBrix.Audio/README.md
      The Core package's nuget.org page: what CodeBrix.Audio.Core.MitLicenseForever
      carries, and which platform package to install instead of it.
  src/CodeBrix.Audio.ModestSynth/README.md
      The nuget.org page of CodeBrix.Audio.ModestSynth.MitLicenseForever.
  src/CodeBrix.Audio.MidiConnect/README.md
      The nuget.org page of CodeBrix.Audio.MidiConnect.MitLicenseForever.
  src/CodeBrix.Audio.MidiConnect.Android/README.md
      The nuget.org page of CodeBrix.Audio.MidiConnect.Android.MitLicenseForever.
  src/CodeBrix.Audio.Sofa/README.md
      The nuget.org page of CodeBrix.Audio.Sofa.MitLicenseForever.
  README-INDEX.txt
      This file.
  THIRD-PARTY-NOTICES.txt
      What came from where, and under which licences. Packed into the nupkg, and
      the authoritative provenance record for both bundled assemblies and the
      native backend.

ALSO WORTH READING, IN PLACE
----------------------------
  samples/MidiConnect/README.md
      How to run the MIDI device harness sample (list, monitor, record,
      inspect, play).
  samples/SunoInstrumentSwap/README.md
      What the stems-render sample shows, its options and how to run it.
  samples/SpatialAudio/README.md
      The listening sample for the variable-rate player, spatial sound,
      loudspeaker output, Ambisonics, surround to headphones, measured HRTFs
      and acoustic locations: its scenes, their keys, live play and offline
      renders.
  tools/build_native_libraries/README.txt
      How the seven native backends are built and verified, why the Linux ones
      are built in containers, and the steps for adopting a built binary into
      the package - including the LICENSE-MiniAudio.txt that must travel with
      it. Read it before touching anything native.
================================================================================
