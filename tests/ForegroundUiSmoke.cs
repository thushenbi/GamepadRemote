using System.Diagnostics;
using System.Runtime.InteropServices;
using KindleController;
using KindleController.Core;
using Shortcut = KindleController.Core.Shortcut;

internal static class ForegroundUiSmoke
{
    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetForegroundWindow(nint hwnd);

    public static int Run()
    {
        var log = new LocalLog(Path.Combine(AppContext.BaseDirectory, "probe"));
        using var windows = new WindowDetector(log);
        using var windowsIo = new WindowsIo(windows, log);
        var io = new TestInput(windowsIo);
        var loop = new ControllerLoop(io);
        var settings = new Preferences { ActivePreset = 2 };
        double time = 0;
        var held = new Pad(Buttons.A | Buttons.B, LT: 200, RT: 200);

        void Tick(Pad pad, int elapsed = 10)
        {
            io.Pad = pad;
            time += elapsed;
            if (!loop.Tick(settings, time, suspended: false).Foreground)
                throw new InvalidOperationException("测试窗口已失去前台焦点");
        }

        void CheckReceiver(Process receiver)
        {
            var handle = (nint)long.Parse(ReadLine(receiver));
            SetForegroundWindow(handle);
            if (!SpinWait.SpinUntil(() =>
            {
                Application.DoEvents();
                return windows.Foreground() is { } focus && focus.Window == handle && focus.Process == receiver.Id;
            }, TimeSpan.FromSeconds(3)))
                throw new InvalidOperationException("无法激活测试窗口");

            io.Recipient = handle;
            int before = io.Sent;
            Tick(held);
            if (io.Sent != before)
                throw new InvalidOperationException("切换前台时仍按住的按键被误发");
            Tick(default);
            Tick(held);
            Tick(held, 1000);
            int[] keys = Enumerable.Range(0, 4).Select(_ => int.Parse(ReadLine(receiver))).Order().ToArray();
            if (io.Sent != before + 4 || !keys.SequenceEqual([0x25, 0x27, 0x30, 0x31]))
                throw new InvalidOperationException("前台应用未恰好收到方向左键、方向右键、0 和 1");
        }

        using var first = StartReceiver("手柄前台测试 A");
        try
        {
            CheckReceiver(first);
            using var second = StartReceiver("手柄前台测试 B");
            try { CheckReceiver(second); }
            finally { CloseReceiver(second); }
        }
        finally
        {
            CloseReceiver(first);
        }
        Console.WriteLine("通过  两个独立的 Windows 前台进程各收到四个正确按键，切换和长按均无重复");
        return 0;
    }

    public static int Receive(string title)
    {
        using var form = new Form { Text = title, StartPosition = FormStartPosition.CenterScreen };
        var input = new TextBox { Dock = DockStyle.Fill, Multiline = true };
        form.Controls.Add(input);
        input.KeyDown += (_, e) => Console.WriteLine((int)e.KeyCode);
        form.Shown += (_, _) => Console.WriteLine((long)form.Handle);
        Application.Run(form);
        return 0;
    }

    private static Process StartReceiver(string title)
    {
        var start = new ProcessStartInfo(Environment.ProcessPath!)
        {
            UseShellExecute = false, RedirectStandardOutput = true, CreateNoWindow = true
        };
        if (Path.GetFileNameWithoutExtension(start.FileName).Equals("dotnet", StringComparison.OrdinalIgnoreCase))
            start.ArgumentList.Add(typeof(ForegroundUiSmoke).Assembly.Location);
        start.ArgumentList.Add("--key-receiver");
        start.ArgumentList.Add(title);
        return Process.Start(start)!;
    }

    private static string ReadLine(Process receiver) =>
        receiver.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(4)).GetAwaiter().GetResult() ??
        throw new InvalidOperationException("按键接收窗口提前关闭");

    private static void CloseReceiver(Process receiver)
    {
        receiver.CloseMainWindow();
        if (!receiver.WaitForExit(2000))
            receiver.Kill();
    }

    private sealed class TestInput(WindowsIo io) : IControllerIo
    {
        public Pad Pad;
        public nint Recipient;
        public int Sent;
        public Focus? Foreground() => io.Foreground() is { } focus && focus.Window == Recipient ? focus : null;
        public bool StillForeground(Focus focus) => io.StillForeground(focus);
        public Pad? Read(int slot) => slot == 0 ? Pad : null;
        public bool Send(InputKind kind, int x, int y) => throw new InvalidOperationException();
        public bool ReleasePendingInput() => io.ReleasePendingInput();
        public bool SetVibration(int slot, ushort strength) => true;
        public ITriggerController? FindTriggerController() => null;
        public bool SendShortcut(Shortcut shortcut)
        {
            Sent++;
            return io.SendShortcut(shortcut);
        }
    }
}
