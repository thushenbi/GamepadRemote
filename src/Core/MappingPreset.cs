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

[Flags]
public enum VibrationMotors
{
    None = 0,
    LeftTrigger = 1,
    RightTrigger = 2,
    LeftGrip = 4,
    RightGrip = 8,
    BothTriggers = LeftTrigger | RightTrigger,
    BothGrips = LeftGrip | RightGrip,
    All = BothTriggers | BothGrips
}

public readonly record struct ButtonVibration(
    bool FollowGlobal = true,
    VibrationMotors Motors = VibrationMotors.None,
    int? Percent = null,
    int? Milliseconds = null)
{
    public static ButtonVibration Global(int? percent = null, int? milliseconds = null) =>
        new(true, VibrationMotors.None, percent, milliseconds);

    public static ButtonVibration Off => new(false, VibrationMotors.None);

    public static ButtonVibration Custom(VibrationMotors motors, int? percent = null, int? milliseconds = null) =>
        new(false, motors, percent, milliseconds);

    [JsonIgnore] public bool IsOff => !FollowGlobal && Motors == VibrationMotors.None;

    [JsonIgnore] public bool IsValid =>
        (Motors & ~VibrationMotors.All) == 0 &&
        (!FollowGlobal || Motors == VibrationMotors.None) &&
        (!Percent.HasValue || Percent.Value is >= 0 and <= 100) &&
        (!Milliseconds.HasValue || Milliseconds.Value is >= 10 and <= 250);
}

public static class VibrationResolver
{
    public static VibrationMotors ResolveMotors(ButtonVibration config, VibrationMotors globalMotors) =>
        config.FollowGlobal ? globalMotors : config.Motors;

    public static bool UsesTriggerMotors(VibrationMotors motors) =>
        (motors & VibrationMotors.BothTriggers) != 0;

    public static bool UsesGripMotors(VibrationMotors motors) =>
        (motors & VibrationMotors.BothGrips) != 0;

    public static VibrationEffect Resolve(ButtonVibration config, Preferences settings) =>
        new(ResolveMotors(config, settings.GlobalVibrationMotors),
            config.Percent ?? settings.VibrationPercent,
            config.Milliseconds ?? settings.VibrationMilliseconds);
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
        (Action != BindingAction.Vibration || Vibration is { IsOff: false }) &&
        (!Vibration.HasValue || Vibration.Value.IsValid);

    public ButtonVibration EffectiveVibration(Buttons button) =>
        Vibration ?? ((button & (Buttons.LT | Buttons.RT)) != 0
            ? ButtonVibration.Global() : ButtonVibration.Off);
}

public sealed record MappingPreset(Guid Id, string Name, ImmutableDictionary<Buttons, Binding> Bindings)
{
    public bool NeedsTriggerController(VibrationMotors globalMotors) =>
        Bindings.Any(entry => VibrationResolver.UsesTriggerMotors(
            VibrationResolver.ResolveMotors(entry.Value.EffectiveVibration(entry.Key), globalMotors)));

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
