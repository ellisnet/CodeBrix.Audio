using System;
using System.Numerics;
using CodeBrix.Audio.Engine.Acoustics;
using CodeBrix.Audio.Spatial;
using SpatialAudio.Sounds;

namespace SpatialAudio.Scenes;

/// <summary>Walking from one acoustic location into another: a living room, then a large cave, then back.</summary>
internal sealed class WalkScene : SpatialSceneBase
{
    private SpatialEmitter steps;
    private SpatialEmitter voice;
    private bool inCave;

    /// <inheritdoc />
    public override string Id => "walk";

    /// <inheritdoc />
    public override string Title => "Walk - from a living room into a large cave and back";

    /// <inheritdoc />
    public override string Description =>
        "Your own footsteps (just below and ahead of you) and a sound 3 m ahead that keeps calling. You " +
        "start in a furnished living room - short, soft, close. At 8 s you walk into a large cave: the " +
        "scene's location crossfades over two seconds, so the room's tail dies away while the cave's " +
        "long tail and its echoes build up; the footsteps now ring round the rock. At 20 s you walk back. " +
        "Listen for a smooth change with no jump in level and no click, and for both places overlapping " +
        "for a moment.";

    /// <inheritdoc />
    public override double OfflineSeconds => 30.0;

    /// <inheritdoc />
    protected override void OnBegin(double startSeconds)
    {
        Space.MasterGain = LocationRenders.MasterGain;
        Space.Location = AcousticLocations.LivingRoom;
        steps = AddLooping(SoundOr(GeneratedSounds.FootstepEvery(0.55)), new SpatialEmitterOptions
        {
            Position = new Vector3(0f, -1.4f, -0.3f),
            Gain = 0.8f,
        });
        voice = AddLooping(SoundOr(GeneratedSounds.Phrase(4.0)), new SpatialEmitterOptions { Position = new Vector3(0.5f, 0f, -3f), Gain = 0.8f });

        AddKey('c', "walk into the cave / back to the room", Toggle);
        AddGainKeys();

        AddStep(0.0, "In the living room", () => { });
        AddStep(8.0, "Walking into the large cave (2 s crossfade)", () => Set(true));
        AddStep(20.0, "Walking back into the living room", () => Set(false));
    }

    private string Toggle() => Set(!inCave);

    private string Set(bool cave)
    {
        inCave = cave;
        Space.Location = cave ? AcousticLocations.LargeCave : AcousticLocations.LivingRoom;
        return cave ? "into the large cave" : "back to the living room";
    }
}
