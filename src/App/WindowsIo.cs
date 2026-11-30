using System.Runtime.InteropServices;
using KindleController.Core;
using Shortcut = KindleController.Core.Shortcut;

namespace KindleController;

internal sealed class WindowsIo(WindowDetector windows, LocalLog log) : IControllerIo, IDisposable
{
    private static readonly int InputSize = Marshal.SizeOf<Native.Input>();
    private readonly Lazy<GameInputGamepads?> gameInput = new(() => GameInputGamepads.Open(log));
    private Native.Input[]? pendingRelease;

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
            return new((Buttons)state.Buttons, state.LT, state.RT, state.LX, state.LY, state.RY);
        if (result != 1167)
            log.Limited($"XInputGetState 返回 {result}");
        return null;
    }

    public bool Send(InputKind kind, int x, int y)
    {
        Native.Input[] events = kind switch
        {
            InputKind.Next => [Key(0x27, false), Key(0x27, true)],
            InputKind.Previous => [Key(0x25, false), Key(0x25, true)],
            InputKind.Click => [Mouse(0x0002), Mouse(0x0004)],
            InputKind.Move => [Mouse(0x0001, x, y)],
            InputKind.Wheel => [Mouse(0x0800, wheel: x * 120)],
            _ => throw new ArgumentOutOfRangeException(nameof(kind))
        };
        return SendBatch(events);
    }

    public bool SendShortcut(Shortcut shortcut) => SendBatch(ShortcutEvents(shortcut));

    internal static Native.Input[] ShortcutEvents(Shortcut shortcut)
    {
        var keys = new List<ushort>(4);
        if ((shortcut.Modifiers & Modifiers.Control) != 0)
            keys.Add(0xA2); // Left Control
        if ((shortcut.Modifiers & Modifiers.Alt) != 0)
            keys.Add(0xA4); // Left Alt
        if ((shortcut.Modifiers & Modifiers.Shift) != 0)
            keys.Add(0xA0); // Left Shift
        keys.Add(shortcut.Key);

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

    public bool SetVibration(int slot, ushort strength)
    {
        var vibration = new Native.Vibration { Left = strength, Right = strength };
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
        return new() { Type = 1, Data = new() { Keyboard = new() { Key = key, Flags = flags } } };
    }

    private static Native.Input Mouse(uint flags, int x = 0, int y = 0, int wheel = 0) =>
        new() { Data = new() { Mouse = new() { Flags = flags, X = x, Y = y, Wheel = wheel } } };
}

