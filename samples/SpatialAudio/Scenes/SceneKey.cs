using System;

namespace SpatialAudio.Scenes;

/// <summary>A key a scene answers when heard live.</summary>
/// <param name="Key">The key.</param>
/// <param name="Help">What it does.</param>
/// <param name="Action">Does it, and returns a line saying what changed.</param>
internal sealed record SceneKey(char Key, string Help, Func<string> Action);
