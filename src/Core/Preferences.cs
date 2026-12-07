using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace KindleController.Core;

public enum VibrationMode { Grips, Triggers }

public sealed record Preferences
{
    public VibrationMode VibrationMode { get; init; }
    public int VibrationPercent { get; init; } = 15;
    public int VibrationMilliseconds { get; init; } = 60;
    public int MouseSpeed { get; init; } = 900;
    public int LeftDeadZone { get; init; } = 20;
    public int ScrollSpeed { get; init; } = 4;
    public int RightDeadZone { get; init; } = 25;
    public int TriggerThreshold { get; init; } = 160;
    public bool Enabled { get; init; } = true;
    public Guid? ActivePreset { get; init; } = MappingPreset.Defaults[0].Id;
    public ImmutableArray<MappingPreset> Presets { get; init; } = MappingPreset.Defaults;

    [JsonIgnore] public MappingPreset? CurrentPreset =>
        ActivePreset.HasValue ? Presets.First(preset => preset.Id == ActivePreset) : null;

    [JsonIgnore] public int TriggerRelease => TriggerThreshold * 5 / 8;

    [JsonIgnore] public bool IsValid =>
        Enum.IsDefined(VibrationMode) && VibrationPercent is >= 0 and <= 100 &&
        VibrationMilliseconds is >= 10 and <= 250 &&
        MouseSpeed is >= 100 and <= 2500 && LeftDeadZone is >= 5 and <= 60 &&
        ScrollSpeed is >= 1 and <= 20 && RightDeadZone is >= 5 and <= 60 &&
        TriggerThreshold is >= 32 and <= 250 && !Presets.IsDefault &&
        Presets.All(preset => preset is { IsValid: true }) &&
        Presets.Select(preset => preset.Id).Distinct().Count() == Presets.Length &&
        (!ActivePreset.HasValue || Presets.Any(preset => preset.Id == ActivePreset));
}

public sealed class PreferencesFile(string path)
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    public Preferences Load()
    {
        try
        {
            using var stream = File.OpenRead(path);
            if (JsonNode.Parse(stream) is not JsonObject config)
                throw new JsonException("Invalid settings.");
            if (!config.ContainsKey("Presets") || config["Presets"] is JsonObject)
                MigratePresets(config);
            // Older files' window associations are ignored as unknown properties.
            var preferences = config.Deserialize<Preferences>(JsonOptions);
            return preferences is { IsValid: true } ? preferences : throw new JsonException("Invalid settings.");
        }
        catch (FileNotFoundException)
        {
            return new();
        }
        catch (DirectoryNotFoundException)
        {
            return new();
        }
    }

    private static void MigratePresets(JsonObject config)
    {
        int active = 1;
        if (config.ContainsKey("ActivePreset") &&
            (config["ActivePreset"] is not JsonValue selected || !selected.TryGetValue(out active) ||
             active < 1 || active > MappingPreset.Defaults.Length))
            throw new JsonException("Invalid legacy preset selection.");

        var presets = MappingPreset.Defaults;
        if (config["Presets"] is JsonObject legacy)
        {
            string[] keys = ["Kindle", "Lightroom", "Custom"];
            for (int index = 0; index < keys.Length; index++)
            {
                var bindings = (legacy[keys[index]] as JsonObject)?["Bindings"]
                    ?.Deserialize<ImmutableDictionary<Buttons, Binding>>(JsonOptions)
                    ?? throw new JsonException("Invalid legacy preset bindings.");
                presets = presets.SetItem(index, presets[index] with { Bindings = bindings });
            }
        }
        config["Presets"] = JsonSerializer.SerializeToNode(presets, JsonOptions);
        config["ActivePreset"] = presets[active - 1].Id;
    }

    public void Save(Preferences preferences)
    {
        ArgumentOutOfRangeException.ThrowIfEqual(preferences.IsValid, false);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temporary = path + ".tmp";
        using (var stream = File.Create(temporary))
        {
            JsonSerializer.Serialize(stream, preferences, JsonOptions);
            stream.Flush(flushToDisk: true);
        }
        File.Move(temporary, path, overwrite: true);
    }
}
