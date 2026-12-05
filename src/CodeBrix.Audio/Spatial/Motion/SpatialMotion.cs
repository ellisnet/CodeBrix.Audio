namespace CodeBrix.Audio.Spatial.Motion;

/// <summary>
/// A built-in movement for an emitter or the listener, evaluated on the AUDIO clock: the scene
/// asks it for the position and velocity at the exact time of each sub-block, so the movement is
/// sample-accurate, independent of how often the application updates, and identical however the
/// output is read.
/// </summary>
/// <remarks>
/// <para>
/// Built in: <see cref="StaticMotion"/>, <see cref="LinearMotion"/>, <see cref="OrbitMotion"/> and
/// <see cref="WaypointPathMotion"/>. Derive from this class for anything else. A motion's time 0
/// is the moment it is assigned (the start of the scene's next sub-block); assigning a new motion
/// restarts the clock. Positions are in world coordinates (+X right, +Y up, -Z forward), or, when
/// <see cref="RelativeToListener"/> is set, offsets from the listener's position (not turned with
/// the listener's head) - an orbit around the listener follows the listener as it walks.
/// </para>
/// <para>
/// THREADING. <see cref="Evaluate"/> runs on the audio thread, once per sub-block (every 32 samples
/// by default): it must be a pure function of its argument - fast, allocation-free, thread-safe and
/// deterministic. The built-in motions are immutable; one instance may drive any number of
/// emitters.
/// </para>
/// </remarks>
public abstract class SpatialMotion
{
    /// <summary>
    /// Gets or initialises whether positions are offsets from the listener's position (true) or
    /// world positions (false, the default). Only emitters can use listener-relative motions.
    /// </summary>
    public bool RelativeToListener { get; init; }

    /// <summary>The position and velocity at a time after the motion started.</summary>
    /// <param name="seconds">Seconds since the motion started (zero or more).</param>
    /// <returns>The position and velocity.</returns>
    public abstract MotionSample Evaluate(double seconds);
}
