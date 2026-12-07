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
public enum LeftStickMode { Disabled, Mouse, ArrowKeys }

public readonly record struct Binding(BindingAction Action, Shortcut Shortcut = default)
{
    public static Binding Key(ushort key) => new(BindingAction.Keyboard, new(key));

    [JsonIgnore] public bool IsValid => Action == BindingAction.Keyboard ? Shortcut.IsValid :
        Enum.IsDefined(Action) && Shortcut == default;
}

public sealed record MappingPreset(Guid Id, string Name, ImmutableDictionary<Buttons, Binding> Bindings,
    bool UseReadingSticks = false, LeftStickMode? LeftStick = null)
{
    [JsonIgnore] public LeftStickMode EffectiveLeftStick =>
        LeftStick ?? (UseReadingSticks ? LeftStickMode.Mouse : LeftStickMode.Disabled);

    [JsonIgnore] public bool IsValid => Id != Guid.Empty && !string.IsNullOrWhiteSpace(Name) &&
        !Name.Any(char.IsControl) && Bindings is not null &&
        (!LeftStick.HasValue || Enum.IsDefined(LeftStick.Value)) &&
        Bindings.All(entry => Enum.IsDefined(entry.Key) && entry.Value.IsValid);

    public static ImmutableArray<MappingPreset> Defaults { get; } =
    [
        new(new("00000000-0000-0000-0000-000000000001"), "Kindle 阅读",
            ImmutableDictionary<Buttons, Binding>.Empty
            .Add(Buttons.LT, new(BindingAction.PreviousPage)).Add(Buttons.B, new(BindingAction.PreviousPage))
            .Add(Buttons.RT, new(BindingAction.NextPage)).Add(Buttons.A, new(BindingAction.NextPage))
            .Add(Buttons.L3, new(BindingAction.LeftClick)), UseReadingSticks: true),
        new(new("00000000-0000-0000-0000-000000000002"), "Lightroom",
            ImmutableDictionary<Buttons, Binding>.Empty
            .Add(Buttons.LT, Binding.Key(0x25)).Add(Buttons.RT, Binding.Key(0x27))
            .Add(Buttons.A, Binding.Key(0x31)).Add(Buttons.B, Binding.Key(0x30))),
        new(new("00000000-0000-0000-0000-000000000003"), "自定义", ImmutableDictionary<Buttons, Binding>.Empty)
    ];
}
