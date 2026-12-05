namespace CodeBrix.Audio.Engine.Acoustics;

/// <summary>
/// The process-wide map from name to <see cref="AcousticLocation"/>: every built-in location
/// (<see cref="AcousticLocations"/>) is listed from the start, and an application registers its own
/// named locations here so that they can be chosen by name (and saved in projects by name).
/// </summary>
/// <remarks>
/// <para>
/// THE RULES. Names are unique and matched case-insensitively. BUILT-IN NAMES ARE PROTECTED:
/// registering anything under one throws, and a built-in cannot be unregistered - derive a modified copy
/// under a new name instead (<c>AcousticLocations.Cathedral.WithDecayScale(..., "Dark cathedral")</c>).
/// Registering the SAME location instance again is a no-op, so registration code may run more than
/// once; a DIFFERENT location under a taken name is an error. A location is registered under its own
/// <see cref="AcousticLocation.Name"/>.
/// </para>
/// <para>
/// Every member is safe to call from several threads at once.
/// </para>
/// </remarks>
public static class AcousticLocationRegistry
{
    private static readonly object Gate = new();
    private static readonly Dictionary<string, AcousticLocation> Locations = new(StringComparer.OrdinalIgnoreCase);
    private static readonly List<AcousticLocation> Order = new();
    private static readonly HashSet<string> BuiltIns = new(StringComparer.OrdinalIgnoreCase);

    static AcousticLocationRegistry()
    {
        foreach (var location in AcousticLocations.All)
        {
            Locations.Add(location.Name, location);
            Order.Add(location);
            BuiltIns.Add(location.Name);
        }
    }

    /// <summary>Registers a location under its own name.</summary>
    /// <param name="location">The location.</param>
    /// <exception cref="ArgumentNullException"><paramref name="location"/> is null.</exception>
    /// <exception cref="InvalidOperationException">
    /// The name is a built-in location's (protected), or a DIFFERENT location is already registered under
    /// it. Registering the same instance again is a no-op and does not throw.
    /// </exception>
    public static void Register(AcousticLocation location)
    {
        ArgumentNullException.ThrowIfNull(location);
        var name = location.Name;

        lock (Gate)
        {
            if (Locations.TryGetValue(name, out var existing))
            {
                if (ReferenceEquals(existing, location))
                {
                    return;
                }

                if (BuiltIns.Contains(name))
                {
                    throw new InvalidOperationException(
                        $"'{name}' is a built-in acoustic location, and built-in names are protected. Give your location a " +
                        $"name of its own (for example with WithName), such as '{name} (custom)'.");
                }

                throw new InvalidOperationException(
                    $"A different acoustic location is already registered under the name '{name}'. Location names are " +
                    "unique and matched case-insensitively; registering the same location again is a no-op.");
            }

            Locations.Add(name, location);
            Order.Add(location);
        }
    }

    /// <summary>Removes a location the application registered.</summary>
    /// <param name="name">Its name, matched case-insensitively.</param>
    /// <returns>False when no such location was registered.</returns>
    /// <exception cref="ArgumentException"><paramref name="name"/> is null or blank.</exception>
    /// <exception cref="InvalidOperationException">The name is a built-in location's.</exception>
    public static bool Unregister(string name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            throw new ArgumentException("A location name is required.", nameof(name));
        }

        lock (Gate)
        {
            if (BuiltIns.Contains(name))
            {
                throw new InvalidOperationException($"'{name}' is a built-in acoustic location; built-ins cannot be removed.");
            }

            if (!Locations.Remove(name, out var removed))
            {
                return false;
            }

            Order.Remove(removed);
            return true;
        }
    }

    /// <summary>Looks a location up by name, matched case-insensitively.</summary>
    /// <param name="name">The name.</param>
    /// <param name="location">The location, when found.</param>
    /// <returns>Whether it was found.</returns>
    public static bool TryGet(string name, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out AcousticLocation? location)
    {
        location = null;
        if (string.IsNullOrWhiteSpace(name))
        {
            return false;
        }

        lock (Gate)
        {
            return Locations.TryGetValue(name, out location);
        }
    }

    /// <summary>Gets a location by name, matched case-insensitively.</summary>
    /// <param name="name">The name.</param>
    /// <returns>The location.</returns>
    /// <exception cref="ArgumentException"><paramref name="name"/> is null or blank.</exception>
    /// <exception cref="InvalidOperationException">No location has that name; the message lists those that do.</exception>
    public static AcousticLocation Get(string name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            throw new ArgumentException("A location name is required.", nameof(name));
        }

        lock (Gate)
        {
            if (Locations.TryGetValue(name, out var location))
            {
                return location;
            }

            throw new InvalidOperationException(
                $"No acoustic location named '{name}' is registered. Registered locations: {string.Join(", ", Order.Select(l => l.Name))}.");
        }
    }

    /// <summary>Whether a location is registered under a name, matched case-insensitively.</summary>
    /// <param name="name">The name.</param>
    /// <returns>True when that name resolves.</returns>
    public static bool IsRegistered(string name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return false;
        }

        lock (Gate)
        {
            return Locations.ContainsKey(name);
        }
    }

    /// <summary>Whether a name is a built-in location's (and so protected), matched case-insensitively.</summary>
    /// <param name="name">The name.</param>
    /// <returns>True for a built-in name.</returns>
    public static bool IsBuiltIn(string name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return false;
        }

        lock (Gate)
        {
            return BuiltIns.Contains(name);
        }
    }

    /// <summary>Every registered name: the built-ins first (in <see cref="AcousticLocations.All"/>'s order), then the application's in registration order.</summary>
    public static IReadOnlyList<string> Names
    {
        get
        {
            lock (Gate)
            {
                return Order.Select(l => l.Name).ToArray();
            }
        }
    }

    /// <summary>Every registered location, in the order of <see cref="Names"/>.</summary>
    public static IReadOnlyList<AcousticLocation> Registered
    {
        get
        {
            lock (Gate)
            {
                return Order.ToArray();
            }
        }
    }
}
