using System;
using CodeBrix.Audio.Engine.Acoustics;

namespace CodeBrix.Audio.Spatial.Internal;

/// <summary>
/// One acoustic location's SHARED reverb in a scene: every emitter in that location adds its reverb
/// send to <see cref="Send"/> during a sub-block, and the scene runs the reverb once over the sum - so a
/// location costs the same whatever the number of emitters in it. The early reflections are not here:
/// they depend on where each emitter is, so each emitter renders its own.
/// </summary>
/// <remarks>
/// Created (and its reverb built) on a control thread when a location is first assigned; the audio
/// thread only renders it. Once nothing has sent to it for longer than its tail it falls DORMANT and
/// costs nothing; the scene removes dormant buses nobody refers to when locations next change.
/// </remarks>
internal sealed class SceneLocationBus
{
    private readonly Reverberator reverb;
    private readonly float[][] output;
    private readonly long tailFrames;
    private long silentFrames;
    private volatile bool dormant;

    public SceneLocationBus(AcousticLocation location, int sampleRate, int subBlockFrames, int channels = 2)
    {
        Location = location;
        reverb = new Reverberator(ReverbConfiguration.Location(location, sampleRate, channels, earlyReflections: false));
        tailFrames = reverb.LocationStages.TailSamples;
        Send = new float[subBlockFrames];
        output = new float[channels][];
        for (int ch = 0; ch < channels; ch++)
        {
            output[ch] = new float[subBlockFrames];
        }
        EarlyReflectionDelay = ReverbLocationStages.MaximumEarlyDelay(location, sampleRate);
    }

    /// <summary>The location.</summary>
    public AcousticLocation Location { get; }

    /// <summary>The emitters' summed send for the current sub-block (audio thread).</summary>
    public float[] Send { get; }

    /// <summary>Whether anything was sent this sub-block (audio thread).</summary>
    public bool HasInput { get; set; }

    /// <summary>The longest early-reflection delay an emitter in this location needs, samples.</summary>
    public int EarlyReflectionDelay { get; }

    /// <summary>Whether the bus has fallen silent and idle.</summary>
    public bool IsDormant => dormant;

    /// <summary>Clears the send for a new sub-block (audio thread).</summary>
    public void BeginSubBlock(int frames)
    {
        if (HasInput)
        {
            Array.Clear(Send, 0, frames);
        }

        HasInput = false;
    }

    /// <summary>Runs the reverb over the sub-block's send and adds it to the stage (audio thread).</summary>
    public void Render(SpatialOutputStage stage, int frames)
    {
        if (HasInput)
        {
            if (dormant)
            {
                reverb.LocationStages.Clear();
                dormant = false;
            }

            silentFrames = 0;
        }
        else
        {
            if (dormant)
            {
                return;
            }

            silentFrames += frames;
            if (silentFrames > tailFrames)
            {
                dormant = true;
                return;
            }
        }

        for (int ch = 0; ch < output.Length; ch++)
        {
            Array.Clear(output[ch], 0, frames);
        }
        reverb.ProcessLocation(Send.AsSpan(0, frames), output, 0, frames);
        stage.AddBed(output, frames);
    }
}
