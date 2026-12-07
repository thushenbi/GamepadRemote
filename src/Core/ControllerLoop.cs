namespace KindleController.Core;

public readonly record struct Focus(nint Window, uint Process, long Version);
public readonly record struct LoopStatus(int? Slot, bool Foreground, bool Counting, bool Exit = false,
    bool TriggerConnected = false, PreviewResult Preview = PreviewResult.None);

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
public enum InputKind { Previous, Next, Click, Move, Wheel }

public interface IControllerIo
{
    Focus? Foreground();
    bool StillForeground(Focus focus);
    Pad? Read(int slot);
    ITriggerController? FindTriggerController();
    bool Send(InputKind kind, int x = 0, int y = 0);
    bool SendShortcut(Shortcut shortcut);
    bool ReleasePendingInput();
    bool SetArrowKeys(ArrowKeys arrows);
    bool SetVibration(int slot, ushort left, ushort right);
}

public interface ITriggerController
{
    Pad? Read();
    bool SetVibration(ushort leftGrip, ushort rightGrip, ushort leftTrigger, ushort rightTrigger);
}

public sealed class ControllerLoop(IControllerIo io)
{
    private readonly Mapping mapping = new();
    private Focus? lastFocus;
    private Guid? lastPreset;
    private VibrationMode lastMode;
    private bool lastNeedsTriggers;
    private int? slot;
    private ITriggerController? mappedTriggerController, vibratingTriggerController;
    private int? vibrationSlot;
    private double stopAt, nextProbe;
    private bool stopped, previewing;

    public LoopStatus Tick(Preferences settings, double now, bool suspended, bool editingBindings = false,
        bool allowPreview = false, VibrationEffect? preview = null)
    {
        if (stopped)
            return new(null, false, false, true);

        // A short SendInput write can leave a button down. Retry the release
        // before accepting any more mapped actions.
        bool inputReady = io.ReleasePendingInput();
        var focus = suspended || editingBindings ? null : io.Foreground();
        bool useTriggerMode = settings.CurrentPreset?.NeedsTriggerController(settings.VibrationMode)
            ?? settings.VibrationMode == VibrationMode.Triggers;
        if (lastFocus != focus || lastPreset != settings.ActivePreset ||
            lastMode != settings.VibrationMode || lastNeedsTriggers != useTriggerMode)
        {
            ClearMapping();
            nextProbe = now;
            lastFocus = focus;
            lastPreset = settings.ActivePreset;
            lastMode = settings.VibrationMode;
            lastNeedsTriggers = useTriggerMode;
        }

        if (suspended)
        {
            io.SetArrowKeys(ArrowKeys.None);
            StopVibration();
            slot = null;
            mappedTriggerController = null;
            return new(null, false, false);
        }

        bool canPreview = allowPreview && !editingBindings && focus is null;
        if ((previewing && !canPreview) || now >= stopAt)
            StopVibration();

        var triggerController = useTriggerMode || canPreview ? io.FindTriggerController() : null;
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

        Pad? gripPad = triggerDevice is null || canPreview
            ? ReadGrip(now, focus.HasValue, canPreview && preview.HasValue) : null;
        Pad? pad = triggerDevice is null ? gripPad : triggerPad;
        var previewResult = canPreview && preview is { } request
            ? TryPreview(request, now, triggerPad.HasValue ? triggerController : null) : PreviewResult.None;

        LoopStatus Status(bool counting = false, bool exit = false, bool? foreground = null) =>
            new(slot, foreground ?? focus.HasValue, counting, exit, triggerPad.HasValue, previewResult);

        if (focus is not Focus target || pad is not Pad state)
        {
            io.SetArrowKeys(ArrowKeys.None);
            return Status();
        }

        var actions = mapping.Step(state, true, settings.Enabled && inputReady, now, settings);
        if (actions.Counting || !settings.Enabled || !inputReady)
            StopVibration();

        if (actions.Exit && io.StillForeground(target))
        {
            Stop();
            return Status(exit: true);
        }

        var arrows = actions.Arrows;
        if (arrows != ArrowKeys.None && !io.StillForeground(target))
            arrows = ArrowKeys.None;
        if (!io.SetArrowKeys(arrows))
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

        if (actions.Page != Page.None && Send(target, actions.Page == Page.Next ? InputKind.Next : InputKind.Previous))
            AccumulateAll(actions.PageVibrations);
        if (actions.Click && Send(target, InputKind.Click))
            AccumulateAll(actions.ClickVibrations);
        if (actions.Shortcuts is { } shortcuts)
        {
            foreach (var action in shortcuts)
            {
                if (io.ReleasePendingInput() && io.StillForeground(target) && io.SendShortcut(action.Shortcut))
                    Accumulate(action.Source, action.Vibration);
            }
        }

        if (!rumble.IsZero && io.StillForeground(target))
            StartVibration(rumble, durationMs, now, triggerDevice, preferXInputForGrips: triggerDevice is null);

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

    private Pad? ReadGrip(double now, bool focused, bool forceProbe)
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
            nextProbe = now + 500;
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
            if (triggerDevice is null ||
                !triggerDevice.SetVibration(rumble.LeftGrip, rumble.RightGrip, rumble.LeftTrigger, rumble.RightTrigger))
                return false;
            if (vibrationSlot is int oldGrip)
            {
                io.SetVibration(oldGrip, 0, 0);
                vibrationSlot = null;
            }
            vibratingTriggerController = triggerDevice;
        }
        else
        {
            if (slot is not int owner || !io.SetVibration(owner, rumble.LeftGrip, rumble.RightGrip))
                return false;
            if (vibratingTriggerController is { } oldTrigger)
            {
                oldTrigger.SetVibration(0, 0, 0, 0);
                vibratingTriggerController = null;
            }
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
        io.SetArrowKeys(ArrowKeys.None);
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
