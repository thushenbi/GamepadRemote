using System.Collections.Immutable;
using System.Text.Json.Serialization;

namespace KindleController.Core;

[Flags]
public enum Modifiers { None = 0, Control = 1, Alt = 2, Shift = 4 }

public readonly record struct Shortcut(ushort Key, Modifiers Modifiers = Modifiers.None)
{
    [JsonIgnore] public bool IsValid => Key is >= 0x08 and <= 0xFE &&
        (Modifiers & ~(Modifiers.Control | Modifiers.Alt | Modifiers.Shift)) == 0 &&
        (Modifiers == Modifiers.None || Key is not (0x10 or 0x11 or 0x12 or >= 0xA0 and <= 0xA5));
}

public enum BindingAction { Keyboard, PreviousPage, NextPage, LeftClick }

public readonly record struct Binding(BindingAction Action, Shortcut Shortcut = default)
{
    public static Binding Key(ushort key) => new(BindingAction.Keyboard, new(key));

    [JsonIgnore] public bool IsValid => Action == BindingAction.Keyboard ? Shortcut.IsValid :
        Enum.IsDefined(Action) && Shortcut == default;
}

public sealed record MappingPreset(ImmutableDictionary<Buttons, Binding> Bindings)
{
    [JsonIgnore] public bool IsValid => Bindings is not null &&
        Bindings.All(entry => Enum.IsDefined(entry.Key) && entry.Value.IsValid);
}

public sealed record PresetSet(MappingPreset Kindle, MappingPreset Lightroom, MappingPreset Custom)
{
    public static PresetSet Defaults { get; } = new(
        new(ImmutableDictionary<Buttons, Binding>.Empty
            .Add(Buttons.LT, new(BindingAction.PreviousPage)).Add(Buttons.B, new(BindingAction.PreviousPage))
            .Add(Buttons.RT, new(BindingAction.NextPage)).Add(Buttons.A, new(BindingAction.NextPage))
            .Add(Buttons.L3, new(BindingAction.LeftClick))),
        new(ImmutableDictionary<Buttons, Binding>.Empty
            .Add(Buttons.LT, Binding.Key(0x25)).Add(Buttons.RT, Binding.Key(0x27))
            .Add(Buttons.A, Binding.Key(0x31)).Add(Buttons.B, Binding.Key(0x30))),
        new(ImmutableDictionary<Buttons, Binding>.Empty));

    [JsonIgnore] public bool IsValid => Kindle is { IsValid: true } && Lightroom is { IsValid: true } &&
        Custom is { IsValid: true };

    public MappingPreset Get(int number) => number switch
    {
        1 => Kindle, 2 => Lightroom, 3 => Custom, _ => throw new ArgumentOutOfRangeException(nameof(number))
    };

    public PresetSet With(int number, MappingPreset preset) => number switch
    {
        1 => this with { Kindle = preset },
        2 => this with { Lightroom = preset },
        3 => this with { Custom = preset },
        _ => throw new ArgumentOutOfRangeException(nameof(number))
    };

    public static string Name(int number) => number switch
    {
        1 => "预设 1 · Kindle 阅读", 2 => "预设 2 · Lightroom", 3 => "预设 3 · 自定义",
        _ => throw new ArgumentOutOfRangeException(nameof(number))
    };
}
