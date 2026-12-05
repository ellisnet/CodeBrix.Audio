namespace CodeBrix.Audio.Engine.Components;

/// <summary>
/// A loudspeaker layout: the speakers of a multichannel output, in CHANNEL ORDER, each with its direction
/// from the listening position. Immutable. The standard layouts are provided; any other is made with the
/// constructor.
/// </summary>
/// <remarks>
/// <para>
/// CHANNEL ORDER of the standard layouts is the WAVE / WAVEFORMATEXTENSIBLE speaker-mask order (front
/// left, front right, front centre, LFE, back left, back right, side left, side right, top front left,
/// top front right, top back left, top back right) - the order multichannel WAV files and most sound
/// devices use.
/// </para>
/// <para>
/// ANGLES (azimuth CLOCKWISE from the front, +90 = right; see <see cref="SpeakerDirection"/>). The bed
/// angles are the long-published ITU-R BS.775 / BS.2051 nominal positions, written in this library's
/// clockwise convention; the height angles are typical published installation positions:
/// </para>
/// <list type="table">
/// <listheader><term>Layout</term><description>Speakers (azimuth, elevation)</description></listheader>
/// <item><term><see cref="Mono"/></term><description>C (0)</description></item>
/// <item><term><see cref="Stereo"/></term><description>L (-30), R (+30)</description></item>
/// <item><term><see cref="Quad"/></term><description>FL (-45), FR (+45), BL (-135), BR (+135)</description></item>
/// <item><term><see cref="Surround51"/></term><description>L (-30), R (+30), C (0), LFE, Ls (-110), Rs (+110)</description></item>
/// <item><term><see cref="Surround71"/></term><description>L (-30), R (+30), C (0), LFE, Lb (-150), Rb (+150), Ls (-90), Rs (+90)</description></item>
/// <item><term><see cref="Surround512"/></term><description>5.1, then Ltm (-90, +45), Rtm (+90, +45)</description></item>
/// <item><term><see cref="Surround514"/></term><description>5.1, then Ltf (-45, +45), Rtf (+45, +45), Ltb (-135, +45), Rtb (+135, +45)</description></item>
/// <item><term><see cref="Surround714"/></term><description>7.1, then Ltf (-45, +45), Rtf (+45, +45), Ltb (-135, +45), Rtb (+135, +45)</description></item>
/// </list>
/// </remarks>
public sealed class SpeakerLayout
{
    private readonly SpeakerDirection[] _speakers;

    /// <summary>Creates a layout.</summary>
    /// <param name="name">A name for logs and user interfaces.</param>
    /// <param name="speakers">The speakers, in channel order (1 to 32).</param>
    /// <exception cref="ArgumentNullException"><paramref name="speakers"/> is null.</exception>
    /// <exception cref="ArgumentException">There are no speakers or more than 32.</exception>
    public SpeakerLayout(string name, params SpeakerDirection[] speakers)
    {
        ArgumentNullException.ThrowIfNull(speakers);
        if (speakers.Length is < 1 or > 32)
        {
            throw new ArgumentException("A layout has 1 to 32 speakers.", nameof(speakers));
        }

        Name = name ?? string.Empty;
        _speakers = (SpeakerDirection[])speakers.Clone();
        var lfe = 0;
        var height = false;
        foreach (var speaker in _speakers)
        {
            if (speaker.IsLfe)
            {
                lfe++;
            }
            else if (MathF.Abs(speaker.ElevationDegrees) > 1f)
            {
                height = true;
            }
        }

        LfeCount = lfe;
        HasHeight = height;
    }

    /// <summary>Gets the layout's name.</summary>
    public string Name { get; }

    /// <summary>Gets the speakers, in channel order.</summary>
    public IReadOnlyList<SpeakerDirection> Speakers => _speakers;

    /// <summary>Gets the number of channels (speakers, LFE included).</summary>
    public int ChannelCount => _speakers.Length;

    /// <summary>Gets how many of the channels are LFE channels.</summary>
    public int LfeCount { get; }

    /// <summary>Gets whether any (non-LFE) speaker is above or below the horizontal plane (more than 1 degree).</summary>
    public bool HasHeight { get; }

    /// <summary>One speaker straight ahead.</summary>
    public static SpeakerLayout Mono { get; } = new("Mono", new SpeakerDirection("C", 0f));

    /// <summary>Two speakers at -30 and +30 degrees.</summary>
    public static SpeakerLayout Stereo { get; } = new("Stereo", new SpeakerDirection("L", -30f), new SpeakerDirection("R", 30f));

    /// <summary>Four speakers at -45, +45, -135 and +135 degrees (FL, FR, BL, BR).</summary>
    public static SpeakerLayout Quad { get; } = new("Quad",
        new SpeakerDirection("FL", -45f), new SpeakerDirection("FR", 45f),
        new SpeakerDirection("BL", -135f), new SpeakerDirection("BR", 135f));

    /// <summary>5.1: L, R, C, LFE, Ls, Rs (surrounds at -110 and +110 degrees).</summary>
    public static SpeakerLayout Surround51 { get; } = new("5.1", Bed51());

    /// <summary>7.1: L, R, C, LFE, Lb, Rb (backs at -150 and +150), Ls, Rs (sides at -90 and +90).</summary>
    public static SpeakerLayout Surround71 { get; } = new("7.1", Bed71());

    /// <summary>5.1.2: 5.1 and two top-middle speakers at -90 and +90 degrees, 45 degrees up.</summary>
    public static SpeakerLayout Surround512 { get; } = new("5.1.2",
        [.. Bed51(), new SpeakerDirection("Ltm", -90f, 45f), new SpeakerDirection("Rtm", 90f, 45f)]);

    /// <summary>5.1.4: 5.1 and four top speakers at -45, +45, -135 and +135 degrees, 45 degrees up.</summary>
    public static SpeakerLayout Surround514 { get; } = new("5.1.4", [.. Bed51(), .. Tops()]);

    /// <summary>7.1.4: 7.1 and four top speakers at -45, +45, -135 and +135 degrees, 45 degrees up.</summary>
    public static SpeakerLayout Surround714 { get; } = new("7.1.4", [.. Bed71(), .. Tops()]);

    /// <summary>
    /// The standard layout for a channel count: 1 mono, 2 stereo, 4 quad, 6 5.1, 8 7.1, 10 5.1.4,
    /// 12 7.1.4; null for any other count. (5.1.2 also has 8 channels; ask for it by name.)
    /// </summary>
    /// <param name="channels">The channel count.</param>
    /// <returns>The layout, or null.</returns>
    public static SpeakerLayout? ForChannelCount(int channels) => channels switch
    {
        1 => Mono,
        2 => Stereo,
        4 => Quad,
        6 => Surround51,
        8 => Surround71,
        10 => Surround514,
        12 => Surround714,
        _ => null,
    };

    /// <inheritdoc />
    public override string ToString() => $"{Name} ({ChannelCount} channels)";

    private static SpeakerDirection[] Bed51() =>
    [
        new("L", -30f), new("R", 30f), new("C", 0f), SpeakerDirection.Lfe(), new("Ls", -110f), new("Rs", 110f),
    ];

    private static SpeakerDirection[] Bed71() =>
    [
        new("L", -30f), new("R", 30f), new("C", 0f), SpeakerDirection.Lfe(),
        new("Lb", -150f), new("Rb", 150f), new("Ls", -90f), new("Rs", 90f),
    ];

    private static SpeakerDirection[] Tops() =>
    [
        new("Ltf", -45f, 45f), new("Rtf", 45f, 45f), new("Ltb", -135f, 45f), new("Rtb", 135f, 45f),
    ];
}
