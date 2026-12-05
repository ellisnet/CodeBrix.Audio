using System;

namespace CodeBrix.Audio.Sofa;

/// <summary>
/// Settings for a <see cref="SofaHrtf"/>. The model copies them when it is created, so changing
/// an options object afterwards changes nothing; create another model instead (switching models
/// on a scene crossfades).
/// </summary>
public sealed class SofaHrtfOptions
{
    /// <summary>Gets or sets a name for the model (for logs and user interfaces); null uses the file name, or the file's title.</summary>
    public string Name { get; set; }

    /// <summary>Gets or sets an extra gain in decibels, applied after normalisation (default 0; -60 to 40).</summary>
    public float GainDb { get; set; }

    /// <summary>Gets or sets how the overall level of the set is chosen (default <see cref="SofaHrtfNormalization.Frontal"/>).</summary>
    public SofaHrtfNormalization Normalization { get; set; } = SofaHrtfNormalization.Frontal;

    /// <summary>Gets or sets how a direction becomes a filter (default <see cref="SofaHrtfInterpolation.Interpolated"/>).</summary>
    public SofaHrtfInterpolation Interpolation { get; set; } = SofaHrtfInterpolation.Interpolated;

    /// <summary>Gets or sets where the interaural time difference is kept (default <see cref="SofaHrtfDelayHandling.KeepInImpulseResponses"/>).</summary>
    public SofaHrtfDelayHandling DelayHandling { get; set; } = SofaHrtfDelayHandling.KeepInImpulseResponses;

    /// <summary>
    /// Gets or sets whether a file measured at several distances uses the source's distance
    /// (default true): the two distance shells around the source are blended (or the nearest one
    /// is used in <see cref="SofaHrtfInterpolation.Nearest"/> mode). Each shell is normalised on
    /// its own, so only the change of the ear signals with distance (the near-field level
    /// difference between the ears and its colouring) is heard from the file; the overall
    /// distance law stays the scene's. Files measured at one distance ignore the distance.
    /// </summary>
    public bool UseMeasuredDistances { get; set; } = true;

    /// <summary>
    /// Gets or sets whether left and right are mirrored (default false). Use it for a file that
    /// does not follow the SOFA convention of azimuth counting counter-clockwise (a source at
    /// azimuth 90 degrees is on the LEFT): if sounds on your right are heard on the left, the file
    /// counts azimuth clockwise and this option corrects it.
    /// </summary>
    public bool MirrorLeftRight { get; set; }

    /// <summary>
    /// Gets or sets whether the leading silence COMMON to every response is removed at load
    /// (default true). One shift is taken out of every response of both ears, so the arrival-time
    /// differences between the ears and between directions are kept exactly; it only shortens
    /// the filters and the overall delay.
    /// </summary>
    public bool TrimLeadingDelay { get; set; } = true;

    /// <summary>
    /// Gets or sets whether the inaudible tail common to every response is cut at load (default
    /// true): every response is shortened to the last sample, over the whole set, that reaches
    /// <see cref="TrimThresholdDb"/>.
    /// </summary>
    public bool TrimTail { get; set; } = true;

    /// <summary>
    /// Gets or sets the trimming threshold in decibels relative to the largest sample of the
    /// whole set (default -80; -200 to -20). Samples below it at the start and end of every
    /// response are what trimming may remove.
    /// </summary>
    public float TrimThresholdDb { get; set; } = -80f;

    /// <summary>Gets or sets which convolution the renderers use (default <see cref="SofaHrtfConvolution.Automatic"/>).</summary>
    public SofaHrtfConvolution Convolution { get; set; } = SofaHrtfConvolution.Automatic;

    /// <summary>
    /// Gets or sets the longest prepared response, in frames at the output rate, that
    /// <see cref="SofaHrtfConvolution.Automatic"/> convolves directly (default 256; 1 to 65536).
    /// Longer responses use partitioned FFT convolution.
    /// </summary>
    public int PartitionedThresholdFrames { get; set; } = 256;

    /// <summary>
    /// Gets or sets the partition length of the FFT convolution, in frames (default 128; a power
    /// of two from 16 to 8192). It is the latency the FFT convolution adds, and filter changes
    /// happen once per partition.
    /// </summary>
    public int PartitionFrames { get; set; } = 128;

    /// <summary>
    /// Gets or sets the longest prepared response in frames at the output rate (default 8192;
    /// 16 to 1048576). A longer response (after trimming) is cut to this length, and
    /// <see cref="SofaHrtfPreparation.WasTruncated"/> reports it. Free-field head-related
    /// responses are a few hundred frames long; the cap only guards against unexpected files.
    /// </summary>
    public int MaxImpulseResponseFrames { get; set; } = 8192;

    /// <summary>Returns a copy of these settings.</summary>
    /// <returns>The copy.</returns>
    public SofaHrtfOptions Clone() => (SofaHrtfOptions)MemberwiseClone();

    internal void Validate()
    {
        if (!(GainDb >= -60f && GainDb <= 40f))
        {
            throw new ArgumentOutOfRangeException(nameof(GainDb), GainDb, "GainDb must be from -60 to 40.");
        }
        if (!Enum.IsDefined(Normalization))
        {
            throw new ArgumentOutOfRangeException(nameof(Normalization), Normalization, "Unknown normalisation.");
        }
        if (!Enum.IsDefined(Interpolation))
        {
            throw new ArgumentOutOfRangeException(nameof(Interpolation), Interpolation, "Unknown interpolation.");
        }
        if (!Enum.IsDefined(DelayHandling))
        {
            throw new ArgumentOutOfRangeException(nameof(DelayHandling), DelayHandling, "Unknown delay handling.");
        }
        if (!Enum.IsDefined(Convolution))
        {
            throw new ArgumentOutOfRangeException(nameof(Convolution), Convolution, "Unknown convolution.");
        }
        if (!(TrimThresholdDb >= -200f && TrimThresholdDb <= -20f))
        {
            throw new ArgumentOutOfRangeException(nameof(TrimThresholdDb), TrimThresholdDb, "TrimThresholdDb must be from -200 to -20.");
        }
        if (PartitionedThresholdFrames < 1 || PartitionedThresholdFrames > 65536)
        {
            throw new ArgumentOutOfRangeException(nameof(PartitionedThresholdFrames), PartitionedThresholdFrames, "PartitionedThresholdFrames must be from 1 to 65536.");
        }
        if (PartitionFrames < 16 || PartitionFrames > 8192 || (PartitionFrames & (PartitionFrames - 1)) != 0)
        {
            throw new ArgumentOutOfRangeException(nameof(PartitionFrames), PartitionFrames, "PartitionFrames must be a power of two from 16 to 8192.");
        }
        if (MaxImpulseResponseFrames < 16 || MaxImpulseResponseFrames > 1 << 20)
        {
            throw new ArgumentOutOfRangeException(nameof(MaxImpulseResponseFrames), MaxImpulseResponseFrames, "MaxImpulseResponseFrames must be from 16 to 1048576.");
        }
    }
}
