namespace KindleController.Core;

[Flags]
public enum Buttons : uint
{
    Up = 0x0001, Down = 0x0002, Left = 0x0004, Right = 0x0008,
    Menu = 0x0010, View = 0x0020, L3 = 0x0040, R3 = 0x0080, LB = 0x0100, RB = 0x0200,
    A = 0x1000, B = 0x2000, X = 0x4000, Y = 0x8000, LT = 0x10000, RT = 0x20000
}

public readonly record struct Pad(Buttons Buttons, byte LT = 0, byte RT = 0,
    short LX = 0, short LY = 0, short RY = 0);

public enum Page { None, Previous, Next }

[Flags]
public enum ArrowKeys { None = 0, Left = 1, Up = 2, Right = 4, Down = 8 }

public readonly record struct VibrationRequest(Buttons Source, ButtonVibration Vibration);

public readonly record struct ShortcutAction(Shortcut Shortcut, Buttons Source, ButtonVibration Vibration);

public readonly record struct Actions(Page Page = Page.None, IReadOnlyList<VibrationRequest>? PageVibrations = null,
    bool Click = false, IReadOnlyList<VibrationRequest>? ClickVibrations = null,
    int X = 0, int Y = 0, int Wheel = 0,
    bool Exit = false, bool Counting = false, IReadOnlyList<ShortcutAction>? Shortcuts = null,
    ArrowKeys Arrows = ArrowKeys.None);

public sealed class Mapping
{
    private const Buttons ExitButtons = Buttons.LB | Buttons.RB | Buttons.Menu;
    private const double ExitMilliseconds = 2000;

    private bool inTarget, wasMapping, exitArmed, exitFired;
    private double? exitStart;
    private bool leftTrigger, rightTrigger, pageBlocked, leftArmed, rightArmed;
    private Buttons held, pendingChordButtons;
    private double xRemainder, yRemainder, scrollRemainder, lastTime;

    public Actions Step(Pad pad, bool inForeground, bool enabled, double time, Preferences preferences)
    {
        if (!inForeground)
        {
            Reset();
            return default;
        }

        var chord = pad.Buttons & ExitButtons;
        if (!inTarget)
        {
            inTarget = true;
            exitArmed = chord == 0;
        }
        if (chord == 0)
            exitArmed = true;
        if (chord == ExitButtons)
        {
            wasMapping = false;
            if (!exitArmed)
                return default;
            exitStart ??= time;
            if (!exitFired && time - exitStart >= ExitMilliseconds)
            {
                exitFired = true;
                return new(Exit: true);
            }
            return new(Counting: !exitFired);
        }
        exitStart = null;
        if (!enabled || exitFired || preferences.CurrentPreset is not { } preset)
        {
            wasMapping = false;
            return default;
        }

        bool initializing = !wasMapping;
        wasMapping = true;
        int release = preferences.TriggerRelease;
        int trigger = preferences.TriggerThreshold;
        leftTrigger = pad.LT >= trigger || (initializing || leftTrigger) && pad.LT > release;
        rightTrigger = pad.RT >= trigger || (initializing || rightTrigger) && pad.RT > release;
        var down = pad.Buttons;
        if (leftTrigger)
            down |= Buttons.LT;
        if (rightTrigger)
            down |= Buttons.RT;

        // Defer individual exit-chord keys until release so a staggered chord does not emit shortcuts.
        if (initializing)
            pendingChordButtons = 0;
        var pressed = initializing ? 0 : down & ~held;
        pendingChordButtons |= pressed & ExitButtons;
        pressed = (pressed & ~ExitButtons) | (pendingChordButtons & ~down);
        pendingChordButtons &= down;
        held = down;

        bool previous = false, next = false, click = false;
        List<VibrationRequest>? previousVibrations = null, nextVibrations = null, clickVibrations = null;
        List<ShortcutAction>? shortcuts = null;
        foreach (var (button, binding) in preset.Bindings)
        {
            bool active = (((button & ExitButtons) == 0 ? down : pressed) & button) != 0;
            var vibration = binding.EffectiveVibration(button);
            switch (binding.Action)
            {
                case BindingAction.PreviousPage:
                    previous |= active;
                    if (active && vibration.Target != VibrationTarget.None)
                        (previousVibrations ??= []).Add(new(button, vibration));
                    break;
                case BindingAction.NextPage:
                    next |= active;
                    if (active && vibration.Target != VibrationTarget.None)
                        (nextVibrations ??= []).Add(new(button, vibration));
                    break;
                case BindingAction.LeftClick when (pressed & button) != 0:
                    click = true;
                    if (vibration.Target != VibrationTarget.None)
                        (clickVibrations ??= []).Add(new(button, vibration));
                    break;
                case BindingAction.Keyboard when (pressed & button) != 0:
                    (shortcuts ??= []).Add(new(binding.Shortcut, button, vibration));
                    break;
            }
        }
        var page = Page.None;
        if (!initializing && !pageBlocked && previous != next)
            page = previous ? Page.Previous : Page.Next;
        pageBlocked = previous || next;
        IReadOnlyList<VibrationRequest>? pageVibrations = page switch
        {
            Page.Previous => previousVibrations,
            Page.Next => nextVibrations,
            _ => null
        };

        var leftMode = preset.EffectiveLeftStick;
        if (leftMode == LeftStickMode.Disabled && !preset.UseReadingSticks)
            return new(page, pageVibrations, click, clickVibrations, Shortcuts: shortcuts);

        var lx = Normalize(pad.LX);
        var ly = Normalize(pad.LY);
        var length = Math.Sqrt(lx * lx + ly * ly);
        var leftDeadZone = preferences.LeftDeadZone / 100d;
        var rightDeadZone = preferences.RightDeadZone / 100d;
        var ry = Normalize(pad.RY);
        var elapsed = Math.Clamp((time - lastTime) / 1000d, 0, 0.04);
        lastTime = time;

        if (initializing)
        {
            leftArmed = rightArmed = false;
            xRemainder = yRemainder = scrollRemainder = 0;
        }

        ArrowKeys arrows = ArrowKeys.None;
        if (length <= leftDeadZone)
        {
            leftArmed = true;
            xRemainder = yRemainder = 0;
        }
        else if (leftArmed && leftMode == LeftStickMode.Mouse)
        {
            var magnitude = Scale(length, leftDeadZone);
            var distance = magnitude * magnitude * preferences.MouseSpeed * elapsed;
            Accumulate(ref xRemainder, lx / length * distance);
            Accumulate(ref yRemainder, -ly / length * distance);
        }
        else if (leftArmed && leftMode == LeftStickMode.ArrowKeys)
        {
            if (Math.Abs(lx) > leftDeadZone)
                arrows |= lx < 0 ? ArrowKeys.Left : ArrowKeys.Right;
            if (Math.Abs(ly) > leftDeadZone)
                arrows |= ly < 0 ? ArrowKeys.Down : ArrowKeys.Up;
        }

        if (Math.Abs(ry) <= rightDeadZone)
        {
            rightArmed = true;
            scrollRemainder = 0;
        }
        else if (rightArmed && preset.UseReadingSticks)
        {
            Accumulate(ref scrollRemainder, Math.Sign(ry) * Scale(Math.Abs(ry), rightDeadZone)
                * preferences.ScrollSpeed * elapsed);
        }

        return new(page, pageVibrations, click, clickVibrations, TakeWhole(ref xRemainder),
            TakeWhole(ref yRemainder), TakeWhole(ref scrollRemainder), Shortcuts: shortcuts, Arrows: arrows);
    }

    public void Reset()
    {
        inTarget = wasMapping = exitArmed = exitFired = false;
        exitStart = null;
    }

    private static double Normalize(short value) => value / (value < 0 ? 32768d : 32767d);
    private static double Scale(double value, double deadZone) =>
        (Math.Min(1, value) - deadZone) / (1 - deadZone);

    private static void Accumulate(ref double remainder, double delta)
    {
        if (Math.Sign(remainder) != Math.Sign(delta))
            remainder = 0;
        remainder += delta;
    }

    private static int TakeWhole(ref double remainder)
    {
        var whole = (int)Math.Round(remainder, 10);
        remainder -= whole;
        return whole;
    }
}
