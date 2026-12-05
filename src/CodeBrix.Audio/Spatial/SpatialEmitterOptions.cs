using System.Numerics;
using CodeBrix.Audio.Engine.Acoustics;
using CodeBrix.Audio.Spatial.Models;
using CodeBrix.Audio.Spatial.Motion;

namespace CodeBrix.Audio.Spatial;

/// <summary>
/// The settings an emitter starts with, so that it sounds right from its very first sample. Each
/// one is also a property of <see cref="SpatialEmitter"/> that can be changed while it plays.
/// </summary>
/// <remarks>Read when the emitter is added and not kept.</remarks>
public sealed class SpatialEmitterOptions
{
    /// <summary>Gets or sets the position, metres, world coordinates (default the origin). Ignored while a <see cref="Motion"/> is set.</summary>
    public Vector3 Position { get; set; }

    /// <summary>Gets or sets the orientation (default identity: facing -Z).</summary>
    public Quaternion Orientation { get; set; } = Quaternion.Identity;

    /// <summary>Gets or sets a velocity to report for a directly positioned emitter, metres per second; null to measure it from position changes.</summary>
    public Vector3? Velocity { get; set; }

    /// <summary>Gets or sets a built-in motion; null to position the emitter directly.</summary>
    public SpatialMotion Motion { get; set; }

    /// <summary>Gets or sets which way the emitter faces (default <see cref="EmitterOrientationMode.Fixed"/>).</summary>
    public EmitterOrientationMode OrientationMode { get; set; } = EmitterOrientationMode.Fixed;

    /// <summary>
    /// Gets or sets which channel of a multichannel source to use; null (the default) averages all
    /// of them into mono. Fixed for the emitter's life.
    /// </summary>
    public int? SourceChannel { get; set; }

    /// <summary>Gets or sets the linear gain (default 1).</summary>
    public float Gain { get; set; } = 1f;

    /// <summary>Gets or sets whether the emitter starts paused (default false).</summary>
    public bool StartPaused { get; set; }

    /// <summary>Gets or sets the spatial blend, 0 (unspatialised) to 1 (fully spatialised, the default).</summary>
    public float SpatialBlend { get; set; } = 1f;

    /// <summary>Gets or sets how much of the direct sound is blocked, 0 (clear, the default) to 1.</summary>
    public float Occlusion { get; set; }

    /// <summary>Gets or sets what the blocking obstacle lets through, per band (default nothing).</summary>
    public ThreeBandGains Transmission { get; set; } = ThreeBandGains.Zero;

    /// <summary>Gets or sets the level sent to the scene's room effects (default 1; see <see cref="SpatialEmitter.ReverbSend"/>).</summary>
    public float ReverbSend { get; set; } = 1f;

    /// <summary>
    /// Gets or sets an acoustic location for this emitter alone, in place of the scene's; null (the
    /// default) for the scene's; <see cref="AcousticLocation.None"/> for a dry emitter whatever the
    /// scene's. See <see cref="SpatialEmitter.Location"/>.
    /// </summary>
    public AcousticLocation Location { get; set; }

    /// <summary>Gets or sets the distance law; null (the default) for the scene's.</summary>
    public DistanceModel DistanceModel { get; set; }

    /// <summary>Gets or sets the air absorption; null (the default) for the scene's.</summary>
    public AirAbsorptionModel AirAbsorption { get; set; }

    /// <summary>Gets or sets the directivity; null (the default) for omnidirectional.</summary>
    public DirectivityModel Directivity { get; set; }

    /// <summary>Gets or sets whether the emitter's sound is Doppler-shifted by its movement (default false).</summary>
    public bool DopplerEnabled { get; set; }

    /// <summary>
    /// Gets or sets whether the emitter removes itself from the scene once its source has ended
    /// and the last of its sound has left the renderer (default true).
    /// </summary>
    public bool RemoveWhenSourceEnds { get; set; } = true;
}
