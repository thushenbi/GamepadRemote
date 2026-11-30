using KindleController.Core;

namespace KindleController;

internal sealed class WindowDetector : IDisposable
{
    private const uint ForegroundEvent = 3;
    private readonly Native.WinEventProc callback;
    private readonly nint hook;
    private long focusVersion;

    public WindowDetector(LocalLog log)
    {
        callback = (_, _, _, _, _, _, _) => Interlocked.Increment(ref focusVersion);
        hook = Native.SetWinEventHook(ForegroundEvent, ForegroundEvent, 0, callback, 0, 0, 0);
        if (hook == 0)
            log.Limited("无法订阅前台窗口事件，改用轮询识别");
    }

    public Focus? Foreground()
    {
        long version = Interlocked.Read(ref focusVersion);
        nint hwnd = Native.GetForegroundWindow();
        // Mapping must not operate this application's settings or shortcut recorder.
        if (hwnd == 0 || Native.GetWindowThreadProcessId(hwnd, out var pid) == 0 ||
            pid == Environment.ProcessId || version != Interlocked.Read(ref focusVersion))
            return null;
        return new(hwnd, pid, version);
    }

    public bool IsCurrent(Focus focus) => Foreground() == focus;

    public void Dispose()
    {
        if (hook != 0)
            Native.UnhookWinEvent(hook);
        GC.KeepAlive(callback);
    }
}
