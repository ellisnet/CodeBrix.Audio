using System;

namespace SpatialAudio.Scenes;

/// <summary>A timed change in a scene's offline render.</summary>
/// <param name="AtSeconds">When, on the scene's clock.</param>
/// <param name="Description">What the listener hears from then on.</param>
/// <param name="Action">The change.</param>
internal sealed record SceneStep(double AtSeconds, string Description, Action Action);
