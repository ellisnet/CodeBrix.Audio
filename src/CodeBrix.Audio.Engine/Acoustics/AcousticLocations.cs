namespace CodeBrix.Audio.Engine.Acoustics;

/// <summary>
/// The BUILT-IN acoustic locations, all listed (and name-protected) in
/// <see cref="AcousticLocationRegistry"/>.
/// </summary>
/// <remarks>
/// <para>
/// EVERY BUILT-IN IS DEFINED PHYSICALLY: plausible dimensions and a material per surface, turned into
/// acoustic values by exactly the code an application uses
/// (<see cref="AcousticLocation.ParametersFromRoom"/>), and then ADJUSTED where a box of uniform surfaces
/// falls short of the real place - each adjustment is recorded in a comment beside it. Spaces that are
/// not rooms (the outdoor ones, the echoing ones, under water) get explicit echo and absorption
/// settings on top. The values are this library's own; none is taken from any other product's presets.
/// </para>
/// <para>
/// HEARD FROM INSIDE (<see cref="HeardFromInside"/>, listed last in <see cref="All"/>): sixteen locations
/// where the sound is made OUTSIDE and heard from INSIDE something - the next room through a wall, a
/// closed car, under blankets, in the womb. Each is the listener's own space plus an
/// <see cref="AcousticBarrier"/> that muffles the direct sound and the reverb's input alike. The womb,
/// the egg, the helmet and the head under water are ARTISTIC APPROXIMATIONS. None of them adds any sound
/// of its own: they only shape the sound they are given.
/// </para>
/// <para>
/// The decay times listed in each summary are those the location asks for (low / mid / high band,
/// seconds).
/// </para>
/// </remarks>
public static class AcousticLocations
{
    // Composite surfaces for the built-ins (values chosen here, like the built-in materials): what a real
    // room has on a surface besides its bare construction.
    private static readonly AcousticMaterial Furnishings = new("Furnishings", new(0.15f, 0.35f, 0.45f), 0.5f);
    private static readonly AcousticMaterial TowelsAndDoor = new("Towels and a door", new(0.10f, 0.25f, 0.35f), 0.3f);
    private static readonly AcousticMaterial PewsOnStone = new("Pews on a stone floor", new(0.10f, 0.15f, 0.18f), 0.5f);
    private static readonly AcousticMaterial StoneWithWindows = new("Stone with tall windows", new(0.09f, 0.045f, 0.045f), 0.3f);
    private static readonly AcousticMaterial CarsOnConcrete = new("Parked cars on concrete", new(0.08f, 0.12f, 0.15f), 0.7f);
    private static readonly AcousticMaterial RubbleFloor = new("Rubble and silt", new(0.12f, 0.25f, 0.35f), 0.6f);

    // For the heard-from-inside locations (values chosen here too). Bedding: thick, soft and fibrous.
    // Tent fabric: thin, and absorbent seen from inside because most of the sound passes straight out
    // through it. Soft tissue and eggshell: artistic, for the womb and the egg.
    private static readonly AcousticMaterial Bedding = new("Bedding", new(0.20f, 0.60f, 0.80f), 0.40f);
    private static readonly AcousticMaterial TentFabric = new("Tent fabric", new(0.50f, 0.60f, 0.55f), 0.30f);
    private static readonly AcousticMaterial SoftTissue = new("Soft tissue", new(0.30f, 0.55f, 0.75f), 0.50f);
    private static readonly AcousticMaterial Eggshell = new("Eggshell", new(0.05f, 0.08f, 0.15f), 0.20f);

    // ---- None -------------------------------------------------------------------------------------

    /// <summary>No location - the dry sound (the same object as <see cref="AcousticLocation.None"/>).</summary>
    public static AcousticLocation None => AcousticLocation.None;

    // ---- Outdoors ---------------------------------------------------------------------------------

    /// <summary>An open field: grass underfoot and nothing else for a long way - a ground reflection and the faintest distant wash.</summary>
    public static AcousticLocation OpenField { get; } = Build("Open field",
        new AcousticRoom(200f, 60f, 200f, new AcousticSurfaces(AcousticMaterial.Grass, AcousticMaterial.OpenAir, AcousticMaterial.OpenAir)),
        p =>
        {
            // A box open on five sides has almost no decay by Eyring; what an open field really has is a
            // faint, short wash from distant trees and terrain. Set explicitly.
            p.DecayTimes = new AcousticBands(0.6f, 0.45f, 0.25f);
            p.WetLevel = 0.06f;
            p.PreDelaySeconds = 0.04f;
            p.Diffusion = 0.9f;
            p.Density = 0.6f;
            // The ground reflection is the one strong early reflection outdoors; place the pair at standing
            // height so it arrives a few milliseconds after the direct sound.
            p.SourcePosition = new System.Numerics.Vector3(100f, 1.6f, 95f);
            p.ListenerPosition = new System.Numerics.Vector3(100f, 1.6f, 100f);
        });

    /// <summary>A forest: trunks and foliage scatter the sound into a soft, diffuse wash that loses its treble.</summary>
    public static AcousticLocation Forest { get; } = Build("Forest",
        new AcousticRoom(80f, 25f, 80f, new AcousticSurfaces(AcousticMaterial.Earth, AcousticMaterial.Foliage, AcousticMaterial.Foliage)),
        p =>
        {
            // The box is a clearing walled by trees; a box model cannot know that sound also scatters off
            // every trunk inside it, so the decay is set explicitly: about a second in the lows, shorter
            // in the treble the leaves absorb.
            p.DecayTimes = new AcousticBands(1.3f, 1.0f, 0.5f);
            p.WetLevel = 0.22f;
            p.Diffusion = 1f;
            p.Density = 0.7f;
            p.EarlyReflectionLevel = 0.5f; // the "walls" are scattering foliage, not mirrors
        });

    /// <summary>A canyon: two rock walls 40 m apart; distinct echoes flutter between them and a far cliff answers late.</summary>
    public static AcousticLocation Canyon { get; } = Build("Canyon",
        new AcousticRoom(40f, 80f, 300f, new AcousticSurfaces(AcousticMaterial.RoughStone, AcousticMaterial.OpenAir,
            AcousticMaterial.RoughStone, AcousticMaterial.RoughStone, AcousticMaterial.OpenAir, AcousticMaterial.OpenAir)),
        p =>
        {
            // Two parallel walls do not make a diffuse reverberant field (Eyring treats the box as if they
            // did); the character is the echoes. The wash between them is kept short and quiet.
            p.DecayTimes = new AcousticBands(2.2f, 1.8f, 1.0f);
            p.WetLevel = 0.18f;
            p.Diffusion = 0.5f;
            // Echoes: across the canyon and back (2 x 40 m / 343 m/s = 0.233 s), repeating; and a far
            // cliff about 150 m away (0.875 s), duller.
            p.Echoes.Add(new AcousticEcho(0.233f, 0.4f, 0.35f, 0.45f));
            p.Echoes.Add(new AcousticEcho(0.875f, 0.3f, 0.55f, 0.15f));
        });

    // ---- Rooms ------------------------------------------------------------------------------------

    /// <summary>A walk-in closet full of clothes: tiny, close and dead.</summary>
    public static AcousticLocation Closet { get; } = Build("Closet",
        new AcousticRoom(1.2f, 2.4f, 1.0f, new AcousticSurfaces(AcousticMaterial.WoodenFloor, AcousticMaterial.Plaster,
            AcousticMaterial.HeavyCurtain, AcousticMaterial.HeavyCurtain, AcousticMaterial.WoodPanel, AcousticMaterial.HeavyCurtain)),
        null);

    /// <summary>A small, sparsely furnished room (a bedroom or study).</summary>
    public static AcousticLocation SmallRoom { get; } = Build("Small room",
        new AcousticRoom(3f, 2.5f, 3.5f, new AcousticSurfaces(AcousticMaterial.WoodenFloor, AcousticMaterial.Plaster,
            AcousticMaterial.Plaster, AcousticMaterial.Plaster, AcousticMaterial.Glass, AcousticMaterial.HeavyCurtain)),
        null);

    /// <summary>A medium-sized room with hard walls, a window and a little furniture.</summary>
    public static AcousticLocation MediumRoom { get; } = Build("Medium room",
        new AcousticRoom(5f, 2.7f, 6f, new AcousticSurfaces(AcousticMaterial.WoodenFloor, AcousticMaterial.Plaster,
            AcousticMaterial.Plaster, AcousticMaterial.Plaster, AcousticMaterial.Glass, Furnishings)),
        null);

    /// <summary>A large, mostly empty room - a function room or a studio floor.</summary>
    public static AcousticLocation LargeRoom { get; } = Build("Large room",
        new AcousticRoom(10f, 3.5f, 14f, new AcousticSurfaces(AcousticMaterial.WoodenFloor, AcousticMaterial.Plaster,
            AcousticMaterial.Plaster, AcousticMaterial.Brick, AcousticMaterial.Glass, Furnishings)),
        null);

    /// <summary>A furnished living room: carpet, curtains and a sofa.</summary>
    public static AcousticLocation LivingRoom { get; } = Build("Living room",
        new AcousticRoom(5f, 2.6f, 6f, new AcousticSurfaces(AcousticMaterial.Carpet, AcousticMaterial.Plaster,
            AcousticMaterial.Plaster, AcousticMaterial.Audience, AcousticMaterial.Glass, AcousticMaterial.HeavyCurtain)),
        null);

    /// <summary>A tiled bathroom: small, hard and ringing.</summary>
    public static AcousticLocation TiledBathroom { get; } = Build("Tiled bathroom",
        new AcousticRoom(2.5f, 2.5f, 3f, new AcousticSurfaces(AcousticMaterial.CeramicTile, AcousticMaterial.Plaster,
            AcousticMaterial.CeramicTile, AcousticMaterial.CeramicTile, AcousticMaterial.CeramicTile, TowelsAndDoor)),
        null);

    /// <summary>A long, narrow hallway.</summary>
    public static AcousticLocation Hallway { get; } = Build("Hallway",
        new AcousticRoom(1.6f, 2.6f, 12f, new AcousticSurfaces(AcousticMaterial.WoodenFloor, AcousticMaterial.Plaster, AcousticMaterial.Plaster)),
        null);

    /// <summary>A concrete stairwell several floors high.</summary>
    public static AcousticLocation Stairwell { get; } = Build("Stairwell",
        new AcousticRoom(3f, 15f, 5f, AcousticSurfaces.All(AcousticMaterial.Concrete)),
        p =>
        {
            // A sealed concrete box would hold its lows for over ten seconds; the doors, landings and
            // the steel stair itself let them go. Low band capped at 1.4 times the mid.
            p.DecayTimes = p.DecayTimes with { Low = MathF.Min(p.DecayTimes.Low, 1.4f * p.DecayTimes.Mid) };
        });

    /// <summary>A recording booth: acoustically treated, as dry as a room gets.</summary>
    public static AcousticLocation RecordingBooth { get; } = Build("Recording booth",
        new AcousticRoom(1.8f, 2.2f, 2f, new AcousticSurfaces(AcousticMaterial.Carpet, AcousticMaterial.AcousticTile, AcousticMaterial.AcousticTile)),
        null);

    // ---- Halls and churches -----------------------------------------------------------------------

    /// <summary>A small hall - a recital room or a village hall.</summary>
    public static AcousticLocation SmallHall { get; } = Build("Small hall",
        new AcousticRoom(12f, 6f, 20f, new AcousticSurfaces(AcousticMaterial.WoodenFloor, AcousticMaterial.Plaster,
            AcousticMaterial.Plaster, AcousticMaterial.Plaster, AcousticMaterial.WoodPanel, AcousticMaterial.Audience)),
        null);

    /// <summary>A large hall with hard walls and rows of seats.</summary>
    public static AcousticLocation LargeHall { get; } = Build("Large hall",
        new AcousticRoom(25f, 12f, 40f, new AcousticSurfaces(AcousticMaterial.Audience, AcousticMaterial.Plaster,
            AcousticMaterial.Stone, AcousticMaterial.Stone, AcousticMaterial.Plaster, AcousticMaterial.Plaster)),
        null);

    /// <summary>A concert hall: an audience on the floor, wood-lined walls, a warm two-second tail.</summary>
    public static AcousticLocation ConcertHall { get; } = Build("Concert hall",
        new AcousticRoom(28f, 18f, 45f, new AcousticSurfaces(AcousticMaterial.Audience, AcousticMaterial.Plaster,
            AcousticMaterial.WoodPanel, AcousticMaterial.WoodPanel, AcousticMaterial.WoodPanel, AcousticMaterial.Plaster)),
        null);

    /// <summary>An auditorium or lecture theatre: seated, treated, clear rather than reverberant.</summary>
    public static AcousticLocation Auditorium { get; } = Build("Auditorium",
        new AcousticRoom(30f, 10f, 35f, new AcousticSurfaces(AcousticMaterial.Audience, AcousticMaterial.AcousticTile,
            AcousticMaterial.Plaster, AcousticMaterial.Plaster, AcousticMaterial.WoodPanel, AcousticMaterial.HeavyCurtain)),
        null);

    /// <summary>A parish church: stone walls, a timber roof, wooden pews.</summary>
    public static AcousticLocation Church { get; } = Build("Church",
        new AcousticRoom(14f, 12f, 30f, new AcousticSurfaces(PewsOnStone, AcousticMaterial.WoodPanel,
            StoneWithWindows, StoneWithWindows, AcousticMaterial.Stone, AcousticMaterial.Stone)),
        null);

    /// <summary>A cathedral: a vast stone nave and a long, smooth tail.</summary>
    public static AcousticLocation Cathedral { get; } = Build("Cathedral",
        new AcousticRoom(30f, 28f, 90f, new AcousticSurfaces(PewsOnStone, AcousticMaterial.Stone,
            StoneWithWindows, StoneWithWindows, AcousticMaterial.Stone, StoneWithWindows)),
        null);

    // ---- Underground and enclosed -----------------------------------------------------------------

    /// <summary>A small cave: rough rock close around.</summary>
    public static AcousticLocation SmallCave { get; } = Build("Small cave",
        new AcousticRoom(5f, 3f, 8f, new AcousticSurfaces(AcousticMaterial.Earth, AcousticMaterial.RoughStone, AcousticMaterial.RoughStone)),
        null);

    /// <summary>A large cave: a huge rock chamber with a long tail and echoes from its far walls.</summary>
    public static AcousticLocation LargeCave { get; } = Build("Large cave",
        new AcousticRoom(40f, 25f, 120f, new AcousticSurfaces(RubbleFloor, AcousticMaterial.RoughStone, AcousticMaterial.RoughStone)),
        p =>
        {
            // A real cavern's irregular passages and side chambers swallow the lows a sealed box keeps:
            // low band capped at 1.5 times the mid.
            p.DecayTimes = p.DecayTimes with { Low = MathF.Min(p.DecayTimes.Low, 1.5f * p.DecayTimes.Mid) };
            // Echoes off the far end and a side gallery (the box's own reflections stop at second order).
            p.Echoes.Add(new AcousticEcho(0.42f, 0.22f, 0.45f, 0.25f));
            p.Echoes.Add(new AcousticEcho(0.69f, 0.15f, 0.55f, 0.2f));
        });

    /// <summary>A road tunnel: concrete, long and open at both ends.</summary>
    public static AcousticLocation Tunnel { get; } = Build("Tunnel",
        new AcousticRoom(8f, 6f, 200f, new AcousticSurfaces(AcousticMaterial.Concrete, AcousticMaterial.Concrete,
            AcousticMaterial.Concrete, AcousticMaterial.Concrete, AcousticMaterial.OpenAir, AcousticMaterial.OpenAir)),
        p =>
        {
            // Traffic, ventilation fittings and the open ends take the lows a sealed concrete tube would
            // keep. Low band capped at 1.4 times the mid.
            p.DecayTimes = p.DecayTimes with { Low = MathF.Min(p.DecayTimes.Low, 1.4f * p.DecayTimes.Mid) };
        });

    /// <summary>A sewer pipe: a narrow concrete tube with water underfoot - tight, metallic flutter.</summary>
    public static AcousticLocation SewerPipe { get; } = Build("Sewer pipe",
        new AcousticRoom(2f, 2f, 80f, new AcousticSurfaces(AcousticMaterial.WaterSurface, AcousticMaterial.Concrete,
            AcousticMaterial.Concrete, AcousticMaterial.Concrete, AcousticMaterial.OpenAir, AcousticMaterial.OpenAir)),
        null);

    /// <summary>An underground car park: low concrete ceiling over a huge floor.</summary>
    public static AcousticLocation ParkingGarage { get; } = Build("Parking garage",
        new AcousticRoom(50f, 2.6f, 70f, new AcousticSurfaces(CarsOnConcrete, AcousticMaterial.Concrete, AcousticMaterial.Concrete)),
        p =>
        {
            // Open ramps and ventilation take the lows. Low band capped at 1.4 times the mid.
            p.DecayTimes = p.DecayTimes with { Low = MathF.Min(p.DecayTimes.Low, 1.4f * p.DecayTimes.Mid) };
        });

    /// <summary>Inside a car: tiny, upholstered, with glass all round.</summary>
    public static AcousticLocation CarInterior { get; } = Build("Car interior",
        new AcousticRoom(1.4f, 1.1f, 2.2f, new AcousticSurfaces(AcousticMaterial.Carpet, AcousticMaterial.HeavyCurtain,
            AcousticMaterial.Glass, AcousticMaterial.Glass, AcousticMaterial.Glass, AcousticMaterial.Audience)),
        null);

    // ---- Large venues -----------------------------------------------------------------------------

    /// <summary>An indoor arena: tiers of seats under a metal roof.</summary>
    public static AcousticLocation Arena { get; } = Build("Arena",
        new AcousticRoom(110f, 35f, 150f, new AcousticSurfaces(AcousticMaterial.Concrete, AcousticMaterial.Metal, AcousticMaterial.Audience)),
        p =>
        {
            // The roof's steelwork, lighting rigs and the crowd's bodies absorb lows a box model cannot
            // see. Low band capped at 1.5 times the mid.
            p.DecayTimes = p.DecayTimes with { Low = MathF.Min(p.DecayTimes.Low, 1.5f * p.DecayTimes.Mid) };
        });

    /// <summary>An open-air stadium: stands all round, open to the sky.</summary>
    public static AcousticLocation Stadium { get; } = Build("Stadium",
        new AcousticRoom(200f, 40f, 250f, new AcousticSurfaces(AcousticMaterial.Grass, AcousticMaterial.OpenAir, AcousticMaterial.Audience)),
        null);

    // ---- Special ----------------------------------------------------------------------------------

    /// <summary>
    /// Under water - an ARTISTIC APPROXIMATION, not a physical model: everything is strongly low-passed
    /// and muffled, with a short, dense, dark wash. Sound travels about 4.3 times faster in water; this
    /// location's <see cref="AcousticLocation.SpeedOfSound"/> (1480 m/s) is a suggestion a spatial scene
    /// can be created with (<c>SpatialSceneOptions.SpeedOfSound</c>, which drives Doppler); the head
    /// model's interaural cues are not changed.
    /// </summary>
    public static AcousticLocation Underwater { get; } = Build("Underwater",
        new AcousticRoom(25f, 3f, 12f, AcousticSurfaces.All(AcousticMaterial.CeramicTile)),
        p =>
        {
            // A tiled pool would ring for seconds in air; under water the ear hears a muffled, close,
            // dense wash. Everything here is set by intent rather than computed.
            p.DryBands = new AcousticBands(0.9f, 0.22f, 0.03f);
            p.DecayTimes = new AcousticBands(1.1f, 0.6f, 0.15f);
            p.WetLevel = 0.5f;
            p.Diffusion = 1f;
            p.Density = 1f;
            p.Modulation = 0.6f;
            p.EarlyReflectionLevel = 0.3f;
            p.SpeedOfSound = 1480f;
            p.Resonances.Clear();
        });

    // ---- Heard from inside: through a building ----------------------------------------------------
    //
    // THE SOUND IS MADE OUTSIDE AND HEARD FROM INSIDE SOMETHING. Each of these is the listener's own
    // space (defined physically like every built-in) with a BARRIER (AcousticBarrier) between it and the
    // sources; the barrier muffles the direct sound and what feeds the space's reverb alike. The barrier
    // values were CHOSEN HERE from general acoustics reasoning - none comes from any product's presets or
    // any published table: by the mass law a heavier barrier cuts more of the highs, more steeply, and
    // more level; joints, gaps and glass let more mids through than a solid wall; fluids and tissue pass
    // the lows; thin fabric cuts little. The level drops are deliberately MUCH SMALLER than real
    // transmission losses (a real party wall takes 40 dB or more) so that the sound stays usable at a
    // normal mix level - turn the emitter or the effect down for realism. Panel resonances are kept
    // broad and gentle: the boom of a surface vibrating as a whole, not a ringing tone.

    /// <summary>
    /// The next room, through a wall: the sound is in the room next door and the listener hears it
    /// through a plastered partition - dull, quieter, a little boomy - in a furnished room of their own.
    /// </summary>
    public static AcousticLocation NextRoomThroughWall { get; } = BuildHeard("Next room through a wall",
        new AcousticRoom(4f, 2.6f, 4.5f, new AcousticSurfaces(AcousticMaterial.WoodenFloor, AcousticMaterial.Plaster,
            AcousticMaterial.Plaster, AcousticMaterial.Plaster, AcousticMaterial.Glass, Furnishings)),
        // A plastered partition: solid enough that little above a few hundred hertz survives (12 dB/octave
        // from 350 Hz), 20 dB quieter, and a broad boost round 110 Hz where the panel moves as a whole.
        // (The listener's own room then adds its reflections and tail, which in a scene make up several
        // dB of that drop again - the drops of the building barriers were set with that in mind, so the
        // sound next door ends up clearly quieter than in the open.)
        new AcousticBarrier(350f, AcousticBarrierSlope.DecibelsPerOctave12, 20f, 110f, 1.2f, 3f),
        null);

    /// <summary>
    /// Through a closed door: the sound is on the other side of an ordinary interior door - muffled, but
    /// with more of the voice's middle coming through the door's thinner leaf and the gaps round it than
    /// through a wall.
    /// </summary>
    public static AcousticLocation ThroughClosedDoor { get; } = BuildHeard("Through a closed door",
        new AcousticRoom(3.5f, 2.5f, 4f, new AcousticSurfaces(AcousticMaterial.WoodenFloor, AcousticMaterial.Plaster,
            AcousticMaterial.Plaster, AcousticMaterial.Plaster, AcousticMaterial.WoodPanel, Furnishings)),
        // A light hollow door and the gaps at its edges: the cut starts higher than a wall's (900 Hz) and
        // the level drop is smaller (16 dB); a mild boom round 180 Hz from the leaf.
        new AcousticBarrier(900f, AcousticBarrierSlope.DecibelsPerOctave12, 16f, 180f, 1.0f, 2f),
        null);

    /// <summary>
    /// Behind a window: the sound is outdoors and the listener is in a furnished room behind closed
    /// double glazing - the street turned into a distant, dulled version of itself.
    /// </summary>
    public static AcousticLocation BehindWindow { get; } = BuildHeard("Behind a window",
        new AcousticRoom(5f, 2.6f, 6f, new AcousticSurfaces(AcousticMaterial.Carpet, AcousticMaterial.Plaster,
            AcousticMaterial.Plaster, AcousticMaterial.Audience, AcousticMaterial.Glass, AcousticMaterial.HeavyCurtain)),
        // Glass is light and stiff: mids pass better than through a wall (cut from 1.2 kHz, 12 dB/octave),
        // but the sealed panes take a good deal of level (18 dB); the panes and the air between them
        // resonate together low down, a broad lift round 200 Hz.
        new AcousticBarrier(1200f, AcousticBarrierSlope.DecibelsPerOctave12, 18f, 200f, 1.5f, 4f),
        null);

    /// <summary>
    /// Neighbours through the ceiling or floor: the sound is in the flat above or below, through a
    /// concrete slab - mostly low thumps (footsteps, a bass line, a door slammed), the rest gone.
    /// </summary>
    public static AcousticLocation NeighboursThroughCeiling { get; } = BuildHeard("Neighbours through the ceiling",
        new AcousticRoom(3.5f, 2.5f, 4f, new AcousticSurfaces(AcousticMaterial.Carpet, AcousticMaterial.Plaster,
            AcousticMaterial.Plaster, AcousticMaterial.Plaster, AcousticMaterial.Glass, AcousticMaterial.HeavyCurtain)),
        // A massive slab: only the lows survive (24 dB/octave from 160 Hz), 24 dB down, and the slab's own
        // heavy response gives the thump its weight (a broad lift round 60 Hz).
        new AcousticBarrier(160f, AcousticBarrierSlope.DecibelsPerOctave24, 24f, 60f, 1.5f, 5f),
        null);

    /// <summary>
    /// Outside a club or a party: the music is inside, and the listener stands in the street or the
    /// corridor outside - the bass line and the kick drum, and nothing else.
    /// </summary>
    public static AcousticLocation OutsideClub { get; } = BuildHeard("Outside a club",
        // A street between buildings: brick walls either side, open to the sky and at both ends.
        new AcousticRoom(10f, 12f, 60f, new AcousticSurfaces(AcousticMaterial.Concrete, AcousticMaterial.OpenAir,
            AcousticMaterial.Brick, AcousticMaterial.Brick, AcousticMaterial.OpenAir, AcousticMaterial.OpenAir)),
        // Thick walls, lobbies and doors: bass only (24 dB/octave from 120 Hz). A club is loud, so the drop
        // is kept to 10 dB; the walls and the building's structure add a broad lift round 70 Hz.
        new AcousticBarrier(120f, AcousticBarrierSlope.DecibelsPerOctave24, 10f, 70f, 1.2f, 4f),
        p =>
        {
            // Like the open field and canyon, a street does not hold a diffuse field the way a sealed box
            // does: a short, quiet wash off the facades, set explicitly.
            p.DecayTimes = new AcousticBands(1.0f, 0.8f, 0.5f);
            p.WetLevel = 0.15f;
        });

    // ---- Heard from inside: a vehicle or a shell --------------------------------------------------

    /// <summary>
    /// Inside a closed car, the sound OUTSIDE it (traffic, a siren, someone shouting at the window): the
    /// body and glass muffle it and the small upholstered cabin closes in round it. For a sound inside the
    /// car (a passenger, the radio) use <see cref="CarInterior"/>.
    /// </summary>
    public static AcousticLocation InsideClosedCar { get; } = BuildHeard("Inside a closed car",
        CarInterior.Room!,
        // Steel panels, sealed glass and trim: cut from 500 Hz at 18 dB/octave, 14 dB down, and the familiar
        // cabin boom - a broad lift round 90 Hz where the body panels and the cabin air work together.
        new AcousticBarrier(500f, AcousticBarrierSlope.DecibelsPerOctave18, 14f, 90f, 1.0f, 3f),
        p =>
        {
            // The sound reaches the cabin through the whole body, not from one point by a window, and
            // the box model's close reflections, adding up almost in phase in so small a space, would
            // make the car louder than the street. A quarter of their level (measured: they add about
            // 4.8 dB to a broadband sound 2.5 m away in a scene).
            p.EarlyReflectionLevel = 0.25f;
            // The cabin's own reverberation of what comes through, at half the box model's level.
            p.WetLevel = 0.5f;
        });

    /// <summary>
    /// Inside an aircraft cabin, the sound outside the fuselage: insulated skin and trim leave a low,
    /// dull rumble of whatever is outside, in a long, upholstered cabin.
    /// </summary>
    public static AcousticLocation AircraftCabin { get; } = BuildHeard("Aircraft cabin",
        // A narrow tube of seats, trim panels and carpet.
        new AcousticRoom(3.6f, 2.1f, 24f, new AcousticSurfaces(AcousticMaterial.Audience, AcousticMaterial.WoodPanel,
            AcousticMaterial.WoodPanel, AcousticMaterial.WoodPanel, AcousticMaterial.Carpet, AcousticMaterial.Carpet)),
        // Light skin plus thick insulation blankets: a low cut (400 Hz, 18 dB/octave) and a large drop
        // (18 dB); a gentle lift round 150 Hz from the skin panels.
        new AcousticBarrier(400f, AcousticBarrierSlope.DecibelsPerOctave18, 18f, 150f, 0.8f, 2f),
        null);

    /// <summary>
    /// Inside a submarine or a ship's hull, the sound outside it, through steel: dull, heavy and with a
    /// metallic, ringing boom, in a cramped steel compartment.
    /// </summary>
    public static AcousticLocation InsideShipHull { get; } = BuildHeard("Inside a ship hull",
        new AcousticRoom(3f, 2.2f, 6f, AcousticSurfaces.All(AcousticMaterial.Metal)),
        // Thick steel plate: a low cut (300 Hz, 18 dB/octave), 20 dB down, and - unlike a wall's - a
        // NARROWER, stronger resonance (Q 4, +6 dB round 180 Hz): plate rings rather than thuds.
        new AcousticBarrier(300f, AcousticBarrierSlope.DecibelsPerOctave18, 20f, 180f, 4f, 6f),
        p =>
        {
            // A sealed steel box would ring for seconds; pipework, equipment, bunks and lagging take
            // that down. Set explicitly: a short, hard, slightly metallic tail.
            p.DecayTimes = new AcousticBands(0.8f, 0.7f, 0.45f);
        });

    /// <summary>
    /// Inside a helmet - a motorcycle helmet or a space suit's - the sound outside it: an ARTISTIC
    /// APPROXIMATION (a hard shell, foam padding round the ears and a visor in front; the real thing
    /// depends on the helmet and is dominated in practice by wind or the suit's own systems, which this
    /// library does not add). Dulled, close and boxy.
    /// </summary>
    public static AcousticLocation InsideHelmet { get; } = BuildHeard("Inside a helmet",
        // A head-sized shell lined with foam, the visor in front.
        new AcousticRoom(0.3f, 0.32f, 0.34f, new AcousticSurfaces(AcousticMaterial.AcousticTile, AcousticMaterial.AcousticTile,
            AcousticMaterial.AcousticTile, AcousticMaterial.AcousticTile, AcousticMaterial.Glass, AcousticMaterial.AcousticTile)),
        // Shell and padding take the highs (cut from 1.5 kHz, 12 dB/octave), 12 dB down; the small cavity
        // gives the boxy colour, a lift round 350 Hz.
        new AcousticBarrier(1500f, AcousticBarrierSlope.DecibelsPerOctave12, 12f, 350f, 2f, 4f),
        p =>
        {
            // Too small for a reverberant field: only the close, comb-like reflections off the shell and
            // visor, and the faintest wash.
            p.DecayTimes = new AcousticBands(0.12f, 0.08f, 0.05f);
            p.WetLevel = 0.1f;
            // In a box this small every reflection arrives within a millisecond or two and they add up
            // almost in phase: at the box model's full level the helmet would be far LOUDER than the
            // open air. A third of it (measured: they add about 3.9 dB to a broadband sound 2.5 m away
            // in a scene): close and boxy.
            p.EarlyReflectionLevel = 0.35f;
        });

    // ---- Heard from inside: something soft or small ---------------------------------------------

    /// <summary>
    /// Under the blankets, or in a sleeping bag: thick soft fabric over the head - the world outside
    /// softened and a little quieter, in a tiny, dead space.
    /// </summary>
    public static AcousticLocation UnderBlankets { get; } = BuildHeard("Under blankets",
        new AcousticRoom(0.6f, 0.4f, 1.0f, AcousticSurfaces.All(Bedding)),
        // Fibrous layers absorb the highs gradually rather than blocking anything: cut from 800 Hz at
        // 12 dB/octave, only 6 dB down overall, no resonance.
        new AcousticBarrier(800f, AcousticBarrierSlope.DecibelsPerOctave12, 6f),
        p =>
        {
            // Bedding round the head absorbs far more than a box of it reflects, and in so small a space
            // the box model's reflections add up almost in phase: a fifth of their level (measured: they
            // add about 2.7 dB to a broadband sound 2.5 m away in a scene).
            p.EarlyReflectionLevel = 0.2f;
            // The faintest, shortest wash: the critical-distance estimate means little this close.
            p.WetLevel = 0.4f;
        });

    /// <summary>
    /// Inside a tent: thin fabric between the listener and the outdoors - barely muffled and only a
    /// little quieter, in a small, almost dead space.
    /// </summary>
    public static AcousticLocation InsideTent { get; } = BuildHeard("Inside a tent",
        // A groundsheet on earth, fabric walls and roof.
        new AcousticRoom(2.2f, 1.3f, 2.2f, new AcousticSurfaces(AcousticMaterial.Earth, TentFabric, TentFabric)),
        // Thin fabric: the gentlest slope (6 dB/octave) from high up (4 kHz) and a 3 dB drop.
        new AcousticBarrier(4000f, AcousticBarrierSlope.DecibelsPerOctave6, 3f),
        p =>
        {
            // Thin fabric walls hardly reflect at all: a fifth of the box model's level (measured: they
            // add well under 1 dB to a broadband sound 2.5 m away in a scene), so the tent sounds nearly
            // like the open air it barely keeps out.
            p.EarlyReflectionLevel = 0.2f;
            // Most of the sound passes out through the walls rather than building up inside.
            p.WetLevel = 0.2f;
        });

    /// <summary>
    /// Head under a pillow, or ears covered by hands or ear muffs: the outside world dulled and distant,
    /// with the hollow boom of the covered ear.
    /// </summary>
    public static AcousticLocation UnderPillow { get; } = BuildHeard("Under a pillow",
        new AcousticRoom(0.4f, 0.25f, 0.5f, AcousticSurfaces.All(Bedding)),
        // A dense pillow pressed over the ear: cut from 500 Hz at 12 dB/octave, 10 dB down, and the
        // occluded-ear boom - a broad lift round 250 Hz.
        new AcousticBarrier(500f, AcousticBarrierSlope.DecibelsPerOctave12, 10f, 250f, 1.0f, 3f),
        p =>
        {
            // The box model gives a pocket this size and this soft the shortest decay a location may have
            // in every band; what is heard is the hand or pillow cupped round the ear. Set explicitly to a
            // very short, slightly hollow tail.
            p.DecayTimes = new AcousticBands(0.12f, 0.09f, 0.07f);
            // As under blankets: soft and absorbent, not a reflecting box (measured: they add about 3 dB
            // to a broadband sound 2.5 m away in a scene).
            p.EarlyReflectionLevel = 0.15f;
            p.WetLevel = 0.4f; // as under blankets
        });

    /// <summary>
    /// Inside a cupboard or a box, the sound outside it: thin wooden panels between - muffled, and boxy
    /// from the small hard space the listener is shut in.
    /// </summary>
    public static AcousticLocation InsideCupboard { get; } = BuildHeard("Inside a cupboard",
        new AcousticRoom(0.8f, 1.0f, 0.6f, new AcousticSurfaces(AcousticMaterial.WoodPanel, AcousticMaterial.WoodPanel,
            AcousticMaterial.WoodPanel, AcousticMaterial.WoodPanel, AcousticMaterial.WoodPanel, Furnishings)),
        // Thin wooden panels: cut from 700 Hz at 12 dB/octave, 10 dB down, and the panels' boxy lift
        // (Q 2, +4 dB round 220 Hz).
        new AcousticBarrier(700f, AcousticBarrierSlope.DecibelsPerOctave12, 10f, 220f, 2f, 4f),
        p =>
        {
            // The contents (coats, boxes) keep a wooden box from ringing; a short tail.
            p.DecayTimes = new AcousticBands(0.25f, 0.18f, 0.12f);
            // Hard panels close round the head: boxy, but not two dozen full-level reflections adding up
            // almost in phase - a quarter of the box model's level (measured: they add about 4.2 dB to a
            // broadband sound 2.5 m away in a scene).
            p.EarlyReflectionLevel = 0.25f;
            p.WetLevel = 0.6f; // a short, boxy wash, below the box model's full level
        });

    // ---- Heard from inside: a body or a fluid -----------------------------------------------------

    /// <summary>
    /// In the womb, the sound outside the mother: an ARTISTIC APPROXIMATION, not a physiological
    /// model - the outside world as a warm, low murmur through tissue and fluid (voices recognisable
    /// by their rhythm and pitch, not their words), in a tiny fluid-filled space. The library adds NO
    /// sound of its own (no heartbeat, no breathing): bring those as sounds if you want them.
    /// </summary>
    public static AcousticLocation InWomb { get; } = BuildHeard("In the womb",
        new AcousticRoom(0.25f, 0.25f, 0.3f, AcousticSurfaces.All(SoftTissue)),
        // Tissue and fluid pass the lows almost untouched and take the highs steadily: cut from 400 Hz at
        // 12 dB/octave, only 6 dB down overall (the lows are hardly reduced), and a broad warm lift round
        // 110 Hz.
        new AcousticBarrier(400f, AcousticBarrierSlope.DecibelsPerOctave12, 6f, 110f, 0.8f, 3f),
        p =>
        {
            // Set by intent: a short, dense, dark wash, as under water; the fluid's speed of sound.
            p.DecayTimes = new AcousticBands(0.3f, 0.18f, 0.08f);
            p.WetLevel = 0.25f;
            p.Diffusion = 1f;
            p.Density = 1f;
            p.SpeedOfSound = 1500f;
            // Soft tissue in fluid reflects little, and a space this small makes the box model's
            // reflections add up almost in phase: a tenth of their level (measured: they add about 2.9 dB
            // to a broadband sound 2.5 m away in a scene).
            p.EarlyReflectionLevel = 0.1f;
        });

    /// <summary>
    /// Inside an egg, the sound outside it: an ARTISTIC APPROXIMATION (there is no listener in an egg
    /// to measure) - a thin hard shell and the fluid inside: muffled, with the hollow ring of a small
    /// hard shell.
    /// </summary>
    public static AcousticLocation InsideEgg { get; } = BuildHeard("Inside an egg",
        new AcousticRoom(0.1f, 0.12f, 0.1f, AcousticSurfaces.All(Eggshell)),
        // A thin shell and its membrane: cut from 900 Hz at 12 dB/octave, 10 dB down, and the shell's
        // hollow ring - a narrower lift (Q 3, +5 dB) round 500 Hz.
        new AcousticBarrier(900f, AcousticBarrierSlope.DecibelsPerOctave12, 10f, 500f, 3f, 5f),
        p =>
        {
            // Set by intent: a very short, bright-edged ring; the fluid's speed of sound.
            p.DecayTimes = new AcousticBands(0.12f, 0.1f, 0.06f);
            p.WetLevel = 0.3f;
            p.SpeedOfSound = 1500f;
            // A shell a few centimetres across: its reflections arrive all but at once and add up in
            // phase; at 0.06 of the box model's level they give the hollow colour without swamping the
            // sound (measured: they add about 3.1 dB to a broadband sound 2.5 m away in a scene).
            p.EarlyReflectionLevel = 0.06f;
        });

    /// <summary>
    /// Head under water, the sound ABOVE the surface (people on the side of a pool, the world above a
    /// bath): an ARTISTIC APPROXIMATION - the surface reflects most of the sound away, and what comes
    /// through is faint and dull, in the same muffled underwater wash as <see cref="Underwater"/>. For a
    /// source that is in the water too, use <see cref="Underwater"/>.
    /// </summary>
    public static AcousticLocation HeadUnderWater { get; } = BuildHeard("Head under water",
        Underwater.Room!,
        // The surface: a large drop (16 dB) and a steep dulling (600 Hz, 18 dB/octave) - the barrier does
        // the muffling here, so the direct sound is not also filtered by Underwater's dry bands.
        new AcousticBarrier(600f, AcousticBarrierSlope.DecibelsPerOctave18, 16f),
        p =>
        {
            // Underwater's own settings (see above), less its direct-sound filter.
            p.DecayTimes = Underwater.DecayTimes;
            p.WetLevel = Underwater.WetLevel;
            p.Diffusion = Underwater.Diffusion;
            p.Density = Underwater.Density;
            p.Modulation = Underwater.Modulation;
            p.EarlyReflectionLevel = Underwater.EarlyReflectionLevel;
            p.SpeedOfSound = Underwater.SpeedOfSound;
            p.Resonances.Clear();
        });

    /// <summary>Every built-in location, None first, in a fixed order (the registry lists them in this order).</summary>
    public static IReadOnlyList<AcousticLocation> All { get; } =
    [
        None,
        OpenField, Forest, Canyon,
        Closet, SmallRoom, MediumRoom, LargeRoom, LivingRoom, TiledBathroom, Hallway, Stairwell, RecordingBooth,
        SmallHall, LargeHall, ConcertHall, Auditorium, Church, Cathedral,
        SmallCave, LargeCave, Tunnel, SewerPipe, ParkingGarage, CarInterior,
        Arena, Stadium,
        Underwater,
        NextRoomThroughWall, ThroughClosedDoor, BehindWindow, NeighboursThroughCeiling, OutsideClub,
        InsideClosedCar, AircraftCabin, InsideShipHull, InsideHelmet,
        UnderBlankets, InsideTent, UnderPillow, InsideCupboard,
        InWomb, InsideEgg, HeadUnderWater,
    ];

    /// <summary>
    /// The built-in locations where the sound is made OUTSIDE and heard from INSIDE something (each has
    /// an <see cref="AcousticLocation.Barrier"/>), in the order of <see cref="All"/>, where they come last.
    /// </summary>
    public static IReadOnlyList<AcousticLocation> HeardFromInside { get; } =
    [
        NextRoomThroughWall, ThroughClosedDoor, BehindWindow, NeighboursThroughCeiling, OutsideClub,
        InsideClosedCar, AircraftCabin, InsideShipHull, InsideHelmet,
        UnderBlankets, InsideTent, UnderPillow, InsideCupboard,
        InWomb, InsideEgg, HeadUnderWater,
    ];

    private static AcousticLocation Build(string name, AcousticRoom room, Action<AcousticLocationParameters>? adjust)
    {
        var parameters = AcousticLocation.ParametersFromRoom(room);
        adjust?.Invoke(parameters);
        return AcousticLocation.Create(name, parameters, room);
    }

    // A heard-from-inside location: the listener's space, physically, then its barrier.
    private static AcousticLocation BuildHeard(string name, AcousticRoom room, AcousticBarrier barrier, Action<AcousticLocationParameters>? adjust)
    {
        var parameters = AcousticLocation.ParametersFromRoom(room);
        adjust?.Invoke(parameters);
        parameters.Barrier = barrier;
        return AcousticLocation.Create(name, parameters, room);
    }
}
