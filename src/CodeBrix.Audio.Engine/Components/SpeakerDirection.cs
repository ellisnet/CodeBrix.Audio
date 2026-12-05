using System.Numerics;

namespace CodeBrix.Audio.Engine.Components;

/// <summary>
/// One loudspeaker of a <see cref="SpeakerLayout"/>: its label, its direction from the listening
/// position, and whether it is a low-frequency effects (LFE) channel.
/// </summary>
/// <remarks>
/// <para>
/// ANGLES. <see cref="AzimuthDegrees"/> is measured CLOCKWISE seen from above, from straight ahead:
/// 0 = front, +90 = right, -90 = left, 180 = behind - the same convention as the library's
/// head-related rendering (<c>HrtfRenderParameters</c>). Note that ITU-R BS.775 / BS.2051 and many
/// mixing tools count azimuth the other way (positive to the LEFT); negate their angles to use them
/// here. <see cref="ElevationDegrees"/> is up from the horizontal plane (+90 straight up).
/// </para>
/// <para>
/// VECTOR. <see cref="Direction"/> is the same direction as a unit vector in the listener's frame,
/// OpenXR axes: +X right, +Y up, -Z forward.
/// </para>
/// <para>
/// LFE. An LFE channel has no direction that matters; panners never pan sound to it (its gain is always
/// zero), and whatever feeds the subwoofer is the caller's choice.
/// </para>
/// </remarks>
public readonly struct SpeakerDirection
{
    /// <summary>Creates a speaker.</summary>
    /// <param name="label">A short label (for example "L", "Rs", "Ltf").</param>
    /// <param name="azimuthDegrees">Clockwise from straight ahead, degrees (+90 = right).</param>
    /// <param name="elevationDegrees">Up from the horizontal plane, degrees (-90 to 90).</param>
    /// <param name="isLfe">True for a low-frequency effects channel (never panned to).</param>
    /// <exception cref="ArgumentOutOfRangeException">An angle is not finite, or the elevation is outside -90 to 90.</exception>
    public SpeakerDirection(string label, float azimuthDegrees, float elevationDegrees = 0f, bool isLfe = false)
    {
        if (!float.IsFinite(azimuthDegrees))
        {
            throw new ArgumentOutOfRangeException(nameof(azimuthDegrees), azimuthDegrees, "The azimuth must be finite.");
        }

        if (!(elevationDegrees >= -90f && elevationDegrees <= 90f))
        {
            throw new ArgumentOutOfRangeException(nameof(elevationDegrees), elevationDegrees, "The elevation must be -90 to 90 degrees.");
        }

        Label = label ?? string.Empty;
        AzimuthDegrees = azimuthDegrees;
        ElevationDegrees = elevationDegrees;
        IsLfe = isLfe;
    }

    /// <summary>Gets the speaker's label.</summary>
    public string Label { get; }

    /// <summary>Gets the azimuth, degrees clockwise from straight ahead (+90 = right).</summary>
    public float AzimuthDegrees { get; }

    /// <summary>Gets the elevation, degrees up from the horizontal plane.</summary>
    public float ElevationDegrees { get; }

    /// <summary>Gets whether this is a low-frequency effects channel (never panned to).</summary>
    public bool IsLfe { get; }

    /// <summary>
    /// Gets the direction as a unit vector in the listener's frame (+X right, +Y up, -Z forward). For an
    /// LFE channel it is computed from the angles like any other, and ignored.
    /// </summary>
    public Vector3 Direction => FromAngles(AzimuthDegrees, ElevationDegrees);

    /// <summary>A low-frequency effects channel.</summary>
    /// <param name="label">Its label (default "LFE").</param>
    /// <returns>The speaker.</returns>
    public static SpeakerDirection Lfe(string label = "LFE") => new(label, 0f, 0f, isLfe: true);

    /// <summary>
    /// The unit vector for an azimuth (clockwise, +90 = right) and an elevation, in the listener's frame
    /// (+X right, +Y up, -Z forward).
    /// </summary>
    /// <param name="azimuthDegrees">Clockwise from straight ahead, degrees.</param>
    /// <param name="elevationDegrees">Up from the horizontal plane, degrees.</param>
    /// <returns>The unit vector.</returns>
    public static Vector3 FromAngles(float azimuthDegrees, float elevationDegrees)
    {
        var az = azimuthDegrees * (Math.PI / 180.0);
        var el = elevationDegrees * (Math.PI / 180.0);
        var horizontal = Math.Cos(el);
        return new Vector3((float)(horizontal * Math.Sin(az)), (float)Math.Sin(el), (float)(-horizontal * Math.Cos(az)));
    }

    /// <inheritdoc />
    public override string ToString() => IsLfe
        ? $"{Label} (LFE)"
        : FormattableString.Invariant($"{Label} ({AzimuthDegrees:0.#}, {ElevationDegrees:0.#})");
}
