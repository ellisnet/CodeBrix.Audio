using System;
using System.Collections.Generic;
using System.Linq;

namespace SpatialAudio.Scenes;

/// <summary>
/// Every scene the sample offers, in the order they are listed. A new scene is one class and one
/// line here.
/// </summary>
internal static class SceneRegistry
{
    private static readonly Func<Scene>[] Factories =
    [
        // Step 1 - the variable-rate player.
        () => new FootstepsScene(),
        () => new ManyPlaysScene(),
        () => new InterpolationScene(),

        // Step 3 - spatial sound.
        () => new OrbitScene(),
        () => new ApproachScene(),
        () => new FlybyScene(),
        () => new DirectivityScene(),
        () => new HeadTurnScene(),
        () => new CrowdScene(),
        () => new WallScene(),
        () => new BlendScene(),

        // Step 4 - acoustic locations.
        () => new LocationsTourScene(),
        () => new WalkScene(),
        () => new CustomLocationScene(),
        () => new ConvolutionScene(),
        () => new HybridScene(),

        // Step 4b - heard from inside (the sound outside, the listener inside something).
        () => new HeardInsideScene(),

        // Step 5 - speakers, Ambisonics, surround to headphones, perspective correction.
        () => new SpeakersScene(),
        () => new AmbisonicFileScene(),
        () => new AmbisonicBusScene(),
        () => new SurroundBedScene(),
        () => new PerspectiveScene(),

        // Step 6 - measured HRTFs (SOFA files), switched at run time.
        () => new HrtfSwitchScene(),
    ];

    /// <summary>A fresh instance of every scene.</summary>
    public static IReadOnlyList<Scene> All => Factories.Select(factory => factory()).ToArray();

    /// <summary>A fresh instance of the scene with an id, or null.</summary>
    /// <param name="id">The id (case-insensitive).</param>
    /// <returns>The scene, or null when there is none.</returns>
    public static Scene Find(string id) =>
        All.FirstOrDefault(scene => string.Equals(scene.Id, id, StringComparison.OrdinalIgnoreCase));
}
