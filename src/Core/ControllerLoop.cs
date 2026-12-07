namespace KindleController.Core;

public readonly record struct Focus(nint Window, uint Process, long Version);
public readonly record struct LoopStatus(int? Slot, bool Foreground, bool Counting, bool Exit = false,
    bool TriggerConnected = false, PreviewResult Preview = PreviewResult.None);
public readonly record struct VibrationEffect(VibrationMode Mode, Buttons Triggers, int Percent, int Milliseconds);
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
    bool SetVibration(int slot, ushort strength);
}

public interface ITriggerController
{
    Pad? Read();
    bool SetVibration(ushort left, ushort right);
}

public sealed class ControllerLoop(IControllerIo io)
{
    private readonly Mapping mapping = new();
    private Focus? lastFocus;
    private Guid? lastPreset;
    private VibrationMode lastMode;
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
        if (lastFocus != focus || lastPreset != settings.ActivePreset || lastMode != settings.VibrationMode)
        {
            ClearMapping();
            nextProbe = now;
            lastFocus = focus;
            lastPreset = settings.ActivePreset;
            lastMode = settings.VibrationMode;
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

        bool useTriggerMode = settings.VibrationMode == VibrationMode.Triggers;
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

        Buttons vibrationTriggers = 0;
        if (actions.Page != Page.None && Send(target, actions.Page == Page.Next ? InputKind.Next : InputKind.Previous))
            vibrationTriggers = actions.PageVibrationTriggers;
        if (actions.Click)
            Send(target, InputKind.Click);
        if (actions.Shortcuts is { } shortcuts)
        {
            foreach (var action in shortcuts)
            {
                if (io.ReleasePendingInput() && io.StillForeground(target) && io.SendShortcut(action.Shortcut))
                    vibrationTriggers |= action.VibrationTriggers;
            }
        }

        if (vibrationTriggers != 0 && settings.VibrationPercent > 0 && io.StillForeground(target))
        {
            var effect = new VibrationEffect(settings.VibrationMode, vibrationTriggers,
                settings.VibrationPercent, settings.VibrationMilliseconds);
            StartVibration(effect, now, triggerDevice);
        }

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
        if (request.Mode == VibrationMode.Grips ? slot is null : triggerDevice is null)
            return PreviewResult.NoController;
        if (request.Percent == 0)
            return PreviewResult.ZeroStrength;
        previewing = StartVibration(request, now, triggerDevice);
        return previewing ? PreviewResult.Started : PreviewResult.Failed;
    }

    private bool StartVibration(VibrationEffect request, double now, ITriggerController? triggerDevice)
    {
        ushort strength = (ushort)Math.Round(ushort.MaxValue * request.Percent / 100d);
        if (request.Mode == VibrationMode.Triggers)
        {
            ushort left = (request.Triggers & Buttons.LT) != 0 ? strength : (ushort)0;
            ushort right = (request.Triggers & Buttons.RT) != 0 ? strength : (ushort)0;
            if (triggerDevice is null || !triggerDevice.SetVibration(left, right))
                return false;
            vibratingTriggerController = triggerDevice;
        }
        else
        {
            if (slot is not int owner || !io.SetVibration(owner, strength))
                return false;
            vibrationSlot = owner;
        }
        stopAt = now + request.Milliseconds;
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
            io.SetVibration(owner, 0);
        trigger?.SetVibration(0, 0);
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
