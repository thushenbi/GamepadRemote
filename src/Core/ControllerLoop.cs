namespace KindleController.Core;

public readonly record struct Focus(nint Window, uint Process, long Version);
public readonly record struct LoopStatus(int? Slot, bool Foreground, bool Counting, bool Exit = false);
public enum InputKind { Previous, Next, Click, Move, Wheel }

public interface IControllerIo
{
    Focus? Foreground();
    bool StillForeground(Focus focus);
    Pad? Read(int slot);
    bool Send(InputKind kind, int x = 0, int y = 0);
    bool SendShortcut(Shortcut shortcut);
    bool ReleasePendingInput();
    bool SetVibration(int slot, ushort strength);
}

public sealed class ControllerLoop(IControllerIo io)
{
    private readonly Mapping mapping = new();
    private Focus? lastFocus;
    private int lastPreset;
    private int? slot;
    private int? vibrationSlot;
    private double stopAt, nextProbe;
    private bool stopped;

    public LoopStatus Tick(Preferences settings, double now, bool suspended, bool editingBindings = false)
    {
        if (stopped)
            return new(null, false, false, true);

        // A short SendInput write can leave a button down. Retry the release
        // before accepting any more mapped actions.
        bool inputReady = io.ReleasePendingInput();
        var focus = suspended || editingBindings ? null : io.Foreground();
        if (lastFocus != focus || lastPreset != settings.ActivePreset)
        {
            ClearMapping();
            nextProbe = now;
            lastFocus = focus;
            lastPreset = settings.ActivePreset;
        }

        if (suspended)
        {
            slot = null;
            return new(null, false, false);
        }

        Pad? pad = null;
        if (slot is int active && (focus.HasValue || now >= nextProbe))
        {
            pad = io.Read(active);
            if (!pad.HasValue)
            {
                ClearMapping();
                slot = null;
                nextProbe = now;
            }
        }

        if (slot is null && now >= nextProbe)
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

        if (focus is not Focus target || pad is not Pad state || slot is not int controller)
            return new(slot, focus.HasValue, false);

        var actions = mapping.Step(state, true, settings.Enabled && inputReady, now, settings);
        if (actions.Counting || !settings.Enabled || !inputReady || now >= stopAt)
            StopVibration();

        if (actions.Exit && io.StillForeground(target))
        {
            Stop();
            return new(slot, true, false, true);
        }

        bool vibrate = actions.Page != Page.None &&
            Send(target, actions.Page == Page.Next ? InputKind.Next : InputKind.Previous) && actions.VibratePage;
        if (actions.Click)
            Send(target, InputKind.Click);
        if (actions.Shortcuts is { } shortcuts)
        {
            foreach (var action in shortcuts)
            {
                if (io.ReleasePendingInput() && io.StillForeground(target))
                    vibrate |= io.SendShortcut(action.Shortcut) && action.Vibrate;
            }
        }

        if (vibrate && settings.VibrationPercent > 0 && io.StillForeground(target))
        {
            var strength = (ushort)Math.Round(ushort.MaxValue * settings.VibrationPercent / 100d);
            if (io.SetVibration(controller, strength))
            {
                vibrationSlot = controller;
                stopAt = now + settings.VibrationMilliseconds;
            }
        }

        if (actions.X != 0 || actions.Y != 0)
            Send(target, InputKind.Move, actions.X, actions.Y);
        if (actions.Wheel != 0)
            Send(target, InputKind.Wheel, actions.Wheel);

        if (!io.StillForeground(target))
        {
            ClearMapping();
            lastFocus = null;
            return new(slot, false, false);
        }

        return new(slot, true, actions.Counting);
    }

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
    }

    private void StopVibration()
    {
        if (vibrationSlot is not int owner)
            return;
        vibrationSlot = null;
        io.SetVibration(owner, 0);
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
