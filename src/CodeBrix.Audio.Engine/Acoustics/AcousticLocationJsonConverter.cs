using System.Numerics;
using System.Text.Json;
using System.Text.Json.Serialization;
using CodeBrix.Audio.Engine.Utils;

namespace CodeBrix.Audio.Engine.Acoustics;

/// <summary>
/// How an <see cref="AcousticLocation"/> is saved in a composition project (for example as
/// <c>AlgorithmicReverbModifier.Location</c>): BY NAME - a JSON string - when it is the location
/// registered under its name in <see cref="AcousticLocationRegistry"/> (every built-in, and any location
/// the application registered); otherwise BY VALUE - a JSON object of its direct acoustic values.
/// </summary>
/// <remarks>
/// <para>
/// Loading a name asks the registry, so a project naming a custom location loads it once the
/// application has registered it again; an unknown name fails that one property (the project loader
/// logs a warning and leaves the effect without a location). Loading an object recreates the location
/// from its values; unknown members are ignored and missing ones take their defaults, so later
/// additions stay readable both ways.
/// </para>
/// <para>
/// An impulse response is never written into a project (it can be megabytes). A convolution or hybrid
/// location saved by value records the response's file path, if it had one, for reference; on loading,
/// the registry is asked for a location of that name, and when it has none the location loads with its
/// parametric values only (a hybrid's tail, without the response) and a warning is logged. Register
/// convolution locations to have them load exactly.
/// </para>
/// </remarks>
internal sealed class AcousticLocationJsonConverter : JsonConverter<AcousticLocation>
{
    public override AcousticLocation? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.Null)
        {
            return null;
        }

        if (reader.TokenType == JsonTokenType.String)
        {
            var name = reader.GetString();
            if (string.IsNullOrWhiteSpace(name))
            {
                return null;
            }

            if (AcousticLocationRegistry.TryGet(name, out var registered))
            {
                return registered;
            }

            throw new JsonException($"No acoustic location named '{name}' is registered. Register it before loading the project.");
        }

        if (reader.TokenType != JsonTokenType.StartObject)
        {
            throw new JsonException("An acoustic location is saved as a registered name or as an object of values.");
        }

        using var document = JsonDocument.ParseValue(ref reader);
        return FromObject(document.RootElement);
    }

    public override void Write(Utf8JsonWriter writer, AcousticLocation value, JsonSerializerOptions options)
    {
        if (AcousticLocationRegistry.TryGet(value.Name, out var registered) && ReferenceEquals(registered, value))
        {
            writer.WriteStringValue(value.Name);
            return;
        }

        var p = value.ToParameters();
        writer.WriteStartObject();
        writer.WriteString("name", value.Name);
        writer.WriteNumber("preDelaySeconds", p.PreDelaySeconds);
        WriteBands(writer, "decayTimes", p.DecayTimes);
        writer.WriteNumber("lowCrossoverHz", p.LowCrossoverHz);
        writer.WriteNumber("highCrossoverHz", p.HighCrossoverHz);
        writer.WriteNumber("roomWidth", p.RoomWidth);
        writer.WriteNumber("roomHeight", p.RoomHeight);
        writer.WriteNumber("roomDepth", p.RoomDepth);
        if (p.Surfaces is { } surfaces)
        {
            writer.WriteStartObject("surfaces");
            WriteMaterial(writer, "floor", surfaces.Floor);
            WriteMaterial(writer, "ceiling", surfaces.Ceiling);
            WriteMaterial(writer, "left", surfaces.Left);
            WriteMaterial(writer, "right", surfaces.Right);
            WriteMaterial(writer, "front", surfaces.Front);
            WriteMaterial(writer, "back", surfaces.Back);
            writer.WriteEndObject();
        }

        WriteBands(writer, "earlyReflectionBands", p.EarlyReflectionBands);
        writer.WriteNumber("earlyReflectionLevel", p.EarlyReflectionLevel);
        if (p.SourcePosition is { } source)
        {
            WriteVector(writer, "sourcePosition", source);
        }

        if (p.ListenerPosition is { } listener)
        {
            WriteVector(writer, "listenerPosition", listener);
        }

        writer.WriteNumber("diffusion", p.Diffusion);
        writer.WriteNumber("density", p.Density);
        writer.WriteNumber("modulation", p.Modulation);
        writer.WriteStartArray("echoes");
        foreach (var echo in p.Echoes)
        {
            writer.WriteStartObject();
            writer.WriteNumber("delaySeconds", echo.DelaySeconds);
            writer.WriteNumber("level", echo.Level);
            writer.WriteNumber("damping", echo.Damping);
            writer.WriteNumber("feedback", echo.Feedback);
            writer.WriteEndObject();
        }

        writer.WriteEndArray();
        writer.WriteStartArray("resonances");
        foreach (var resonance in p.Resonances)
        {
            writer.WriteStartObject();
            writer.WriteNumber("frequencyHz", resonance.FrequencyHz);
            writer.WriteNumber("q", resonance.Q);
            writer.WriteNumber("gain", resonance.Gain);
            writer.WriteEndObject();
        }

        writer.WriteEndArray();
        writer.WriteNumber("wetLevel", p.WetLevel);
        writer.WriteNumber("width", p.Width);
        WriteBands(writer, "dryBands", p.DryBands);
        if (p.Barrier is { } barrier)
        {
            // Written only when there is one: a location without a barrier saves exactly as before.
            writer.WriteStartObject("barrier");
            writer.WriteNumber("cutoffHz", barrier.CutoffHz);
            writer.WriteNumber("slopeDecibelsPerOctave", barrier.SlopeDecibelsPerOctave);
            writer.WriteNumber("levelDropDecibels", barrier.LevelDropDecibels);
            writer.WriteNumber("panelResonanceHz", barrier.PanelResonanceHz);
            writer.WriteNumber("panelResonanceQ", barrier.PanelResonanceQ);
            writer.WriteNumber("panelResonanceGainDecibels", barrier.PanelResonanceGainDecibels);
            writer.WriteEndObject();
        }

        writer.WriteNumber("speedOfSound", p.SpeedOfSound);
        if (p.HybridTransitionSeconds is { } transition)
        {
            writer.WriteNumber("hybridTransitionSeconds", transition);
        }

        writer.WriteNumber("hybridOverlapSeconds", p.HybridOverlapSeconds);
        writer.WriteBoolean("hybridDecayFromResponse", p.HybridDecayFromResponse);
        if (p.ImpulseResponse is { } ir)
        {
            writer.WriteString("impulseResponsePath", ir.SourcePath ?? string.Empty);
        }

        writer.WriteEndObject();
    }

    private static AcousticLocation FromObject(JsonElement e)
    {
        var name = e.TryGetProperty("name", out var n) && n.ValueKind == JsonValueKind.String ? n.GetString()! : "Saved location";

        var p = new AcousticLocationParameters();
        p.PreDelaySeconds = Float(e, "preDelaySeconds", p.PreDelaySeconds);
        p.DecayTimes = Bands(e, "decayTimes", p.DecayTimes);
        p.LowCrossoverHz = Float(e, "lowCrossoverHz", p.LowCrossoverHz);
        p.HighCrossoverHz = Float(e, "highCrossoverHz", p.HighCrossoverHz);
        p.RoomWidth = Float(e, "roomWidth", p.RoomWidth);
        p.RoomHeight = Float(e, "roomHeight", p.RoomHeight);
        p.RoomDepth = Float(e, "roomDepth", p.RoomDepth);
        if (e.TryGetProperty("surfaces", out var s) && s.ValueKind == JsonValueKind.Object)
        {
            p.Surfaces = new AcousticSurfaces(
                Material(s, "floor"), Material(s, "ceiling"), Material(s, "left"),
                Material(s, "right"), Material(s, "front"), Material(s, "back"));
        }

        p.EarlyReflectionBands = Bands(e, "earlyReflectionBands", p.EarlyReflectionBands);
        p.EarlyReflectionLevel = Float(e, "earlyReflectionLevel", p.EarlyReflectionLevel);
        p.SourcePosition = Vector(e, "sourcePosition");
        p.ListenerPosition = Vector(e, "listenerPosition");
        p.Diffusion = Float(e, "diffusion", p.Diffusion);
        p.Density = Float(e, "density", p.Density);
        p.Modulation = Float(e, "modulation", p.Modulation);
        if (e.TryGetProperty("echoes", out var echoes) && echoes.ValueKind == JsonValueKind.Array)
        {
            foreach (var echo in echoes.EnumerateArray())
            {
                p.Echoes.Add(new AcousticEcho(Float(echo, "delaySeconds", 0.1f), Float(echo, "level", 0f),
                    Float(echo, "damping", 0.3f), Float(echo, "feedback", 0f)));
            }
        }

        if (e.TryGetProperty("resonances", out var resonances) && resonances.ValueKind == JsonValueKind.Array)
        {
            foreach (var resonance in resonances.EnumerateArray())
            {
                p.Resonances.Add(new AcousticResonance(Float(resonance, "frequencyHz", 100f), Float(resonance, "q", 5f),
                    Float(resonance, "gain", 0f)));
            }
        }

        p.WetLevel = Float(e, "wetLevel", p.WetLevel);
        p.Width = Float(e, "width", p.Width);
        p.DryBands = Bands(e, "dryBands", p.DryBands);
        if (e.TryGetProperty("barrier", out var b) && b.ValueKind == JsonValueKind.Object)
        {
            // An unknown slope fails validation below (as an out-of-range value), never silently.
            var slope = Float(b, "slopeDecibelsPerOctave", 12f) / 6f;
            p.Barrier = new AcousticBarrier(
                Float(b, "cutoffHz", 1000f),
                slope == MathF.Round(slope) ? (AcousticBarrierSlope)(int)slope : (AcousticBarrierSlope)0,
                Float(b, "levelDropDecibels", 0f),
                Float(b, "panelResonanceHz", 0f),
                Float(b, "panelResonanceQ", 1f),
                Float(b, "panelResonanceGainDecibels", 0f));
        }

        p.SpeedOfSound = Float(e, "speedOfSound", p.SpeedOfSound);
        if (e.TryGetProperty("hybridTransitionSeconds", out var t) && t.ValueKind == JsonValueKind.Number)
        {
            p.HybridTransitionSeconds = t.GetSingle();
        }

        p.HybridOverlapSeconds = Float(e, "hybridOverlapSeconds", p.HybridOverlapSeconds);
        if (e.TryGetProperty("hybridDecayFromResponse", out var fromResponse) && fromResponse.ValueKind is JsonValueKind.True or JsonValueKind.False)
        {
            p.HybridDecayFromResponse = fromResponse.GetBoolean();
        }

        if (e.TryGetProperty("impulseResponsePath", out _))
        {
            if (AcousticLocationRegistry.TryGet(name, out var registered) && registered.ImpulseResponse != null)
            {
                return registered;
            }

            Log.Warning($"The saved acoustic location '{name}' used an impulse response, which a project does not hold, and no " +
                "location of that name is registered; it loads with its parametric values only.");
            p.HybridTransitionSeconds = null;
        }

        try
        {
            return AcousticLocation.Create(name, p);
        }
        catch (ArgumentException error)
        {
            throw new JsonException($"The saved acoustic location '{name}' has a value out of range: {error.Message}", error);
        }
    }

    private static float Float(JsonElement e, string name, float fallback) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetSingle() : fallback;

    private static AcousticBands Bands(JsonElement e, string name, AcousticBands fallback)
    {
        if (!e.TryGetProperty(name, out var b) || b.ValueKind != JsonValueKind.Object)
        {
            return fallback;
        }

        return new AcousticBands(Float(b, "low", fallback.Low), Float(b, "mid", fallback.Mid), Float(b, "high", fallback.High));
    }

    private static Vector3? Vector(JsonElement e, string name)
    {
        if (!e.TryGetProperty(name, out var v) || v.ValueKind != JsonValueKind.Array || v.GetArrayLength() != 3)
        {
            return null;
        }

        return new Vector3(v[0].GetSingle(), v[1].GetSingle(), v[2].GetSingle());
    }

    private static AcousticMaterial Material(JsonElement surfaces, string name)
    {
        if (!surfaces.TryGetProperty(name, out var m) || m.ValueKind != JsonValueKind.Object)
        {
            return AcousticMaterial.Concrete;
        }

        var materialName = m.TryGetProperty("name", out var n) && n.ValueKind == JsonValueKind.String ? n.GetString()! : "Saved material";
        var absorption = Bands(m, "absorption", AcousticMaterial.Concrete.Absorption);
        var scattering = Float(m, "scattering", 0.1f);
        foreach (var builtIn in AcousticMaterial.BuiltIn)
        {
            if (builtIn.Name == materialName && builtIn.Absorption == absorption && builtIn.Scattering == scattering)
            {
                return builtIn;
            }
        }

        return new AcousticMaterial(materialName, absorption, scattering);
    }

    private static void WriteBands(Utf8JsonWriter writer, string name, AcousticBands bands)
    {
        writer.WriteStartObject(name);
        writer.WriteNumber("low", bands.Low);
        writer.WriteNumber("mid", bands.Mid);
        writer.WriteNumber("high", bands.High);
        writer.WriteEndObject();
    }

    private static void WriteVector(Utf8JsonWriter writer, string name, Vector3 v)
    {
        writer.WriteStartArray(name);
        writer.WriteNumberValue(v.X);
        writer.WriteNumberValue(v.Y);
        writer.WriteNumberValue(v.Z);
        writer.WriteEndArray();
    }

    private static void WriteMaterial(Utf8JsonWriter writer, string name, AcousticMaterial material)
    {
        writer.WriteStartObject(name);
        writer.WriteString("name", material.Name);
        WriteBands(writer, "absorption", material.Absorption);
        writer.WriteNumber("scattering", material.Scattering);
        writer.WriteEndObject();
    }
}
