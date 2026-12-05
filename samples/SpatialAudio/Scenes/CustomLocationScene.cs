using System.Numerics;
using CodeBrix.Audio.Engine.Acoustics;
using CodeBrix.Audio.Spatial;
using SpatialAudio.Sounds;

namespace SpatialAudio.Scenes;

/// <summary>A custom named location, defined physically and registered; then modified copies of it and of a built-in.</summary>
internal sealed class CustomLocationScene : SpatialSceneBase
{
    /// <summary>The name the sample registers its own location under.</summary>
    public const string CellarName = "Wine cellar (SpatialAudio sample)";

    private int which;
    private AcousticLocation[] places;

    /// <inheritdoc />
    public override string Id => "custom-location";

    /// <inheritdoc />
    public override string Title => "Custom location - a wine cellar defined from its size and materials";

    /// <inheritdoc />
    public override string Description =>
        "An application's own location, described physically: a vaulted wine cellar 6 m wide, 3 m high " +
        "and 14 m long, brick walls and vault over an earth floor, its decay times worked out by the " +
        "same Eyring calculation the built-ins use. It is registered by name and asked for by name. " +
        "Then two derived copies: the same cellar with the barrels gone (a third longer decay), and the " +
        "built-in cathedral 'but darker' (its treble decay cut to half), which shows deriving a variant " +
        "of a built-in under a new name.";

    /// <inheritdoc />
    public override double OfflineSeconds => 24.0;

    /// <inheritdoc />
    protected override void OnBegin(double startSeconds)
    {
        Space.MasterGain = LocationRenders.MasterGain;
        if (!AcousticLocationRegistry.TryGet(CellarName, out var cellar))
        {
            var room = new AcousticRoom(6f, 3f, 14f, new AcousticSurfaces(AcousticMaterial.Earth, AcousticMaterial.Brick, AcousticMaterial.Brick));
            cellar = AcousticLocation.FromRoom(CellarName, room);
            AcousticLocationRegistry.Register(cellar);
        }

        places =
        [
            AcousticLocationRegistry.Get(CellarName),
            cellar.WithDecayScale(new AcousticBands(1.33f, 1.33f, 1.33f), "Empty wine cellar (SpatialAudio sample)"),
            AcousticLocations.Cathedral,
            AcousticLocations.Cathedral.WithDecayScale(new AcousticBands(1f, 1f, 0.5f), "Dark cathedral (SpatialAudio sample)"),
        ];

        AddLooping(SoundOr(GeneratedSounds.Phrase(6.0)), new SpatialEmitterOptions { Position = new Vector3(0.6f, 0f, -2.5f) });
        Space.Location = places[0];

        AddKey('n', "next: cellar, empty cellar, cathedral, darker cathedral", () => Show((which + 1) % places.Length));
        AddGainKeys();

        AddStep(0.0, Describe(0), () => Show(0));
        AddStep(6.0, Describe(1), () => Show(1));
        AddStep(12.0, Describe(2), () => Show(2));
        AddStep(18.0, Describe(3), () => Show(3));
    }

    private string Show(int index)
    {
        which = index;
        Space.Location = places[index];
        return Describe(index);
    }

    private string Describe(int index)
    {
        var l = places[index];
        return $"{l.Name}: decay {l.DecayTimes.Low:F2} / {l.DecayTimes.Mid:F2} / {l.DecayTimes.High:F2} s";
    }
}
