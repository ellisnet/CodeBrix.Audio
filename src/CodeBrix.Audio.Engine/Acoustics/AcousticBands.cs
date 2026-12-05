using System.Globalization;

namespace CodeBrix.Audio.Engine.Acoustics;

/// <summary>
/// Three values, one per frequency band - LOW, MID and HIGH - used throughout the acoustic locations
/// for decay times, absorption coefficients, reflection factors and band gains.
/// </summary>
/// <remarks>
/// The bands are split at the location's crossover frequencies
/// (<see cref="AcousticLocationParameters.LowCrossoverHz"/> and
/// <see cref="AcousticLocationParameters.HighCrossoverHz"/>, 500 Hz and 4 kHz by default): roughly the
/// 125-250 Hz octaves, the 500 Hz-2 kHz octaves, and 4-8 kHz.
/// </remarks>
/// <param name="Low">The low band's value.</param>
/// <param name="Mid">The mid band's value.</param>
/// <param name="High">The high band's value.</param>
public readonly record struct AcousticBands(float Low, float Mid, float High)
{
    /// <summary>One in every band.</summary>
    public static AcousticBands One { get; } = new(1f, 1f, 1f);

    /// <summary>Zero in every band.</summary>
    public static AcousticBands Zero { get; } = new(0f, 0f, 0f);

    /// <summary>The same value in every band.</summary>
    /// <param name="value">The value.</param>
    /// <returns>The bands.</returns>
    public static AcousticBands All(float value) => new(value, value, value);

    /// <summary>Gets a band by index: 0 low, 1 mid, 2 high.</summary>
    /// <param name="band">The band index.</param>
    /// <returns>The value.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The index is not 0, 1 or 2.</exception>
    public float this[int band] => band switch
    {
        0 => Low,
        1 => Mid,
        2 => High,
        _ => throw new ArgumentOutOfRangeException(nameof(band), band, "A band is 0 (low), 1 (mid) or 2 (high)."),
    };

    /// <summary>Each band multiplied by a factor.</summary>
    /// <param name="factor">The factor.</param>
    /// <returns>The scaled bands.</returns>
    public AcousticBands Scale(float factor) => new(Low * factor, Mid * factor, High * factor);

    /// <summary>Each band multiplied by its own factor.</summary>
    /// <param name="factors">The factors.</param>
    /// <returns>The scaled bands.</returns>
    public AcousticBands Scale(AcousticBands factors) => new(Low * factors.Low, Mid * factors.Mid, High * factors.High);

    /// <summary>Whether every band is a finite number.</summary>
    public bool IsFinite => float.IsFinite(Low) && float.IsFinite(Mid) && float.IsFinite(High);

    /// <summary>The largest of the three.</summary>
    public float Max => MathF.Max(Low, MathF.Max(Mid, High));

    /// <summary>The smallest of the three.</summary>
    public float Min => MathF.Min(Low, MathF.Min(Mid, High));

    /// <inheritdoc />
    public override string ToString() =>
        string.Format(CultureInfo.InvariantCulture, "(low {0:G4}, mid {1:G4}, high {2:G4})", Low, Mid, High);
}
