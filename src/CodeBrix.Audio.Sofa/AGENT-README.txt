================================================================================
AGENT-README: CodeBrix.Audio.Sofa.MitLicenseForever
================================================================================

PURPOSE AND DEPENDENCIES
========================
Measured head-related transfer functions for CodeBrix.Audio's 3D sound. Reads
SOFA (AES69) files of the SimpleFreeFieldHRIR convention and turns them into an
HrtfModel - the seam every headphone renderer in CodeBrix.Audio plugs into - so a
SpatialScene renders its emitters through measured ears instead of the built-in
analytic head. Fully managed (its own reader for the HDF5 subset SOFA writers
use); no native code, no P/Invoke. Targets net10.0. The only NuGet dependency is
CodeBrix.Audio.Core.MitLicenseForever, produced at the same build version. The
namespace is CodeBrix.Audio.Sofa; the seam types are in CodeBrix.Audio.Spatial.Hrtf
and the scene in CodeBrix.Audio.Spatial (both in Core).

    dotnet add package CodeBrix.Audio.Sofa.MitLicenseForever

For device playback the app also references CodeBrix.Audio.MitLicenseForever
(desktop) as usual; offline rendering (SpatialScene.Read) needs nothing more.

NO DATA SHIPS - LICENCES
========================
The package contains NO HRTF data, impulse responses or tables. The developer
supplies the .sofa files. Public HRTF databases publish them under their own
terms (some any use, some non-commercial only, some attribution or share-alike,
some none stated). Check every file's licence before using or shipping it;
SofaFile.License returns the file's own License attribute (may be null). Do not
embed a file in an app unless its licence allows redistribution.

QUICK START
===========
    using CodeBrix.Audio.Sofa;
    using CodeBrix.Audio.Spatial;
    using CodeBrix.Audio.Spatial.Motion;

    SofaHrtf hrtf = SofaHrtf.Load("subject.sofa");          // control thread
    var scene = SpatialScene.CreateForSharedOutput(new SpatialSceneOptions { Hrtf = hrtf });
    var emitter = scene.AddEmitter(source);                  // mono ISampleProvider at the scene rate
    emitter.Motion = OrbitMotion.AroundListener(2f, 6f);
    using var player = scene.Play();

Or set it later: scene.Hrtf = hrtf; (crossfades every emitter, see SWITCHING).
Offline: new SpatialScene(48000, options) and scene.Read(interleavedStereoSpan).

EVERYWHERE CORE TAKES A HEAD MODEL. A SofaHrtf is an HrtfModel, so it also
works for:
    SpatialSceneOptions { OutputMode = SpatialOutputMode.AmbisonicHeadphones,
                          Hrtf = hrtf }     // the Ambisonic bus's virtual speakers
    AmbisonicPlayback.Open("field-ambix.wav",
        new AmbisonicPlaybackOptions { Hrtf = hrtf })   // or playback.Hrtf = hrtf
    new VirtualSurroundSampleProvider(bed,
        new VirtualSurroundOptions { Hrtf = hrtf })     // or provider.Hrtf = hrtf
(CodeBrix.Audio.Spatial and CodeBrix.Audio.Spatial.Ambisonics.) Each of them
creates one renderer per virtual speaker, so preparation at the output rate
happens once and is shared. In the scene's Speakers mode no head model is used.

LOADING
=======
SofaHrtf.Load(string path, SofaHrtfOptions options = null)
    Opens and reads the whole file. Name = file name without extension (unless
    options.Name). Throws ArgumentNullException, IOException (file errors),
    ArgumentOutOfRangeException (an option out of range), SofaException kinds
    (see ERRORS).
SofaHrtf.Load(Stream stream, SofaHrtfOptions options = null)
    Readable, seekable stream; left open; nothing read after return. Name = the
    file's Title attribute, else "Measured HRTF (SOFA)".
SofaHrtf.FromFile(SofaFile file, SofaHrtfOptions options = null)
    Several models with different options can share one opened SofaFile.
Loading measures the set's loudness (normalisation) on the calling thread; it
is fast (tens of milliseconds for thousands of measurements).

PREPARATION (once per output rate)
----------------------------------
The first CreateRenderer at a sample rate prepares the set for that rate:
resample every response to the rate (band-limited windowed-sinc, Kaiser, about
100 dB stop band; the pass band reaches about 0.44 x the lower rate), apply the
file's Data.Delay (fractional delays band-limited), scale (normalisation x
gain), trim, and lay out for the convolution. It is cached per rate and
thread-safe (one preparation even if many threads ask at once); later renderers
at that rate are cheap. A scene creates renderers inside the SpatialScene.Hrtf
setter / constructor, so call model.Prepare(rate) ahead of time on a background
thread if a large file must not stall the thread that switches. Preparation of
the corpus files tested took 0.01-0.05 s at 48 kHz (0.1-0.4 s with
ExtractOnsets).

SofaHrtfPreparation Prepare(int sampleRate) -> what was prepared:
    SampleRate, ImpulseResponseFrames (per ear, after trimming),
    FramesBeforeTrimming, LeadingFramesTrimmed, WasTruncated, Convolution
    (TimeDomain or Partitioned as resolved), PartitionFrames (0 for time domain),
    LatencyFrames, SharedMemoryBytes (shared by all renderers at the rate),
    RendererMemoryBytes (one source), MultiplyAddsPerFrame (estimate, one moving
    source, both ears). ToString() prints a one-line summary.

OPTIONS (SofaHrtfOptions; copied at creation - later changes do nothing)
=======================================================================
Name (string, null)              display name.
GainDb (0; -60..40)               extra gain after normalisation.
Normalization (Frontal)           None | Frontal | DiffuseField - see LEVEL.
Interpolation (Interpolated)      Interpolated | Nearest - see DIRECTIONS.
DelayHandling (KeepInImpulseResponses)  | ExtractOnsets - see ARRIVAL TIMES.
UseMeasuredDistances (true)       files with several measured distances: use the
                                  source distance (see DISTANCE).
MirrorLeftRight (false)           for files whose azimuth runs clockwise.
TrimLeadingDelay (true)           remove the leading silence common to EVERY
                                  response (one shift for all; ITDs exact).
TrimTail (true)                   cut the tail common to every response where
                                  all samples are below TrimThresholdDb.
TrimThresholdDb (-80; -200..-20)  relative to the largest sample of the set.
Convolution (Automatic)           Automatic | TimeDomain | Partitioned.
PartitionedThresholdFrames (256; 1..65536)  Automatic uses partitioned FFT
                                  convolution for prepared responses longer than this.
PartitionFrames (128; power of two 16..8192)  FFT partition = added latency.
MaxImpulseResponseFrames (8192; 16..1048576)  cap after trimming; longer
                                  responses are cut (Prepare().WasTruncated).
Clone() copies. Invalid values throw ArgumentOutOfRangeException from
Load/FromFile.

DIRECTIONS AND COORDINATES
==========================
The scene passes each renderer an HrtfRenderParameters: a unit Direction in HEAD
coordinates (+X right, +Y up, -Z ahead) and a Distance in metres. SOFA files use
+X front, +Y left, +Z up, azimuth counter-clockwise (+90 = LEFT). The add-on
converts; SofaCoordinates has the conversions (ToWorld, FromWorld, ToSpherical,
ToCartesian, WorldToSpherical). Note HrtfRenderParameters.AzimuthDegrees counts
CLOCKWISE (+90 = right): negate it to compare with SOFA azimuths.

Interpolated (default): the direction lookup finds the measurement triangle
around the direction (spherical Delaunay triangulation of the grid) and the
filter is the weighted sum of up to 3 responses (6 when two distance shells are
blended). Directions outside a partial grid (for example below the lowest
measured elevation) are clamped to the grid's edge. Nearest: the nearest
measurement's response unchanged.

MirrorLeftRight: SOFA says azimuth 90 is the listener's LEFT. Some converted
files keep a database's own clockwise azimuth, so sounds on the right are heard
on the left. If that happens with a file, load it with MirrorLeftRight = true
(the direction's X is negated before the lookup; the ears are not swapped). One
public database known to need it: PKU-IOA (its "dist_*.sofa" files).

ARRIVAL TIMES (interaural time difference)
==========================================
KeepInImpulseResponses (default): the delays stay inside the responses (the
file's Data.Delay is applied to them at preparation). A measured direction
renders exactly as measured. Between measurements whose arrivals differ, the
blend mixes two arrivals, which colours the sound a little on COARSE grids
(about 10 degrees or more); on fine grids it is negligible.
ExtractOnsets: each response's arrival time - its low-frequency group delay
(phase slope 200 Hz-1.6 kHz) after Data.Delay, to a fraction of a sample - is
taken out at preparation; the time-aligned remainders are blended and the
arrival times are interpolated separately and applied by a 32-tap fractional
delay line per ear (moving smoothly across each block). Keeps the timbre
between measurements; a measured direction renders as measured up to the
band-limited shifts (unchanged below about 0.43 x the rate). Costs about 0.1 %
more of a core per source and adds latency (ExtractedDelayLatencyFrames = 16
frames plus the remainders' common lead-in; Prepare reports the total).

LEVEL (normalisation)
=====================
SofaHrtf.MeasureLoudnessGain(ReadOnlySpan<float> ir, double sampleRate) is the
measure: the power gain of the response for pink noise through the K-weighting
of broadcast loudness meters (high shelf about +4 dB above 2 kHz, high-pass
-3 dB near 60 Hz), evaluated every sixth of an octave from 20 Hz to 20 kHz (or
0.45 x the rate). 1 = the loudness of pink noise unchanged.
SofaHrtf.ReferenceLoudnessGain: that measure for a source straight ahead through
AnalyticHeadModel.Default (mean of the ears) - about -2.4 dB.
Frontal (default): the set is scaled so that a source straight ahead (mean of
both ears) has ReferenceLoudnessGain - as loud as the analytic head straight
ahead. Measured heads shadow the far ear and the rear more than the analytic
head, so averaged over all directions a measured set is typically 1.5-3 dB
quieter. DiffuseField: the mean over every measurement (each counted once,
whatever the grid spacing) and both ears equals ReferenceLoudnessGain.
None: the file's own level. GainDb applies after any of them.
model.NormalizationGainDb reports the normalisation gain applied (primary
distance shell; GainDb not included). Files are stored at very different levels
(the files tested needed normalisation gains from about -11 dB to +33 dB), so keep
normalisation on unless you calibrate yourself.

DISTANCE
========
Files measured at ONE distance ignore the source distance - the scene's own
distance law sets the level. Files measured at several distances (several
radii in SourcePosition) with UseMeasuredDistances = true: Interpolated blends
the two measured distances around the source distance (Nearest uses the nearest
one); each distance shell is normalised separately, so only the change of the
ear signals with distance (near-field level difference between the ears and its
colouring) comes from the file and the overall distance law stays the scene's.
Distances outside the measured range use the nearest shell.

SWITCHING AT RUN TIME
=====================
scene.Hrtf = otherModel (any HrtfModel, including AnalyticHeadModel.Default)
creates a renderer per emitter on the calling thread and crossfades on the input
over SpatialSceneOptions.HrtfCrossfadeSeconds (default 0.1 s). With the default
normalisation a frontal source keeps its loudness across the switch. The first
switch to a SofaHrtf at the scene's rate pays the preparation (Prepare ahead to
avoid it). Models are immutable and thread-safe; share one model between scenes.

CONVOLUTION, LATENCY AND COST
=============================
TimeDomain: direct FIR convolution, vectorised (System.Numerics.Vector), no
added latency; cost grows with the response length.
Partitioned: uniformly partitioned FFT convolution (overlap-save) with
PartitionFrames-long partitions; adds exactly PartitionFrames of latency;
filter changes happen once per partition.
Automatic (default): TimeDomain up to PartitionedThresholdFrames (256) prepared
frames, Partitioned above. Chosen once per model and rate, so it is constant.
Movement: when the target changes, the block is rendered with the previous and
the new filter and crossfaded linearly (the same as moving every tap linearly),
so moving sources are click-free; a source standing still is a fixed filter.
LatencyFrames (HrtfRenderer, constant per model and rate) = where a source
straight ahead arrives in the prepared responses (mean of the two ears' peak
positions) + PartitionFrames (partitioned) + the ExtractOnsets delay (if used).
The scene uses it to line up unspatialised sound (spatial blend) with rendered
sound.
Measured on the development laptop, Release, 48 kHz, 32-frame blocks, ONE
source (both ears), percent of one core: moving 0.16-0.31 %, still 0.10-0.15 %
for the 14 test files (128- to 2048-tap files); ExtractOnsets moving 0.29-0.42 %.
Memory: shared per model and rate = M x 2 x prepared length x 4 bytes (time
domain) or about twice that (partitioned spectra); e.g. 2818 directions x 256
taps at 48 kHz: 5.5 MB; 648 x 2048 taps at 96 kHz prepared at 48 kHz: 11.4 MB;
1850 x 320: 12.2 MB. Per source: 3-55 KB.

USING THE SEAM DIRECTLY
=======================
    HrtfRenderer r = hrtf.CreateRenderer(new HrtfRendererSetup(48000, 32));
    r.Process(monoBlock, new HrtfRenderParameters(direction, distance), left, right);
Process ADDS to left/right (clear them first), handles at most MaxFramesPerCall
frames per call (more are processed in pieces), never allocates or locks, and
treats the parameters as the target for the END of the block (the first call
after creation/Reset jumps to it). One renderer per source, one thread at a
time. Reset() forgets all history, allocation-free. It is linear in its input.

READING SOFA FILES WITHOUT RENDERING
====================================
SofaFile.Open(path | stream): MeasurementCount (M), ReceiverCount (2),
SampleCount (N), SamplingRate, ImpulseResponses (flat M x R x N floats),
GetImpulseResponse(m, receiver) (LeftReceiver = 0, RightReceiver = 1),
GetDelay(m, receiver) and HasDelayPerMeasurement, SourcePositions /
ListenerPositions / ListenerViews / ListenerUps / ReceiverPositions /
EmitterPositions (SofaPositions: Type, Units, Count, Shape, GetRaw,
GetSpherical, GetCartesian, GetWorld), GetSourceRelativePosition(m) (listener
frame), GetSourceDirection(m) (spherical), GetSourceWorldDirection(m) (unit,
head coordinates), GetSourceDistance(m), CreateDirectionLookup(), global
attributes (Attributes, GetAttribute(name), Title, License, DatabaseName,
ListenerShortName, Organization, ApiName, ... ). Immutable, thread-safe.
SofaDirectionLookup: FindNearest(direction[, distance]), Interpolate(direction
[, distance], Span<int> measurements, Span<float> weights) -> count (spans of at
least MaxInterpolationPoints = 6; weights >= 0, sum 1, largest first),
ShellCount, PrimaryShell, GetShellRadius(s), GetShellMeasurementCount(s).
Allocation-free queries, safe from several threads.

ERRORS AND UNSUPPORTED FEATURES
===============================
All deliberate errors derive from SofaException:
SofaFormatException      readable HDF5 but not usable SOFA. Messages name the
                         reason, e.g. "SOFA convention 'SimpleFreeFieldHRTF' is
                         not supported; only SimpleFreeFieldHRIR (DataType FIR) is
                         supported.", "SOFA variable Data.IR is missing.",
                         "SimpleFreeFieldHRIR data must have R = 2 receivers ...",
                         units not understood, sampling rate varying per
                         measurement. Also from Prepare/CreateRenderer: "Every
                         impulse response in the file is silent ..." and
                         "... too large to prepare at <rate> Hz ...".
SofaHdf5FormatException  the HDF5 structure is damaged or truncated.
SofaHdf5NotSupportedException  an HDF5 feature outside the supported subset;
                         Message "HDF5 feature not supported: <feature> on <where>",
                         Feature holds the feature text. Supported: superblock
                         versions 0-3, object headers v1/v2, compact/symbol-table/dense
                         groups and attributes, fixed/variable strings,
                         integers/floats, contiguous/compact/chunked layouts
                         (v1 B-tree and newer chunk indexes as SOFA writers use),
                         deflate, shuffle, Fletcher32 - what MATLAB/Octave,
                         Python and netCDF-C SOFA writers produce.
Only SimpleFreeFieldHRIR is read. SimpleFreeFieldHRTF (spherical-harmonic or
frequency-domain), GeneralFIR and room-response conventions are refused. Reader
limits guard against hostile files (e.g. 512 MB per decoded variable).

LIMITS
======
Mono input per renderer; two receivers (ears) only. One sampling rate per file.
Prepared responses are capped at MaxImpulseResponseFrames (8192) frames.
Preparation needs M x 2 x (N resampled) floats transiently plus the shared
result; a set needing more than about a billion samples at the output rate is
refused with a SofaFormatException naming the size.

PROVENANCE
==========
Written for this library from the published SOFA (AES69) and HDF5 file-format
specifications and standard DSP techniques; no code from other SOFA, HRTF or
HDF5 libraries; nothing third-party is vendored in this add-on. The package's
THIRD-PARTY-NOTICES.txt is the family's provenance record. The spatial scene,
its listener and emitters, motion, distance and the analytic head model are
documented in CodeBrix.Audio's own AGENT-README.txt (SPATIAL (3D) SOUND).
================================================================================
