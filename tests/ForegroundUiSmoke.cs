using System.Diagnostics;
using System.Runtime.InteropServices;
using KindleController;
using KindleController.Core;
using Binding = KindleController.Core.Binding;
using Shortcut = KindleController.Core.Shortcut;

internal static class ForegroundUiSmoke
{
    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetForegroundWindow(nint hwnd);

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int key);

    public static int Run()
    {
        var log = new LocalLog(Path.Combine(AppContext.BaseDirectory, "probe"));
        using var windows = new WindowDetector(log);
        using var windowsIo = new WindowsIo(windows, log);
        var io = new TestInput(windowsIo);
        var loop = new ControllerLoop(io);
        var settings = new Preferences { ActivePreset = MappingPreset.Defaults[1].Id };
        var arrows = settings.CurrentPreset! with { Bindings = settings.CurrentPreset!.Bindings
            .Add(Buttons.LeftStickUp, Binding.Key(0x26, trigger: KeyTrigger.Repeat))
            .Add(Buttons.LeftStickRight, Binding.Key(0x27, trigger: KeyTrigger.Repeat)) };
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
            settings = settings with { Presets = settings.Presets.SetItem(1, arrows) };
            Tick(default);
            var diagonal = new Pad(0, LX: 24000, LY: 24000);
            Tick(diagonal);
            Tick(diagonal, 1000);
            int[] keys = Enumerable.Range(0, 4).Select(_ => int.Parse(ReadLine(first))).Order().ToArray();
            if (!keys.SequenceEqual([0x26, 0x26, 0x27, 0x27]) || GetAsyncKeyState(0x26) >= 0 || GetAsyncKeyState(0x27) >= 0)
                throw new InvalidOperationException("斜推左摇杆时方向上键、方向右键未同时保持按下");
            Tick(default);
            if (GetAsyncKeyState(0x26) < 0 || GetAsyncKeyState(0x27) < 0)
                throw new InvalidOperationException("左摇杆回中后方向键未释放");

            var heldShortcut = new Binding(BindingAction.Keyboard, new(0, Keys: [0xA3, 0x76]), Trigger: KeyTrigger.Hold);
            settings = settings with { Presets = settings.Presets.SetItem(1, arrows with
            {
                Bindings = arrows.Bindings.SetItem(Buttons.X, heldShortcut)
                    .SetItem(Buttons.Y, Binding.Key(0xA3, trigger: KeyTrigger.Hold))
            }) };
            loop.ClearMapping();
            Tick(default);
            Tick(new Pad(Buttons.X));
            Tick(new Pad(Buttons.X | Buttons.Y));
            if (GetAsyncKeyState(0xA3) >= 0 || GetAsyncKeyState(0x76) >= 0 || GetAsyncKeyState(0xA2) < 0)
                throw new InvalidOperationException("组合键未保持右 Ctrl 和 F7");
            Tick(new Pad(Buttons.Y));
            if (GetAsyncKeyState(0xA3) >= 0 || GetAsyncKeyState(0x76) < 0)
                throw new InvalidOperationException("松开组合键时错误释放了另一映射仍依赖的右 Ctrl");
            Tick(default);
            if (GetAsyncKeyState(0xA3) < 0)
                throw new InvalidOperationException("松开最后一个手柄键后右 Ctrl 未释放");

            settings = new Preferences { ActivePreset = MappingPreset.Defaults[1].Id };
            using var second = StartReceiver("手柄前台测试 B");
            try
            {
                CheckReceiver(second);
                var preset = settings.CurrentPreset!;
                settings = settings with { Presets = settings.Presets.SetItem(1, preset with
                {
                    Bindings = preset.Bindings.SetItem(Buttons.LT, Binding.Key(0x75, trigger: KeyTrigger.Repeat))
                }) };
                loop.ClearMapping();
                Tick(default);
                var trigger = new Pad(0, LT: 200);
                Tick(trigger);
                Tick(trigger, 300);
                int[] repeated = [int.Parse(ReadLine(second)), int.Parse(ReadLine(second))];
                if (!repeated.SequenceEqual([0x75, 0x75]) || GetAsyncKeyState(0x75) >= 0)
                    throw new InvalidOperationException("扳机连发未重复发送 F6 并保持按下");
                Tick(default);
                if (GetAsyncKeyState(0x75) < 0)
                    throw new InvalidOperationException("松开扳机后连发键未释放");
            }
            finally { CloseReceiver(second); }
        }
        finally
        {
            loop.Stop();
            CloseReceiver(first);
        }
        Console.WriteLine("通过  Windows 前台按键、摇杆和扳机连发、重叠组合键保持与释放");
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
        public bool SetHeldKeys(IReadOnlyList<ushort>? keys = null, IReadOnlySet<ushort>? repeats = null) =>
            io.SetHeldKeys(keys, repeats);
        public bool SetHeldMouse(MouseButtonFlags buttons = MouseButtonFlags.None) =>
            io.SetHeldMouse(buttons);
        public bool SetVibration(int slot, ushort left, ushort right) => true;
        public ITriggerController? FindTriggerController() => null;
        public bool SendShortcut(Shortcut shortcut)
        {
            Sent++;
            return io.SendShortcut(shortcut);
        }
    }
}
