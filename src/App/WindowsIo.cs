using System.Runtime.InteropServices;
using KindleController.Core;
using Shortcut = KindleController.Core.Shortcut;

namespace KindleController;

internal sealed class WindowsIo(WindowDetector windows, LocalLog log) : IControllerIo, IDisposable
{
    private static readonly int InputSize = Marshal.SizeOf<Native.Input>();
    private static readonly (ushort Key, ushort Scan)[] ArrowCodes =
    [
        (0x25, 0x4B), (0x26, 0x48), (0x27, 0x4D), (0x28, 0x50)
    ];
    private readonly Lazy<GameInputGamepads?> gameInput = new(() => GameInputGamepads.Open(log));
    private Native.Input[]? pendingRelease;
    private readonly List<ushort> heldKeys = [];
    private MouseButtonFlags heldMouse;

    public Focus? Foreground() => windows.Foreground();
    public bool StillForeground(Focus focus) => windows.IsCurrent(focus);

    public ITriggerController? FindTriggerController() => gameInput.Value?.Find();

    public string DescribeGameInput() => gameInput.Value?.Describe() ?? "接口不可用";

    public void Dispose()
    {
        if (gameInput.IsValueCreated)
            gameInput.Value?.Dispose();
    }

    public Pad? Read(int slot)
    {
        uint result = Native.XInputGetState((uint)slot, out var state);
        if (result == 0)
            return new((Buttons)state.Buttons, state.LT, state.RT, state.LX, state.LY, state.RY, state.RX);
        if (result != 1167)
            log.Limited($"XInputGetState 返回 {result}");
        return null;
    }

    public bool Send(InputKind kind, int x, int y)
    {
        if (kind is InputKind.Next or InputKind.Previous)
            return SendShortcut(new Shortcut(kind == InputKind.Next ? (ushort)0x27 : (ushort)0x25));

        Native.Input[] events = kind switch
        {
            InputKind.Click => [Mouse(0x0002), Mouse(0x0004)],
            InputKind.RightClick => [Mouse(0x0008), Mouse(0x0010)],
            InputKind.MiddleClick => [Mouse(0x0020), Mouse(0x0040)],
            InputKind.Move => [Mouse(0x0001, x, y)],
            InputKind.Wheel => [Mouse(0x0800, wheel: x * 120)],
            _ => throw new ArgumentOutOfRangeException(nameof(kind))
        };
        return SendBatch(events);
    }

    public bool SendShortcut(Shortcut shortcut)
    {
        var keys = shortcut.OutputKeys();
        if (heldKeys.Contains(keys[^1]))
            return false;
        return SendBatch(ShortcutEvents(keys.Where(key => !heldKeys.Contains(key)).ToArray()));
    }

    public bool SetHeldKeys(IReadOnlyList<ushort>? keys = null, IReadOnlySet<ushort>? repeats = null)
    {
        if (heldKeys.Count == 0 && keys is null)
            return true;

        var desired = keys ?? [];

        var releasing = heldKeys.AsEnumerable().Reverse().Where(key => !desired.Contains(key)).ToArray();
        if (releasing.Length != 0)
        {
            int sent = (int)Write(releasing.Select(key => HeldKey(key, release: true)).ToArray());
            for (int i = 0; i < sent; i++)
                heldKeys.Remove(releasing[i]);
            if (sent != releasing.Length)
                return false;
        }

        var pressing = desired.Where(key => !heldKeys.Contains(key)).Distinct().ToArray();
        if (pressing.Length != 0)
        {
            int pressed = (int)Write(pressing.Select(key => HeldKey(key, release: false)).ToArray());
            heldKeys.AddRange(pressing.AsSpan(0, pressed));
            if (pressed != pressing.Length)
                return false;
        }
        if (repeats is null)
            return true;
        var repeated = repeats.Where(key => heldKeys.Contains(key) && !pressing.Contains(key))
            .Select(key => HeldKey(key, release: false)).ToArray();
        return repeated.Length == 0 || Write(repeated) == repeated.Length;
    }

    public bool SetHeldMouse(MouseButtonFlags buttons = MouseButtonFlags.None)
    {
        if (heldMouse == buttons)
            return true;
        var releasing = heldMouse & ~buttons;
        if (releasing != MouseButtonFlags.None)
        {
            var events = new List<Native.Input>(3);
            var releasedFlags = new List<MouseButtonFlags>(3);
            if ((releasing & MouseButtonFlags.Left) != 0) { events.Add(Mouse(0x0004)); releasedFlags.Add(MouseButtonFlags.Left); }
            if ((releasing & MouseButtonFlags.Right) != 0) { events.Add(Mouse(0x0010)); releasedFlags.Add(MouseButtonFlags.Right); }
            if ((releasing & MouseButtonFlags.Middle) != 0) { events.Add(Mouse(0x0040)); releasedFlags.Add(MouseButtonFlags.Middle); }
            int sent = (int)Write(events.ToArray());
            for (int i = 0; i < sent; i++)
                heldMouse &= ~releasedFlags[i];
            if (sent != events.Count)
                return false;
        }
        var pressing = buttons & ~heldMouse;
        if (pressing != MouseButtonFlags.None)
        {
            var events = new List<Native.Input>(3);
            var pressedFlags = new List<MouseButtonFlags>(3);
            if ((pressing & MouseButtonFlags.Left) != 0) { events.Add(Mouse(0x0002)); pressedFlags.Add(MouseButtonFlags.Left); }
            if ((pressing & MouseButtonFlags.Right) != 0) { events.Add(Mouse(0x0008)); pressedFlags.Add(MouseButtonFlags.Right); }
            if ((pressing & MouseButtonFlags.Middle) != 0) { events.Add(Mouse(0x0020)); pressedFlags.Add(MouseButtonFlags.Middle); }
            int sent = (int)Write(events.ToArray());
            for (int i = 0; i < sent; i++)
                heldMouse |= pressedFlags[i];
            if (sent != events.Count)
                return false;
        }
        return true;
    }

    private static Native.Input HeldKey(ushort key, bool release)
    {
        foreach (var (arrow, scan) in ArrowCodes)
            if (key == arrow)
                return new() { Type = 1, Data = new() { Keyboard = new() { Scan = scan, Flags = release ? 0xBu : 0x9u } } };
        return Key(key, release);
    }

    internal static Native.Input[] ShortcutEvents(Shortcut shortcut) => ShortcutEvents(shortcut.OutputKeys());

    private static Native.Input[] ShortcutEvents(IReadOnlyList<ushort> keys)
    {
        var events = new Native.Input[keys.Count * 2];
        for (int i = 0; i < keys.Count; i++)
        {
            events[i] = Key(keys[i], false);
            events[events.Length - 1 - i] = Key(keys[i], true);
        }
        return events;
    }

    private bool SendBatch(Native.Input[] events)
    {
        int sent = (int)Write(events);
        if (sent == events.Length)
            return true;

        pendingRelease = RemainingReleases(events, sent);
        if (pendingRelease is not null)
            ReleasePendingInput();
        return false;
    }

    // Batches contain one motion event or a press sequence followed by its releases in reverse order.
    internal static Native.Input[]? RemainingReleases(Native.Input[] events, int sent) =>
        sent > 0 && sent < events.Length
            ? events[Math.Max(sent, events.Length - sent)..] : null;

    public bool ReleasePendingInput()
    {
        if (pendingRelease is null)
            return true;
        int sent = (int)Write(pendingRelease);
        if (sent == 0)
            return false;
        pendingRelease = sent == pendingRelease.Length ? null : pendingRelease[sent..];
        return pendingRelease is null;
    }

    public bool SetVibration(int slot, ushort left, ushort right)
    {
        var vibration = new Native.Vibration { Left = left, Right = right };
        uint result = Native.XInputSetState((uint)slot, ref vibration);
        if (result != 0)
            log.Limited($"XInputSetState 返回 {result}");
        return result == 0;
    }

    private uint Write(Native.Input[] events)
    {
        uint sent = Native.SendInput((uint)events.Length, events, InputSize);
        if (sent != events.Length)
            log.Limited($"SendInput 只发送了 {sent}/{events.Length} 个事件，错误码 {Marshal.GetLastWin32Error()}");
        return sent;
    }

    private static Native.Input Key(ushort key, bool release)
    {
        bool extended = key is >= 0x21 and <= 0x28 or 0x2C or 0x2D or 0x2E or
            0x5B or 0x5C or 0x5D or 0x6F or 0x90 or 0xA3 or 0xA5;
        uint flags = (extended ? 1u : 0u) | (release ? 2u : 0u);
        ushort scan = (ushort)(Native.MapVirtualKey(key, 0) & 0xFF);
        return new() { Type = 1, Data = new() { Keyboard = new() { Key = key, Scan = scan, Flags = flags } } };
    }

    private static Native.Input Mouse(uint flags, int x = 0, int y = 0, int wheel = 0) =>
        new() { Data = new() { Mouse = new() { Flags = flags, X = x, Y = y, Wheel = wheel } } };
}

