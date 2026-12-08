using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace KindleController.Core;

public sealed record Preferences
{
    public VibrationMotors GlobalVibrationMotors { get; init; } = VibrationMotors.BothGrips;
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
        (GlobalVibrationMotors & ~VibrationMotors.All) == 0 && VibrationPercent is >= 0 and <= 100 &&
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
            MigrateGlobalVibration(config);
            if (!config.ContainsKey("Presets") || config["Presets"] is JsonObject)
                MigratePresets(config);
            else if (config["Presets"] is JsonArray presets)
                foreach (var entry in presets.OfType<JsonObject>())
                {
                    MigrateStickBindings(entry);
                    if (entry["Bindings"] is JsonObject bindings)
                    {
                        MigrateKeyTriggers(bindings);
                        MigrateButtonVibrations(bindings);
                    }
                }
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
                if ((legacy[keys[index]] as JsonObject)?["Bindings"] is not JsonObject bindingNodes)
                    throw new JsonException("Invalid legacy preset bindings.");
                MigrateKeyTriggers(bindingNodes);
                MigrateButtonVibrations(bindingNodes);
                var bindings = bindingNodes.Deserialize<ImmutableDictionary<Buttons, Binding>>(JsonOptions)
                    ?? throw new JsonException("Invalid legacy preset bindings.");
                if (index == 0)
                    bindings = bindings.AddRange(MappingPreset.PointerBindings).AddRange(MappingPreset.ScrollBindings);
                presets = presets.SetItem(index, presets[index] with { Bindings = bindings });
            }
        }
        config["Presets"] = JsonSerializer.SerializeToNode(presets, JsonOptions);
        config["ActivePreset"] = presets[active - 1].Id;
    }

    private static void MigrateStickBindings(JsonObject preset)
    {
        if (!preset.ContainsKey("UseReadingSticks") && !preset.ContainsKey("LeftStick"))
            return;
        if (preset["Bindings"] is not JsonObject bindings)
            throw new JsonException("Invalid preset bindings.");

        bool reading = preset["UseReadingSticks"]?.Deserialize<bool>(JsonOptions) ?? false;
        int left = preset["LeftStick"]?.Deserialize<int>(JsonOptions) ?? (reading ? 1 : 0);
        void Add(Buttons direction, Binding binding)
        {
            string name = direction.ToString();
            if (!bindings.ContainsKey(name) && !bindings.ContainsKey(((uint)direction).ToString()))
                bindings[name] = JsonSerializer.SerializeToNode(binding, JsonOptions);
        }

        if (left == 1)
            foreach (var (direction, binding) in MappingPreset.PointerBindings)
                Add(direction, binding);
        else if (left == 2)
        {
            Add(Buttons.LeftStickLeft, Binding.Key(0x25, trigger: KeyTrigger.Hold));
            Add(Buttons.LeftStickUp, Binding.Key(0x26, trigger: KeyTrigger.Hold));
            Add(Buttons.LeftStickRight, Binding.Key(0x27, trigger: KeyTrigger.Hold));
            Add(Buttons.LeftStickDown, Binding.Key(0x28, trigger: KeyTrigger.Hold));
        }
        else if (left != 0)
            throw new JsonException("Invalid legacy left stick mode.");

        if (reading)
            foreach (var (direction, binding) in MappingPreset.ScrollBindings)
                Add(direction, binding);
    }

    private static void MigrateKeyTriggers(JsonObject bindings)
    {
        foreach (var (_, node) in bindings)
        {
            if (node is not JsonObject binding || !binding.TryGetPropertyValue("Hold", out var hold) ||
                binding.ContainsKey("Trigger"))
                continue;
            if (hold is not JsonValue value || !value.TryGetValue<bool>(out bool wasHeld))
                throw new JsonException("Invalid legacy key trigger.");
            if (wasHeld)
                binding["Trigger"] = (int)KeyTrigger.Hold;
        }
    }

    private static void MigrateGlobalVibration(JsonObject config)
    {
        if (!config.TryGetPropertyValue("VibrationMode", out var modeNode))
            return;
        if (modeNode is not JsonValue value || !value.TryGetValue<int>(out int mode) || mode is not (0 or 1))
            throw new JsonException("Invalid legacy vibration mode.");
        if (!config.ContainsKey("GlobalVibrationMotors"))
            config["GlobalVibrationMotors"] = (int)(mode == 1 ? VibrationMotors.BothTriggers : VibrationMotors.BothGrips);
    }

    private static void MigrateButtonVibrations(JsonObject bindings)
    {
        foreach (var (_, node) in bindings)
        {
            if (node is not JsonObject binding || binding["Vibration"] is not JsonObject vib)
                continue;
            if (!vib.TryGetPropertyValue("Target", out var targetNode) ||
                vib.ContainsKey("FollowGlobal") || vib.ContainsKey("Motors"))
                continue;
            if (targetNode is not JsonValue value || !value.TryGetValue<int>(out int target))
                throw new JsonException("Invalid legacy vibration target.");
            (bool follow, VibrationMotors motors) = target switch
            {
                0 => (true, VibrationMotors.None),
                1 => (false, VibrationMotors.None),
                2 => (false, VibrationMotors.LeftTrigger),
                3 => (false, VibrationMotors.RightTrigger),
                4 => (false, VibrationMotors.BothTriggers),
                5 => (false, VibrationMotors.LeftGrip),
                6 => (false, VibrationMotors.RightGrip),
                7 => (false, VibrationMotors.BothGrips),
                _ => throw new JsonException("Invalid legacy vibration target.")
            };
            vib["FollowGlobal"] = follow;
            vib["Motors"] = (int)motors;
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
