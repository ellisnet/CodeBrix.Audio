using System;
using CodeBrix.Audio.Spatial.Hrtf;

namespace CodeBrix.Audio.Spatial.Internal;

/// <summary>
/// The scene's output stage: what turns each emitter's processed mono signal into the scene's
/// output channels. The scene picks one by <see cref="SpatialOutputMode"/>.
/// </summary>
/// <remarks>
/// The stages: headphones (<see cref="BinauralOutputStage"/>, every emitter through the HRTF seam),
/// loudspeakers (<see cref="SpeakerOutputStage"/>, N channels through the shared 3D VBAP panner) and
/// the Ambisonic bus (<see cref="AmbisonicOutputStage"/>, every emitter encoded into one sound field,
/// decoded once per sub-block through the HRTF seam). Acoustic locations add their reverb and early
/// reflections with <see cref="AddBed"/> (a loudspeaker stage takes the reverb decorrelated across its
/// layout, <see cref="BedChannels"/>). The scene's render loop calls only these members, and an
/// emitter talks only to its own <see cref="EmitterOutputPath"/>.
/// </remarks>
internal abstract class SpatialOutputStage
{
    /// <summary>Gets the number of output channels.</summary>
    public abstract int Channels { get; }

    /// <summary>
    /// Gets how many decorrelated channels a location's shared reverb should render for this stage (2,
    /// stereo, unless the stage takes more - one per loudspeaker).
    /// </summary>
    public virtual int BedChannels => 2;

    /// <summary>Creates an emitter's path into this stage. Control thread; may allocate.</summary>
    /// <returns>The path.</returns>
    public abstract EmitterOutputPath CreatePath();

    /// <summary>Clears the stage's buses for a new sub-block. Audio thread.</summary>
    /// <param name="frames">The sub-block length.</param>
    public abstract void BeginSubBlock(int frames);

    /// <summary>
    /// Writes the finished sub-block, interleaved, with the master gain gliding from
    /// <paramref name="gainStart"/> to <paramref name="gainEnd"/>. Audio thread.
    /// </summary>
    /// <param name="output">The interleaved output, <c>frames × Channels</c> samples.</param>
    /// <param name="frames">The sub-block length.</param>
    /// <param name="gainStart">The master gain before the first frame.</param>
    /// <param name="gainEnd">The master gain at the last frame.</param>
    public abstract void EndSubBlock(Span<float> output, int frames, float gainStart, float gainEnd);

    /// <summary>
    /// Adds a bed of already-rendered channels - a location's reverb, an emitter's early reflections - to
    /// the stage's buses for the current sub-block. Audio thread; no allocation.
    /// </summary>
    /// <param name="channels">One array per channel (decorrelated reverb: as many as the stage has, or one for all).</param>
    /// <param name="frames">The sub-block length.</param>
    public abstract void AddBed(float[][] channels, int frames);

    /// <summary>
    /// Changes the head-related model for every path given (control thread, under the scene's
    /// lock): each starts a crossfade at its next sub-block.
    /// </summary>
    /// <param name="model">The new model.</param>
    /// <param name="paths">The live emitters' paths.</param>
    public abstract void ChangeModel(HrtfModel model, ReadOnlySpan<EmitterOutputPath> paths);
}

/// <summary>An emitter's way into the output stage.</summary>
internal abstract class EmitterOutputPath
{
    /// <summary>
    /// Adds one sub-block of an emitter to the stage's buses. Audio thread; no allocation.
    /// </summary>
    /// <param name="spatial">The fully processed signal to place in space (already scaled by the spatial blend); may be silent.</param>
    /// <param name="spatialActive">False when <paramref name="spatial"/> is silent for this whole sub-block and the last.</param>
    /// <param name="unspatialised">The signal to play unplaced (already scaled by 1 - blend).</param>
    /// <param name="unspatialisedActive">False when <paramref name="unspatialised"/> is silent for this whole sub-block and the last.</param>
    /// <param name="target">Where the emitter is, head coordinates, at the end of the sub-block.</param>
    public abstract void Render(ReadOnlySpan<float> spatial, bool spatialActive, ReadOnlySpan<float> unspatialised, bool unspatialisedActive,
        in HrtfRenderParameters target);

    /// <summary>Gets how many more frames of sound the path may still produce after its inputs fall silent.</summary>
    public abstract int TailFrames { get; }

    /// <summary>
    /// Adds a bed of the emitter's own already-rendered channels (its early reflections) to the stage.
    /// Audio thread; no allocation.
    /// </summary>
    /// <param name="channels">One array per channel.</param>
    /// <param name="frames">The sub-block length.</param>
    public abstract void AddBed(float[][] channels, int frames);
}
