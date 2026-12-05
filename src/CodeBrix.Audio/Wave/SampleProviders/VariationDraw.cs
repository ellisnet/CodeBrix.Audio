namespace CodeBrix.Audio.Wave.SampleProviders;

/// <summary>One play's drawn variation.</summary>
/// <param name="PitchCents">The pitch offset, in cents.</param>
/// <param name="GainDb">The level offset, in decibels.</param>
/// <param name="StartOffsetSeconds">The extra start offset, in seconds.</param>
internal readonly record struct VariationDraw(double PitchCents, double GainDb, double StartOffsetSeconds);
