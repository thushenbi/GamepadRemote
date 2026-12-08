namespace KindleController.Core;

public readonly record struct Focus(nint Window, uint Process, long Version);
public readonly record struct LoopStatus(int? Slot, bool Foreground, bool Counting, bool Exit = false,
    bool TriggerConnected = false, PreviewResult Preview = PreviewResult.None, bool BackgroundTriggers = false,
    Buttons PressedButtons = 0);

public readonly record struct RumbleState(ushort LeftGrip = 0, ushort RightGrip = 0,
    ushort LeftTrigger = 0, ushort RightTrigger = 0)
{
    public static RumbleState Zero => default;
    public bool HasGrips => LeftGrip != 0 || RightGrip != 0;
    public bool HasTriggers => LeftTrigger != 0 || RightTrigger != 0;
    public bool IsZero => !HasGrips && !HasTriggers;

    public static RumbleState Combine(RumbleState first, RumbleState second) =>
        new(Math.Max(first.LeftGrip, second.LeftGrip), Math.Max(first.RightGrip, second.RightGrip),
            Math.Max(first.LeftTrigger, second.LeftTrigger), Math.Max(first.RightTrigger, second.RightTrigger));
}

public readonly record struct VibrationEffect(VibrationTarget Target, int Percent, int Milliseconds,
    VibrationMode GlobalMode = VibrationMode.Grips, Buttons Source = Buttons.LT)
{
    public VibrationTarget ResolvedTarget => VibrationResolver.ResolveTarget(Target, GlobalMode, Source);

    public RumbleState ToRumble()
    {
        if (Percent <= 0)
            return RumbleState.Zero;
        ushort strength = (ushort)Math.Round(ushort.MaxValue * Math.Clamp(Percent, 0, 100) / 100d);
        return ResolvedTarget switch
        {
            VibrationTarget.LeftTrigger => new(LeftTrigger: strength),
            VibrationTarget.RightTrigger => new(RightTrigger: strength),
            VibrationTarget.BothTriggers => new(LeftTrigger: strength, RightTrigger: strength),
            VibrationTarget.LeftGrip => new(LeftGrip: strength),
            VibrationTarget.RightGrip => new(RightGrip: strength),
            VibrationTarget.BothGrips => new(LeftGrip: strength, RightGrip: strength),
            _ => RumbleState.Zero
        };
    }
}

public enum PreviewResult { None, Started, ZeroStrength, NoController, Failed }
public enum InputKind { Previous, Next, Click, Move, Wheel, RightClick, MiddleClick }

public interface IControllerIo
{
    Focus? Foreground();
    bool StillForeground(Focus focus);
    Pad? Read(int slot);
    ITriggerController? FindTriggerController();
    bool Send(InputKind kind, int x = 0, int y = 0);
    bool SendShortcut(Shortcut shortcut);
    bool ReleasePendingInput();
    bool SetHeldKeys(IReadOnlyList<ushort>? keys = null, IReadOnlySet<ushort>? repeats = null);
    bool SetHeldMouse(MouseButtonFlags buttons = MouseButtonFlags.None);
    bool SetVibration(int slot, ushort left, ushort right);
}

public interface ITriggerController
{
    bool SupportsBackgroundVibration { get; }
    int? XInputSlot { get; }
    Pad? Read();
    bool SetVibration(ushort leftGrip, ushort rightGrip, ushort leftTrigger, ushort rightTrigger);
}

public sealed class ControllerLoop(IControllerIo io)
{
    private readonly Mapping mapping = new();
    private Focus? lastFocus;
    private Guid? lastPreset;
    private VibrationMode lastMode;
    private bool lastNeedsTriggers, lastCanPreview;
    private int? slot;
    private ITriggerController? mappedTriggerController, vibratingTriggerController;
    private int? vibrationSlot;
    private double stopAt, nextProbe;
    private bool stopped, previewing, hasOtherXInputSlots, lastUseTriggerInput;

    public LoopStatus Tick(Preferences settings, double now, bool suspended, bool editingBindings = false,
        bool allowPreview = false, VibrationEffect? preview = null)
    {
        if (stopped)
            return new(null, false, false, true);

        // A short SendInput write can leave a button down. Retry the release
        // before accepting any more mapped actions.
        bool inputReady = io.ReleasePendingInput();
        var focus = suspended || editingBindings ? null : io.Foreground();
        bool canPreview = allowPreview && !suspended && !editingBindings && focus is null;
        bool useTriggerMode = settings.CurrentPreset?.NeedsTriggerController(settings.VibrationMode)
            ?? settings.VibrationMode == VibrationMode.Triggers;
        if (lastFocus != focus || lastPreset != settings.ActivePreset ||
            lastMode != settings.VibrationMode || lastNeedsTriggers != useTriggerMode || lastCanPreview != canPreview)
        {
            ClearMapping();
            nextProbe = now;
            lastFocus = focus;
            lastPreset = settings.ActivePreset;
            lastMode = settings.VibrationMode;
            lastNeedsTriggers = useTriggerMode;
            lastCanPreview = canPreview;
        }

        if (suspended)
        {
            io.SetHeldKeys();
            io.SetHeldMouse();
            StopVibration();
            slot = null;
            mappedTriggerController = null;
            return new(null, false, false);
        }

        if ((previewing && !canPreview) || now >= stopAt)
            StopVibration();

        bool wantsTriggerPreview = canPreview &&
            ((preview is { } previewReq && previewReq.ToRumble().HasTriggers) || vibratingTriggerController is not null);
        var triggerController = useTriggerMode || wantsTriggerPreview ? io.FindTriggerController() : null;
        Pad? triggerPad = triggerController?.Read();
        var triggerDevice = useTriggerMode && triggerPad.HasValue ? triggerController : null;
        if (!ReferenceEquals(mappedTriggerController, triggerDevice))
        {
            ClearMapping();
            mappedTriggerController = triggerDevice;
            nextProbe = now;
        }
        if (vibratingTriggerController is not null &&
            (!triggerPad.HasValue || !ReferenceEquals(vibratingTriggerController, triggerController)))
            StopVibration();

        bool hasBackgroundTriggerDevice = triggerDevice is { SupportsBackgroundVibration: true };
        int? triggerSlot = hasBackgroundTriggerDevice ? triggerDevice!.XInputSlot : null;
        bool checkOtherSlots = hasBackgroundTriggerDevice && triggerSlot is null;
        int? previousGripSlot = slot;
        Pad? gripPad = ReadGrip(now, focus.HasValue || canPreview, canPreview && preview.HasValue, checkOtherSlots);
        // Wireless GameInput devices can omit the slot while XInput still provides live background readings.
        bool useTriggerInput = triggerPad.HasValue && (gripPad is null || hasBackgroundTriggerDevice &&
            (triggerSlot is int index ? slot != index : slot is null || hasOtherXInputSlots));
        if (useTriggerInput != lastUseTriggerInput || (!useTriggerInput && previousGripSlot.HasValue && previousGripSlot != slot))
        {
            ClearMapping();
            lastUseTriggerInput = useTriggerInput;
        }
        Pad? pad = useTriggerInput ? triggerPad : gripPad;
        Buttons livePressed = canPreview && pad is Pad livePad ? Mapping.ActiveInputs(livePad, settings) : 0;
        var previewResult = canPreview && preview is { } request
            ? TryPreview(request, now, triggerPad.HasValue ? triggerController : null) : PreviewResult.None;

        LoopStatus Status(bool counting = false, bool exit = false, bool? foreground = null) =>
            new(slot, foreground ?? focus.HasValue, counting, exit, triggerPad.HasValue, previewResult,
                triggerPad.HasValue && triggerController is { SupportsBackgroundVibration: true }, livePressed);

        if (pad is not Pad state || (focus is null && !canPreview))
        {
            ClearMapping();
            return Status();
        }

        var actions = mapping.Step(state, true, settings.Enabled && inputReady, now, settings);
        if (!previewing && (actions.Counting || !settings.Enabled || !inputReady))
            StopVibration();

        if (actions.Exit)
        {
            if (focus is Focus exitTarget && io.StillForeground(exitTarget))
            {
                Stop();
                return Status(exit: true);
            }
            ClearMapping();
            return Status();
        }

        bool hasKeyboardFocus = actions.HeldKeys is not null &&
            focus is Focus keyTarget && io.StillForeground(keyTarget);
        if (!io.SetHeldKeys(hasKeyboardFocus ? actions.HeldKeys : null,
            hasKeyboardFocus ? actions.RepeatedKeys : null))
        {
            ClearMapping();
            return Status(actions.Counting);
        }

        bool hasMouseFocus = actions.HeldMouse != MouseButtonFlags.None &&
            focus is Focus mouseTarget && io.StillForeground(mouseTarget);
        if (!io.SetHeldMouse(hasMouseFocus ? actions.HeldMouse : MouseButtonFlags.None))
        {
            ClearMapping();
            return Status(actions.Counting);
        }

        RumbleState rumble = RumbleState.Zero;
        int durationMs = 0;

        void Accumulate(Buttons source, ButtonVibration config)
        {
            var effect = VibrationResolver.Resolve(config, source, settings);
            var candidate = effect.ToRumble();
            if (candidate.IsZero)
                return;
            rumble = RumbleState.Combine(rumble, candidate);
            durationMs = Math.Max(durationMs, effect.Milliseconds);
        }

        void AccumulateAll(IReadOnlyList<VibrationRequest>? requests)
        {
            if (requests is null)
                return;
            foreach (var request in requests)
                Accumulate(request.Source, request.Vibration);
        }

        bool SendAction(InputKind kind) => canPreview || (focus is Focus target && Send(target, kind));

        if (actions.Page != Page.None && SendAction(actions.Page == Page.Next ? InputKind.Next : InputKind.Previous))
            AccumulateAll(actions.PageVibrations);
        if (actions.Click && SendAction(InputKind.Click))
            AccumulateAll(actions.ClickVibrations);
        if (actions.RightClick && SendAction(InputKind.RightClick))
            AccumulateAll(actions.RightClickVibrations);
        if (actions.MiddleClick && SendAction(InputKind.MiddleClick))
            AccumulateAll(actions.MiddleClickVibrations);
        if (canPreview || focus.HasValue)
            AccumulateAll(actions.Vibrations);
        if (actions.Shortcuts is { } shortcuts)
        {
            foreach (var action in shortcuts)
            {
                if (canPreview || (focus is Focus shortcutTarget && io.ReleasePendingInput() &&
                    io.StillForeground(shortcutTarget) && io.SendShortcut(action.Shortcut)))
                    Accumulate(action.Source, action.Vibration);
            }
        }

        if (!canPreview && triggerDevice is not { SupportsBackgroundVibration: true })
            rumble = rumble with { LeftTrigger = 0, RightTrigger = 0 };
        if (!previewing && !rumble.IsZero && (canPreview || focus is Focus vibrationTarget && io.StillForeground(vibrationTarget)))
        {
            StartVibration(rumble, durationMs, now, triggerDevice,
                preferXInputForGrips: slot.HasValue && !useTriggerInput);
        }

        if (focus is not Focus target)
            return Status();

        if (actions.X != 0 || actions.Y != 0)
            Send(target, InputKind.Move, actions.X, actions.Y);
        if (actions.Wheel != 0)
            Send(target, InputKind.Wheel, actions.Wheel);

        if (!io.StillForeground(target))
        {
            ClearMapping();
            lastFocus = null;
            return Status(foreground: false);
        }

        return Status(actions.Counting);
    }

    private Pad? ReadGrip(double now, bool focused, bool forceProbe, bool checkOtherSlots)
    {
        Pad? pad = null;
        if (slot is int active && (focused || forceProbe || now >= nextProbe))
        {
            pad = io.Read(active);
            if (!pad.HasValue)
            {
                if (mappedTriggerController is null)
                    ClearMapping();
                else if (vibrationSlot == active)
                    StopVibration();
                slot = null;
                nextProbe = now;
            }
        }
        if (slot is null && (forceProbe || now >= nextProbe))
        {
            for (int index = 0; index < 4; index++)
            {
                pad = io.Read(index);
                if (!pad.HasValue)
                    continue;
                slot = index;
                break;
            }
        }
        if (now >= nextProbe)
        {
            if (checkOtherSlots)
            {
                hasOtherXInputSlots = false;
                for (int index = 0; slot.HasValue && index < 4; index++)
                {
                    if (index == slot || !io.Read(index).HasValue)
                        continue;
                    hasOtherXInputSlots = true;
                    break;
                }
            }
            nextProbe = now + 500;
        }
        return pad;
    }

    private PreviewResult TryPreview(VibrationEffect request, double now, ITriggerController? triggerDevice)
    {
        StopVibration();
        if (request.ResolvedTarget == VibrationTarget.None || request.Percent <= 0)
            return PreviewResult.ZeroStrength;
        var rumble = request.ToRumble();
        if (rumble.IsZero)
            return PreviewResult.ZeroStrength;
        if (rumble.HasTriggers)
        {
            if (triggerDevice is null)
                return PreviewResult.NoController;
            previewing = StartVibration(rumble, request.Milliseconds, now, triggerDevice, preferXInputForGrips: false);
            return previewing ? PreviewResult.Started : PreviewResult.Failed;
        }
        if (slot is null && triggerDevice is null)
            return PreviewResult.NoController;
        previewing = StartVibration(rumble, request.Milliseconds, now, triggerDevice, preferXInputForGrips: slot.HasValue);
        return previewing ? PreviewResult.Started : PreviewResult.Failed;
    }

    private bool StartVibration(RumbleState rumble, int milliseconds, double now,
        ITriggerController? triggerDevice, bool preferXInputForGrips)
    {
        if (rumble.HasTriggers || (!preferXInputForGrips && triggerDevice is not null))
        {
            if (triggerDevice is null)
                return false;
            if (vibrationSlot.HasValue)
                StopVibration();
            if (!triggerDevice.SetVibration(rumble.LeftGrip, rumble.RightGrip, rumble.LeftTrigger, rumble.RightTrigger))
                return false;
            vibratingTriggerController = triggerDevice;
        }
        else
        {
            if (slot is not int owner)
                return false;
            if (vibratingTriggerController is not null)
                StopVibration();
            if (!io.SetVibration(owner, rumble.LeftGrip, rumble.RightGrip))
                return false;
            vibrationSlot = owner;
        }
        stopAt = now + milliseconds;
        return true;
    }

    public int PollDelay(double now, int defaultDelay) =>
        vibrationSlot.HasValue || vibratingTriggerController is not null
            ? Math.Min(defaultDelay, Math.Max(0, (int)Math.Ceiling(stopAt - now)))
            : defaultDelay;

    private bool Send(Focus focus, InputKind kind, int x = 0, int y = 0) =>
        io.ReleasePendingInput() && io.StillForeground(focus) && io.Send(kind, x, y);

    public void Stop()
    {
        if (stopped)
            return;
        stopped = true;
        ClearMapping();
    }

    public void ClearMapping()
    {
        mapping.Reset();
        StopVibration();
        io.ReleasePendingInput();
        io.SetHeldKeys();
        io.SetHeldMouse();
    }

    private void StopVibration()
    {
        var trigger = vibratingTriggerController;
        var grip = vibrationSlot;
        vibratingTriggerController = null;
        vibrationSlot = null;
        previewing = false;
        if (grip is int owner)
            io.SetVibration(owner, 0, 0);
        trigger?.SetVibration(0, 0, 0, 0);
    }
}

public sealed class SingleInstance : IDisposable
{
    private readonly Mutex mutex;

    public SingleInstance(string name)
    {
        mutex = new Mutex(true, name, out var acquired);
        Acquired = acquired;
    }

    public bool Acquired { get; }

    public void Dispose()
    {
        if (Acquired)
            mutex.ReleaseMutex();
        mutex.Dispose();
    }
}
