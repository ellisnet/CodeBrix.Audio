namespace CodeBrix.Audio.Spatial.Hrtf;

/// <summary>
/// A head-related rendering model - the seam every headphone renderer in the library plugs into.
/// It is a FACTORY: it holds whatever the model shares (options, measured data) and creates one
/// stateful <see cref="HrtfRenderer"/> per sound source.
/// </summary>
/// <remarks>
/// <para>
/// The built-in model is <see cref="AnalyticHeadModel"/> (a parametric head: no data, no licence).
/// Other models - a measured HRTF loaded from a SOFA file, for instance - derive from this class
/// and <see cref="HrtfRenderer"/>; everything they need is public, so they can live in another
/// assembly. A scene uses its model for every emitter (<see cref="SpatialScene.Hrtf"/>), and the
/// same seam is what fixed-direction "virtual speakers" render through, so anything that decodes
/// to headphones from directions can use any model.
/// </para>
/// <para>
/// CONTRACT FOR IMPLEMENTERS.
/// </para>
/// <list type="bullet">
/// <item><description>
/// A model is shared: <see cref="CreateRenderer"/> may be called from any thread, at any time,
/// concurrently, and the model must not change afterwards in a way its renderers can see (make it
/// immutable). It is called on a CONTROL thread, never the audio thread, so it may allocate.
/// </description></item>
/// <item><description>
/// Each renderer belongs to one source and is driven by one thread at a time (the audio thread).
/// See <see cref="HrtfRenderer"/> for the per-call contract.
/// </description></item>
/// <item><description>
/// Changing model at run time is the caller's crossfade: it creates new renderers from the new
/// model, feeds old and new the same signal and directions for a moment with complementary gains
/// on the INPUT, and then drops the old ones. A renderer therefore needs no knowledge of other
/// models, and must start cleanly from <see cref="HrtfRenderer.Reset"/> state.
/// </description></item>
/// </list>
/// </remarks>
public abstract class HrtfModel
{
    /// <summary>Gets a short human-readable name for the model (for logs and user interfaces).</summary>
    public abstract string Name { get; }

    /// <summary>
    /// Creates the per-source renderer. Called on a control thread; may allocate.
    /// </summary>
    /// <param name="setup">The sample rate and the most frames one <see cref="HrtfRenderer.Process"/> call will pass.</param>
    /// <returns>A renderer in its reset state.</returns>
    public abstract HrtfRenderer CreateRenderer(HrtfRendererSetup setup);

    /// <inheritdoc />
    public override string ToString() => Name;
}
