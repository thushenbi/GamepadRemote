namespace KindleController.Core;

[Flags]
public enum Buttons : uint
{
    Up = 0x0001, Down = 0x0002, Left = 0x0004, Right = 0x0008,
    Menu = 0x0010, View = 0x0020, L3 = 0x0040, R3 = 0x0080, LB = 0x0100, RB = 0x0200,
    A = 0x1000, B = 0x2000, X = 0x4000, Y = 0x8000, LT = 0x10000, RT = 0x20000,
    LeftStickUp = 0x40000, LeftStickDown = 0x80000, LeftStickLeft = 0x100000, LeftStickRight = 0x200000,
    RightStickUp = 0x400000, RightStickDown = 0x800000, RightStickLeft = 0x1000000, RightStickRight = 0x2000000
}

public readonly record struct Pad(Buttons Buttons, byte LT = 0, byte RT = 0,
    short LX = 0, short LY = 0, short RY = 0, short RX = 0);

public enum Page { None, Previous, Next }

public static class StickDirections
{
    public const Buttons Left = Buttons.LeftStickUp | Buttons.LeftStickDown | Buttons.LeftStickLeft | Buttons.LeftStickRight;
    public const Buttons All = Left | Buttons.RightStickUp | Buttons.RightStickDown | Buttons.RightStickLeft | Buttons.RightStickRight;
    public const Buttons Vertical = Buttons.LeftStickUp | Buttons.LeftStickDown | Buttons.RightStickUp | Buttons.RightStickDown;
}

public readonly record struct VibrationRequest(Buttons Source, ButtonVibration Vibration);

public readonly record struct ShortcutAction(Shortcut Shortcut, Buttons Source, ButtonVibration Vibration);

public readonly record struct Actions(Page Page = Page.None, IReadOnlyList<VibrationRequest>? PageVibrations = null,
    bool Click = false, IReadOnlyList<VibrationRequest>? ClickVibrations = null,
    bool RightClick = false, IReadOnlyList<VibrationRequest>? RightClickVibrations = null,
    bool MiddleClick = false, IReadOnlyList<VibrationRequest>? MiddleClickVibrations = null,
    int X = 0, int Y = 0, int Wheel = 0,
    bool Exit = false, bool Counting = false, IReadOnlyList<ShortcutAction>? Shortcuts = null,
    IReadOnlyList<ushort>? HeldKeys = null, IReadOnlySet<ushort>? RepeatedKeys = null,
    MouseButtonFlags HeldMouse = MouseButtonFlags.None,
    IReadOnlyList<VibrationRequest>? Vibrations = null);

public sealed class Mapping
{
    private const Buttons ExitButtons = Buttons.LB | Buttons.RB | Buttons.Menu;
    private const double ExitMilliseconds = 2000;
    private const double RepeatDelay = 300, RepeatInterval = 60;

    private bool inTarget, wasMapping, exitArmed, exitFired;
    private double? exitStart;
    private bool leftTrigger, rightTrigger, pageBlocked;
    private Buttons held, pendingChordButtons, holdBlocked;
    private double xRemainder, yRemainder, scrollRemainder, lastTime;
    private Stick leftStick, rightStick;
    private readonly Dictionary<ushort, double> nextRepeat = [];
    private readonly Dictionary<BindingAction, double> nextActionRepeat = [];

    public static Buttons ActiveInputs(Pad pad, Preferences preferences)
    {
        var down = pad.Buttons;
        if (pad.LT >= preferences.TriggerThreshold)
            down |= Buttons.LT;
        if (pad.RT >= preferences.TriggerThreshold)
            down |= Buttons.RT;
        double lx = Normalize(pad.LX), ly = Normalize(pad.LY), rx = Normalize(pad.RX), ry = Normalize(pad.RY);
        double leftThreshold = Math.Clamp(preferences.LeftDeadZone / 100d + 0.12, 0.35, 0.68);
        double rightThreshold = Math.Clamp(preferences.RightDeadZone / 100d + 0.12, 0.35, 0.68);
        if (lx <= -leftThreshold) down |= Buttons.LeftStickLeft;
        else if (lx >= leftThreshold) down |= Buttons.LeftStickRight;
        if (ly <= -leftThreshold) down |= Buttons.LeftStickDown;
        else if (ly >= leftThreshold) down |= Buttons.LeftStickUp;
        if (rx <= -rightThreshold) down |= Buttons.RightStickLeft;
        else if (rx >= rightThreshold) down |= Buttons.RightStickRight;
        if (ry <= -rightThreshold) down |= Buttons.RightStickDown;
        else if (ry >= rightThreshold) down |= Buttons.RightStickUp;
        return down;
    }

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

        if (initializing)
        {
            leftStick = rightStick = default;
            nextRepeat.Clear();
            nextActionRepeat.Clear();
            xRemainder = yRemainder = scrollRemainder = 0;
        }
        double lx = Normalize(pad.LX), ly = Normalize(pad.LY), rx = Normalize(pad.RX), ry = Normalize(pad.RY);
        double leftDeadZone = preferences.LeftDeadZone / 100d, rightDeadZone = preferences.RightDeadZone / 100d;
        var (lh, lv) = leftStick.Read(lx, ly, leftDeadZone, time);
        var (rh, rv) = rightStick.Read(rx, ry, rightDeadZone, time);
        down |= (lh < 0 ? Buttons.LeftStickLeft : lh > 0 ? Buttons.LeftStickRight : 0) |
            (lv < 0 ? Buttons.LeftStickDown : lv > 0 ? Buttons.LeftStickUp : 0) |
            (rh < 0 ? Buttons.RightStickLeft : rh > 0 ? Buttons.RightStickRight : 0) |
            (rv < 0 ? Buttons.RightStickDown : rv > 0 ? Buttons.RightStickUp : 0);
        double elapsed = initializing ? 0 : Math.Clamp((time - lastTime) / 1000d, 0, 0.04);
        lastTime = time;

        // Defer individual exit-chord keys until release so a staggered chord does not emit shortcuts.
        if (initializing)
        {
            pendingChordButtons = 0;
            holdBlocked = down;
        }
        holdBlocked &= down;
        var newlyPressed = initializing ? 0 : down & ~held;
        var pressed = newlyPressed;
        pendingChordButtons |= pressed & ExitButtons;
        pressed = (pressed & ~ExitButtons) | (pendingChordButtons & ~down);
        pendingChordButtons &= down;
        held = down;

        bool previous = false, next = false, click = false, rightClick = false, middleClick = false;
        List<VibrationRequest>? previousVibrations = null, nextVibrations = null;
        List<VibrationRequest>? clickVibrations = null, rightClickVibrations = null, middleClickVibrations = null;
        List<VibrationRequest>? vibrations = null;
        List<ShortcutAction>? shortcuts = null;
        List<ushort>? heldKeys = null;
        HashSet<ushort>? repeatTargets = null;
        HashSet<BindingAction>? actionRepeatTargets = null;
        MouseButtonFlags heldMouse = MouseButtonFlags.None;
        double moveLx = 0, moveLy = 0, moveRx = 0, moveRy = 0;
        double wheel = 0;
        int discreteWheel = 0;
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
                case BindingAction.LeftClick:
                case BindingAction.RightClick:
                case BindingAction.MiddleClick:
                {
                    var mouseBtn = binding.Action switch
                    {
                        BindingAction.LeftClick => MouseButtonFlags.Left,
                        BindingAction.RightClick => MouseButtonFlags.Right,
                        _ => MouseButtonFlags.Middle
                    };
                    if (binding.Trigger == KeyTrigger.Hold)
                    {
                        if ((down & ~holdBlocked & button) != 0)
                            heldMouse |= mouseBtn;
                        if ((newlyPressed & button) != 0 && vibration.Target != VibrationTarget.None)
                            (vibrations ??= []).Add(new(button, vibration));
                    }
                    else if (binding.Trigger == KeyTrigger.Repeat)
                    {
                        if ((down & ~holdBlocked & button) != 0)
                            (actionRepeatTargets ??= []).Add(binding.Action);
                        if ((newlyPressed & button) != 0)
                        {
                            if (binding.Action == BindingAction.LeftClick)
                            {
                                click = true;
                                if (vibration.Target != VibrationTarget.None)
                                    (clickVibrations ??= []).Add(new(button, vibration));
                            }
                            else if (binding.Action == BindingAction.RightClick)
                            {
                                rightClick = true;
                                if (vibration.Target != VibrationTarget.None)
                                    (rightClickVibrations ??= []).Add(new(button, vibration));
                            }
                            else
                            {
                                middleClick = true;
                                if (vibration.Target != VibrationTarget.None)
                                    (middleClickVibrations ??= []).Add(new(button, vibration));
                            }
                        }
                    }
                    else if ((pressed & button) != 0)
                    {
                        if (binding.Action == BindingAction.LeftClick)
                        {
                            click = true;
                            if (vibration.Target != VibrationTarget.None)
                                (clickVibrations ??= []).Add(new(button, vibration));
                        }
                        else if (binding.Action == BindingAction.RightClick)
                        {
                            rightClick = true;
                            if (vibration.Target != VibrationTarget.None)
                                (rightClickVibrations ??= []).Add(new(button, vibration));
                        }
                        else
                        {
                            middleClick = true;
                            if (vibration.Target != VibrationTarget.None)
                                (middleClickVibrations ??= []).Add(new(button, vibration));
                        }
                    }
                    break;
                }
                case BindingAction.WheelUp:
                case BindingAction.WheelDown:
                {
                    int delta = binding.Action == BindingAction.WheelUp ? 1 : -1;
                    if (binding.Trigger == KeyTrigger.Repeat)
                    {
                        if ((down & ~holdBlocked & button) != 0)
                            (actionRepeatTargets ??= []).Add(binding.Action);
                        if ((newlyPressed & button) != 0)
                        {
                            discreteWheel += delta;
                            if (vibration.Target != VibrationTarget.None)
                                (vibrations ??= []).Add(new(button, vibration));
                        }
                    }
                    else if ((pressed & button) != 0)
                    {
                        discreteWheel += delta;
                        if (vibration.Target != VibrationTarget.None)
                            (vibrations ??= []).Add(new(button, vibration));
                    }
                    break;
                }
                case BindingAction.Keyboard when binding.Trigger != KeyTrigger.Once:
                    if ((down & ~holdBlocked & button) != 0)
                    {
                        var keys = binding.Shortcut.OutputKeys();
                        (heldKeys ??= []).AddRange(keys);
                        if (binding.Trigger == KeyTrigger.Repeat)
                            (repeatTargets ??= []).Add(keys[^1]);
                    }
                    if ((newlyPressed & button) != 0 && vibration.Target != VibrationTarget.None)
                        (vibrations ??= []).Add(new(button, vibration));
                    break;
                case BindingAction.Keyboard when (pressed & button) != 0:
                    (shortcuts ??= []).Add(new(binding.Shortcut, button, vibration));
                    break;
                case BindingAction.Vibration when (pressed & button) != 0:
                    (vibrations ??= []).Add(new(button, vibration));
                    break;
                case BindingAction.MovePointer when active:
                case BindingAction.ScrollPage when active:
                    bool left = (button & StickDirections.Left) != 0;
                    bool vertical = (button & StickDirections.Vertical) != 0;
                    if (binding.Action == BindingAction.ScrollPage)
                    {
                        double dir = button is Buttons.LeftStickUp or Buttons.RightStickUp ? 1d : -1d;
                        wheel += dir * preferences.ScrollSpeed * elapsed;
                    }
                    else
                    {
                        if (left)
                        {
                            if (vertical) moveLy = ly;
                            else moveLx = lx;
                        }
                        else
                        {
                            if (vertical) moveRy = ry;
                            else moveRx = rx;
                        }
                    }
                    if ((newlyPressed & button) != 0 && vibration.Target != VibrationTarget.None)
                        (vibrations ??= []).Add(new(button, vibration));
                    break;
            }
        }

        double x = 0, y = 0;
        if (moveLx != 0 || moveLy != 0)
        {
            double len = Math.Sqrt(moveLx * moveLx + moveLy * moveLy);
            x += moveLx / len * preferences.MouseSpeed * elapsed;
            y -= moveLy / len * preferences.MouseSpeed * elapsed;
        }
        if (moveRx != 0 || moveRy != 0)
        {
            double len = Math.Sqrt(moveRx * moveRx + moveRy * moveRy);
            x += moveRx / len * preferences.MouseSpeed * elapsed;
            y -= moveRy / len * preferences.MouseSpeed * elapsed;
        }

        HashSet<ushort>? repeatedKeys = null;
        if (repeatTargets is null)
        {
            nextRepeat.Clear();
        }
        else
        {
            foreach (var key in nextRepeat.Keys)
                if (!repeatTargets.Contains(key))
                    nextRepeat.Remove(key);
            foreach (var key in repeatTargets)
            {
                if (!nextRepeat.TryGetValue(key, out double due))
                    nextRepeat[key] = time + RepeatDelay;
                else if (time >= due)
                {
                    (repeatedKeys ??= []).Add(key);
                    nextRepeat[key] = time + RepeatInterval;
                }
            }
        }

        if (actionRepeatTargets is null)
        {
            nextActionRepeat.Clear();
        }
        else
        {
            foreach (var action in nextActionRepeat.Keys)
                if (!actionRepeatTargets.Contains(action))
                    nextActionRepeat.Remove(action);
            foreach (var action in actionRepeatTargets)
            {
                if (!nextActionRepeat.TryGetValue(action, out double due))
                    nextActionRepeat[action] = time + RepeatDelay;
                else if (time >= due)
                {
                    switch (action)
                    {
                        case BindingAction.LeftClick: click = true; break;
                        case BindingAction.RightClick: rightClick = true; break;
                        case BindingAction.MiddleClick: middleClick = true; break;
                        case BindingAction.WheelUp: discreteWheel += 1; break;
                        case BindingAction.WheelDown: discreteWheel -= 1; break;
                    }
                    nextActionRepeat[action] = time + RepeatInterval;
                }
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

        Accumulate(ref xRemainder, x);
        Accumulate(ref yRemainder, y);
        Accumulate(ref scrollRemainder, wheel);
        return new(page, pageVibrations, click, clickVibrations,
            rightClick, rightClickVibrations, middleClick, middleClickVibrations,
            TakeWhole(ref xRemainder), TakeWhole(ref yRemainder),
            TakeWhole(ref scrollRemainder) + discreteWheel, Shortcuts: shortcuts,
            HeldKeys: heldKeys, RepeatedKeys: repeatedKeys, HeldMouse: heldMouse, Vibrations: vibrations);
    }

    public void Reset()
    {
        inTarget = wasMapping = exitArmed = exitFired = false;
        exitStart = null;
    }

    private static double Normalize(short value) => value / (value < 0 ? 32768d : 32767d);

    private struct Stick
    {
        private bool armed;
        private Axis horizontal, vertical;

        public (int X, int Y) Read(double x, double y, double deadZone, double time)
        {
            armed |= Math.Abs(x) <= deadZone && Math.Abs(y) <= deadZone;
            return armed ? (horizontal.Read(x, deadZone, time), vertical.Read(y, deadZone, time)) : default;
        }
    }

    private struct Axis
    {
        private const double ReverseWindow = 90, ReverseConfirmation = 50;
        private int active, lastDirection;
        private double releasedAt;
        private double? reverseSince;

        public int Read(double value, double deadZone, double time)
        {
            if (active != 0)
            {
                if (value * active > deadZone)
                    return active;
                lastDirection = active;
                active = 0;
                releasedAt = time;
            }

            // Hysteresis filters drift. Require a stable reversal immediately after releasing a direction.
            if (Math.Abs(value) < Math.Clamp(deadZone + 0.12, 0.35, 0.68))
            {
                reverseSince = null;
                return 0;
            }
            int direction = Math.Sign(value);
            if (direction == -lastDirection && (reverseSince.HasValue || time - releasedAt < ReverseWindow))
            {
                reverseSince ??= time;
                if (time - reverseSince.Value < ReverseConfirmation)
                    return 0;
            }
            reverseSince = null;
            return active = direction;
        }
    }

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
