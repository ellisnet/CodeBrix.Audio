using System;
using System.Numerics;
using CodeBrix.Audio.Spatial.Internal;
using CodeBrix.Audio.Spatial.Motion;

namespace CodeBrix.Audio.Spatial;

/// <summary>
/// The listener of a <see cref="SpatialScene"/>: a head with a position and an orientation, set
/// directly or moved by a built-in motion.
/// </summary>
/// <remarks>
/// <para>
/// Coordinates are OpenXR's: +X right, +Y up, -Z forward, metres. The orientation turns the
/// head's own axes into the world's: with the identity orientation the listener faces -Z; a
/// rotation of +90 degrees about +Y turns the head to face -X (to its left). Set the pose as often
/// as the head moves (a headset's 90 times a second is fine); every change is picked up at the
/// next sub-block and the renderers smooth it, so it never clicks.
/// </para>
/// <para>
/// THREADING. Every member is safe from any control thread while the scene renders; changes are
/// handed to the audio thread whole (a position and orientation set together are never seen half
/// applied).
/// </para>
/// </remarks>
public sealed class SpatialListener
{
    internal struct Control
    {
        public Vector3 Position;
        public Quaternion Orientation;
        public Vector3 Velocity;
        public bool HasVelocity;
        public SpatialMotion Motion;
        public int MotionVersion;
        public PerspectiveCorrection Perspective;
    }

    private readonly object gate = new object();
    private readonly SeqLockSlot<Control> slot = new SeqLockSlot<Control>();
    private Control control;

    // --- Audio thread. ---
    private Control seen;
    private long motionStartFrame;
    private int seenMotionVersion;
    private bool started;
    private Vector3 previousPosition;

    internal SpatialListener()
    {
        control.Orientation = Quaternion.Identity;
        slot.Write(control);
        seen = control;
    }

    /// <summary>Gets or sets the position of the centre of the head, metres. Ignored while a <see cref="Motion"/> is set.</summary>
    public Vector3 Position
    {
        get { lock (gate) { return control.Position; } }
        set { Change((ref Control c) => c.Position = Checked(value, nameof(value))); }
    }

    /// <summary>Gets or sets the head's orientation (normalised when used; a zero quaternion counts as identity).</summary>
    public Quaternion Orientation
    {
        get { lock (gate) { return control.Orientation; } }
        set { Change((ref Control c) => c.Orientation = value); }
    }

    /// <summary>
    /// Gets or sets a velocity to report for a directly positioned listener, metres per second;
    /// null (the default) measures it from position changes. Only motions relative to the listener
    /// use it (they add it to their own velocity); Doppler shifts follow the actual positions.
    /// </summary>
    public Vector3? Velocity
    {
        get { lock (gate) { return control.HasVelocity ? control.Velocity : null; } }
        set { Change((ref Control c) => { c.HasVelocity = value.HasValue; c.Velocity = value ?? Vector3.Zero; }); }
    }

    /// <summary>
    /// Gets or sets a built-in motion for the listener; null (the default) to position it directly.
    /// The motion's clock starts at the scene's next sub-block. Motions relative to the listener
    /// cannot move the listener.
    /// </summary>
    /// <exception cref="ArgumentException">The motion is relative to the listener.</exception>
    public SpatialMotion Motion
    {
        get { lock (gate) { return control.Motion; } }
        set
        {
            if (value != null && value.RelativeToListener)
            {
                throw new ArgumentException("A motion relative to the listener cannot move the listener itself.", nameof(value));
            }
            Change((ref Control c) => { c.Motion = value; c.MotionVersion++; });
        }
    }

    /// <summary>
    /// Gets or sets perspective correction for flat-screen applications (see <see cref="Spatial.PerspectiveCorrection"/>):
    /// every emitter's direction is mapped from where the camera sees it to where the viewer sees it on the
    /// screen. Null (the default) is OFF - and then nothing about the rendering changes. Takes effect at the
    /// next sub-block; the renderers glide to the new directions.
    /// </summary>
    public PerspectiveCorrection PerspectiveCorrection
    {
        get { lock (gate) { return control.Perspective; } }
        set { Change((ref Control c) => c.Perspective = value); }
    }

    /// <summary>Sets the position and orientation together (handed over as one change).</summary>
    /// <param name="position">The position of the centre of the head, metres.</param>
    /// <param name="orientation">The head's orientation.</param>
    public void SetPose(Vector3 position, Quaternion orientation)
    {
        Checked(position, nameof(position));
        Change((ref Control c) =>
        {
            c.Position = position;
            c.Orientation = orientation;
        });
    }

    /// <summary>
    /// Turns the head to a yaw (and optionally pitch) angle: 0 faces -Z, positive yaw turns to the
    /// LEFT (counter-clockwise seen from above, the right-handed rotation about +Y), positive
    /// pitch looks up.
    /// </summary>
    /// <param name="yawDegrees">Yaw, degrees.</param>
    /// <param name="pitchDegrees">Pitch, degrees.</param>
    public void SetYawPitch(float yawDegrees, float pitchDegrees = 0f)
    {
        var orientation = Quaternion.CreateFromYawPitchRoll(yawDegrees * (MathF.PI / 180f), pitchDegrees * (MathF.PI / 180f), 0f);
        Change((ref Control c) => c.Orientation = orientation);
    }

    private delegate void Mutation(ref Control c);

    private void Change(Mutation mutate)
    {
        lock (gate)
        {
            mutate(ref control);
            slot.Write(control);
        }
    }

    private static Vector3 Checked(Vector3 value, string name)
    {
        if (!float.IsFinite(value.X) || !float.IsFinite(value.Y) || !float.IsFinite(value.Z))
        {
            throw new ArgumentOutOfRangeException(name, value, "A position must be finite.");
        }
        return value;
    }

    // --- Audio thread: the listener's state at the end of a sub-block. ---

    internal Vector3 RenderPosition;
    internal Vector3 RenderVelocity;
    internal Quaternion RenderOrientation;
    internal Quaternion RenderInverseOrientation;
    internal PerspectiveCorrection RenderPerspective;

    internal void Update(long subBlockStartFrame, int frames, int sampleRate)
    {
        slot.TryRead(ref seen);
        if (seen.MotionVersion != seenMotionVersion)
        {
            seenMotionVersion = seen.MotionVersion;
            motionStartFrame = subBlockStartFrame;
        }

        double seconds = frames / (double)sampleRate;
        if (seen.Motion != null)
        {
            var sample = seen.Motion.Evaluate((subBlockStartFrame + frames - motionStartFrame) / (double)sampleRate);
            RenderPosition = sample.Position;
            RenderVelocity = sample.Velocity;
        }
        else
        {
            RenderPosition = seen.Position;
            RenderVelocity = seen.HasVelocity
                ? seen.Velocity
                : started ? (seen.Position - previousPosition) / (float)seconds : Vector3.Zero;
        }
        previousPosition = RenderPosition;
        started = true;

        Quaternion q = seen.Orientation;
        float length = q.Length();
        q = length > 1e-6f && float.IsFinite(length) ? Quaternion.Multiply(q, 1f / length) : Quaternion.Identity;
        RenderOrientation = q;
        RenderInverseOrientation = Quaternion.Conjugate(q);
        RenderPerspective = seen.Perspective;
    }
}
