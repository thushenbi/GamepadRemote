using System.Collections.Immutable;
using System.Text.Json.Serialization;

namespace KindleController.Core;

[Flags]
public enum Modifiers { None = 0, Control = 1, Alt = 2, Shift = 4 }

public readonly record struct Shortcut(ushort Key, Modifiers Modifiers = Modifiers.None,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] ImmutableArray<ushort> Keys = default)
{
    [JsonIgnore] public bool IsValid => Keys.IsDefault
        ? IsKey(Key) && (Modifiers & ~(Modifiers.Control | Modifiers.Alt | Modifiers.Shift)) == 0 &&
            (Modifiers == Modifiers.None || Key is not (0x10 or 0x11 or 0x12 or >= 0xA0 and <= 0xA5))
        : Key == 0 && Modifiers == Modifiers.None && !Keys.IsEmpty && Keys.All(IsKey) &&
            Keys.Distinct().Count() == Keys.Length;

    internal static bool IsKey(ushort key) => key is >= 0x08 and <= 0xFE;

    public ImmutableArray<ushort> OutputKeys()
    {
        if (!Keys.IsDefault)
            return Keys;
        if (Modifiers == Modifiers.None)
            return [Key];

        // Older files only stored generic modifiers, which were sent as left-side keys.
        var keys = ImmutableArray.CreateBuilder<ushort>(4);
        if ((Modifiers & Modifiers.Control) != 0)
            keys.Add(0xA2);
        if ((Modifiers & Modifiers.Alt) != 0)
            keys.Add(0xA4);
        if ((Modifiers & Modifiers.Shift) != 0)
            keys.Add(0xA0);
        keys.Add(Key);
        return keys.ToImmutable();
    }
}

public enum BindingAction
{
    Keyboard, PreviousPage, NextPage, LeftClick, Vibration, MovePointer, ScrollPage,
    RightClick, MiddleClick, WheelUp, WheelDown
}
public enum KeyTrigger { Once, Hold, Repeat }

[Flags]
public enum MouseButtonFlags
{
    None = 0,
    Left = 1,
    Right = 2,
    Middle = 4
}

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
        Buttons.LT | Buttons.LB | Buttons.L3 | Buttons.Up | Buttons.Down | Buttons.Left | Buttons.Right | Buttons.View |
        StickDirections.Left;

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

public readonly record struct Binding(BindingAction Action, Shortcut Shortcut = default, ButtonVibration? Vibration = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] KeyTrigger Trigger = KeyTrigger.Once)
{
    public static Binding Key(ushort key, ButtonVibration? vibration = null, KeyTrigger trigger = KeyTrigger.Once) =>
        new(BindingAction.Keyboard, new(key), vibration, trigger);

    [JsonIgnore] public bool SupportsTrigger =>
        Action is BindingAction.Keyboard or BindingAction.LeftClick or BindingAction.RightClick
            or BindingAction.MiddleClick or BindingAction.WheelUp or BindingAction.WheelDown;

    [JsonIgnore] public bool SupportsHold =>
        Action is BindingAction.Keyboard or BindingAction.LeftClick or BindingAction.RightClick
            or BindingAction.MiddleClick;

    [JsonIgnore] public bool IsValid =>
        (Action == BindingAction.Keyboard ? Shortcut.IsValid : Enum.IsDefined(Action) && Shortcut == default) &&
        Enum.IsDefined(Trigger) &&
        (Trigger == KeyTrigger.Once || (Trigger == KeyTrigger.Hold ? SupportsHold : SupportsTrigger)) &&
        (Action != BindingAction.Vibration || Vibration is { Target: not VibrationTarget.None }) &&
        (!Vibration.HasValue || Vibration.Value.IsValid);

    public ButtonVibration EffectiveVibration(Buttons button) =>
        Vibration ?? new ButtonVibration((button & (Buttons.LT | Buttons.RT)) != 0
            ? VibrationTarget.FollowGlobal : VibrationTarget.None);
}

public sealed record MappingPreset(Guid Id, string Name, ImmutableDictionary<Buttons, Binding> Bindings)
{
    public bool NeedsTriggerController(VibrationMode globalMode) =>
        globalMode == VibrationMode.Triggers ||
        Bindings.Any(entry => VibrationResolver.UsesTriggerMotors(
            VibrationResolver.ResolveTarget(entry.Value.EffectiveVibration(entry.Key).Target, globalMode, entry.Key)));

    [JsonIgnore] public bool IsValid => Id != Guid.Empty && !string.IsNullOrWhiteSpace(Name) &&
        !Name.Any(char.IsControl) && Bindings is not null &&
        Bindings.All(entry => Enum.IsDefined(entry.Key) && entry.Value.IsValid && entry.Value.Action switch
        {
            BindingAction.MovePointer => (entry.Key & StickDirections.All) != 0,
            BindingAction.ScrollPage => (entry.Key & StickDirections.Vertical) != 0,
            _ => true
        });

    internal static readonly ImmutableDictionary<Buttons, Binding> PointerBindings =
        ImmutableDictionary<Buttons, Binding>.Empty
            .Add(Buttons.LeftStickUp, new(BindingAction.MovePointer)).Add(Buttons.LeftStickDown, new(BindingAction.MovePointer))
            .Add(Buttons.LeftStickLeft, new(BindingAction.MovePointer)).Add(Buttons.LeftStickRight, new(BindingAction.MovePointer));

    internal static readonly ImmutableDictionary<Buttons, Binding> ScrollBindings =
        ImmutableDictionary<Buttons, Binding>.Empty
            .Add(Buttons.RightStickUp, new(BindingAction.ScrollPage)).Add(Buttons.RightStickDown, new(BindingAction.ScrollPage));

    public static ImmutableArray<MappingPreset> Defaults { get; } =
    [
        new(new("00000000-0000-0000-0000-000000000001"), "Kindle 阅读",
            PointerBindings.AddRange(ScrollBindings)
            .Add(Buttons.LT, new(BindingAction.PreviousPage)).Add(Buttons.B, new(BindingAction.PreviousPage))
            .Add(Buttons.RT, new(BindingAction.NextPage)).Add(Buttons.A, new(BindingAction.NextPage))
            .Add(Buttons.L3, new(BindingAction.LeftClick))),
        new(new("00000000-0000-0000-0000-000000000002"), "Lightroom",
            ImmutableDictionary<Buttons, Binding>.Empty
            .Add(Buttons.LT, Binding.Key(0x25)).Add(Buttons.RT, Binding.Key(0x27))
            .Add(Buttons.A, Binding.Key(0x31)).Add(Buttons.B, Binding.Key(0x30))),
        new(new("00000000-0000-0000-0000-000000000003"), "自定义", ImmutableDictionary<Buttons, Binding>.Empty)
    ];
}
