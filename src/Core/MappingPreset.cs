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

public enum VibrationTarget
{
    FollowGlobal,
    None,
    LeftTrigger,
    RightTrigger,
    BothTriggers,
    LeftGrip,
    RightGrip,
    BothGrips
}

public readonly record struct ButtonVibration(
    VibrationTarget Target = VibrationTarget.FollowGlobal,
    int? Percent = null,
    int? Milliseconds = null)
{
    [JsonIgnore] public bool IsValid =>
        Enum.IsDefined(Target) &&
        (!Percent.HasValue || Percent.Value is >= 0 and <= 100) &&
        (!Milliseconds.HasValue || Milliseconds.Value is >= 10 and <= 250);
}

public static class VibrationResolver
{
    private const Buttons LeftSideButtons =
        Buttons.LT | Buttons.LB | Buttons.L3 | Buttons.Up | Buttons.Down | Buttons.Left | Buttons.Right | Buttons.View;

    public static bool IsLeftSide(Buttons button) => (button & LeftSideButtons) != 0;

    public static VibrationTarget ResolveTarget(VibrationTarget target, VibrationMode globalMode, Buttons source)
    {
        if (target != VibrationTarget.FollowGlobal)
            return target;
        return globalMode == VibrationMode.Triggers
            ? (IsLeftSide(source) ? VibrationTarget.LeftTrigger : VibrationTarget.RightTrigger)
            : VibrationTarget.BothGrips;
    }

    public static bool UsesTriggerMotors(VibrationTarget resolved) =>
        resolved is VibrationTarget.LeftTrigger or VibrationTarget.RightTrigger or VibrationTarget.BothTriggers;

    public static bool UsesGripMotors(VibrationTarget resolved) =>
        resolved is VibrationTarget.LeftGrip or VibrationTarget.RightGrip or VibrationTarget.BothGrips;

    public static VibrationEffect Resolve(ButtonVibration config, Buttons source, Preferences settings) =>
        new(config.Target,
            config.Percent ?? settings.VibrationPercent,
            config.Milliseconds ?? settings.VibrationMilliseconds,
            settings.VibrationMode,
            source);
}

public readonly record struct Binding(BindingAction Action, Shortcut Shortcut = default, ButtonVibration? Vibration = null)
{
    public static Binding Key(ushort key, ButtonVibration? vibration = null) =>
        new(BindingAction.Keyboard, new(key), vibration);

    [JsonIgnore] public bool IsValid =>
        (Action == BindingAction.Keyboard ? Shortcut.IsValid : Enum.IsDefined(Action) && Shortcut == default) &&
        (!Vibration.HasValue || Vibration.Value.IsValid);

    public ButtonVibration EffectiveVibration(Buttons button) =>
        Vibration ?? new ButtonVibration((button & (Buttons.LT | Buttons.RT)) != 0
            ? VibrationTarget.FollowGlobal : VibrationTarget.None);
}

public sealed record MappingPreset(Guid Id, string Name, ImmutableDictionary<Buttons, Binding> Bindings,
    bool UseReadingSticks = false, LeftStickMode? LeftStick = null)
{
    [JsonIgnore] public LeftStickMode EffectiveLeftStick =>
        LeftStick ?? (UseReadingSticks ? LeftStickMode.Mouse : LeftStickMode.Disabled);

    public bool NeedsTriggerController(VibrationMode globalMode) =>
        globalMode == VibrationMode.Triggers ||
        Bindings.Any(entry => VibrationResolver.UsesTriggerMotors(
            VibrationResolver.ResolveTarget(entry.Value.EffectiveVibration(entry.Key).Target, globalMode, entry.Key)));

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
