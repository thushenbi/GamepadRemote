using System.Text.Json;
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
    public int ActivePreset { get; init; } = 1;
    public PresetSet Presets { get; init; } = PresetSet.Defaults;

    [JsonIgnore] public MappingPreset CurrentPreset => Presets.Get(ActivePreset);

    [JsonIgnore] public int TriggerRelease => TriggerThreshold * 5 / 8;

    [JsonIgnore] public bool IsValid =>
        Enum.IsDefined(VibrationMode) && VibrationPercent is >= 0 and <= 100 &&
        VibrationMilliseconds is >= 10 and <= 250 &&
        MouseSpeed is >= 100 and <= 2500 && LeftDeadZone is >= 5 and <= 60 &&
        ScrollSpeed is >= 1 and <= 20 && RightDeadZone is >= 5 and <= 60 &&
        TriggerThreshold is >= 32 and <= 250 && ActivePreset is >= 1 and <= 3 &&
        Presets is { IsValid: true };
}

public sealed class PreferencesFile(string path)
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    public Preferences Load()
    {
        try
        {
            using var stream = File.OpenRead(path);
            // Older files' window associations are ignored as unknown properties.
            var preferences = JsonSerializer.Deserialize<Preferences>(stream, JsonOptions);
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
