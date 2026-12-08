using System.Runtime.InteropServices;
using System.Text.Json;
using KindleController;
using KindleController.Core;
using Binding = KindleController.Core.Binding;
using Shortcut = KindleController.Core.Shortcut;

internal static class Tests
{
    private const Buttons Chord = Buttons.LB | Buttons.RB | Buttons.Menu;
    private static readonly Preferences Defaults = new();

    [STAThread]
    private static int Main(string[] args)
    {
        if (args is ["--probe"])
            return Probe();
        if (args is ["--preset-ui"])
            return PresetUiSmoke.Run();
        if (args is ["--snapshot-ui", var outDir])
            return PresetUiSmoke.Snapshot(outDir);
        if (args is ["--foreground-ui"])
            return ForegroundUiSmoke.Run();
        if (args is ["--key-receiver", var title])
            return ForegroundUiSmoke.Receive(title);
        (string Name, Action Run)[] cases =
        [
            ("RT、LT、A、B 各翻一页并映射到正确方向", PageDirections),
            ("四个翻页键长按时均不重复", HeldPages),
            ("扳机达到阈值才触发，回落至释放阈值才重新接收", TriggerHysteresis),
            ("重叠翻页只出一页，反向同时按下时忽略", ConcurrentPages),
            ("Kindle 和 Lightroom 的扳机分别只启动一次震动且按时停止", VibrationDuration),
            ("Kindle 和 Lightroom 的 A、B 键不控制马达", ButtonsNeverVibrate),
            ("快速翻页更新震动截止时间", RapidVibration),
            ("双扳机与多马达组合震动随成功动作触发并按时停止", TriggerOnlyVibration),
            ("更换设备或模式后只清理原马达并等待新按键", TriggerDeviceSwitch),
            ("试震使用临时参数且不会发送键鼠输入", PreviewVibration),
            ("设置窗口和其他前台应用均可用手柄按键触发同一震动配置", VibrationAcrossFocus),
            ("扳机模式保留 XInput 键鼠映射并处理试震不可用", TriggerFallback),
            ("无线手柄缺少 GameInput 槽位编号时，仍可用唯一的 XInput 手柄触发扳机", WirelessTriggerWithoutSlot),
            ("任意键支持 4 马达任意多选组合及跟随全局自定义组合", PerButtonVibrationModes),
            ("单键独立强度与时长可覆盖全局并持久化", PerButtonCustomStrengthAndDuration),
            ("Windows 手柄读数转换保持按键和模拟量方向", WindowsGamepadReading),
            ("左摇杆死区、斜向、速度和回中", Pointer),
            ("两根摇杆的八个方向可独立映射，斜推持续触发且回弹不会触发反方向", StickDirectionsAndRepeat),
            ("左摇杆失焦、暂停、断线、切换预设和退出时松键", ReleaseLeftStickArrows),
            ("右摇杆方向、速度和回中", Wheel),
            ("L3 单击，长按不重复", Click),
            ("失焦只发送必要的一次震动清理", FocusLoss),
            ("输出前校验前台，窗口切换丢弃动作", RecheckForeground),
            ("回焦时按键、扳机、摇杆分别等待复位", FocusRearm),
            ("暂停取消震动，恢复时等待松开", Pause),
            ("退出组合键满两秒才退出，计时期间无映射", ExitChord),
            ("提前松开组合键或失焦取消计时", ExitCancellation),
            ("没有可用前台窗口时退出组合键无效", BackgroundChord),
            ("退出清理震动并结束手柄读取", Shutdown),
            ("断开重连及多控制器选择", Reconnect),
            ("休眠停止读取，恢复时等待松开", Suspend),
            ("释放失败时暂停新输入，恢复后等待松开", PendingRelease),
            ("翻页发送失败时不发起震动", FailedPage),
            ("扳机快捷键发送失败或关闭震动时不启动马达", ShortcutVibrationSuppressed),
            ("重复启动不能拥有同一个锁，退出后可启动", Mutex),
            ("设置持久化、损坏文件和越界配置", Configuration),
            ("忽略旧窗口关联并保留按键、参数和预设选择", MigrateConfiguration),
            ("Lightroom 四键独立触发并随前台应用切换", Lightroom),
            ("录入按键时全局暂停输出，关闭后等待松开", EditingBindings),
            ("切换预设、失焦和断开后等待按键松开", PresetRearm),
            ("删除当前预设后停止输出，手动选择副本后恢复阅读映射", DeletedActivePreset),
            ("退出组合优先，独立绑定在松开时触发", BoundExitChord),
            ("组合键按下、反向释放与部分写入清理", ShortcutEvents),
            ("左右修饰键保留在组合键中并按原顺序发送", SidedKeys),
            ("按住保持在松开、切换预设、失焦、暂停、断开和退出时释放", HeldShortcuts),
            ("扳机的触发一次、按住保持和按住连发各自输出正确的按键事件", TriggerModes),
            ("鼠标右键、中键、滚轮上下及鼠标按住保持与连发", MouseActionsAndTriggers),
            ("无键鼠输出的手柄键可以单独触发一次震动", VibrationWithoutOutput),
            ("本机 x64 互操作结构大小与原生接口一致", NativeLayout)
        ];
        int failures = 0;
        foreach (var (name, run) in cases)
        {
            try
            {
                run();
                Console.WriteLine($"通过  {name}");
            }
            catch (Exception ex)
            {
                failures++;
                Console.Error.WriteLine($"失败  {name}{Environment.NewLine}{ex}");
            }
        }
        Console.WriteLine($"合计 {cases.Length} 项，通过 {cases.Length - failures} 项，失败 {failures} 项");
        return failures == 0 ? 0 : 1;
    }

    private static void PageDirections()
    {
        foreach (var (pad, page) in PageCases())
        {
            var sim = new Simulation();
            sim.Step();
            sim.Step(pad);
            Equal(page, sim.Io.Inputs.Single());
        }
    }

    private static void HeldPages()
    {
        foreach (var (pad, _) in PageCases())
        {
            var sim = new Simulation();
            sim.Step();
            sim.Step(pad);
            sim.Step(pad, 800);
            Equal(1, sim.Io.Inputs.Count);
            sim.Step();
            sim.Step(pad);
            Equal(2, sim.Io.Inputs.Count);
        }
    }

    private static (Pad Pad, InputKind Direction)[] PageCases() =>
    [
        (new(0, RT: 200), InputKind.Next), (new(0, LT: 200), InputKind.Previous),
        (new(Buttons.A), InputKind.Next), (new(Buttons.B), InputKind.Previous)
    ];

    private static void TriggerHysteresis()
    {
        var sim = new Simulation();
        sim.Step();
        sim.Step(new(0, RT: 159));
        Equal(0, sim.Io.Inputs.Count);
        sim.Step(new(0, RT: 160));
        sim.Step(new(0, RT: 101));
        sim.Step(new(0, RT: 170));
        Equal(1, sim.Io.Inputs.Count);
        sim.Step(new(0, RT: 100));
        sim.Step(new(0, RT: 160));
        Equal(2, sim.Io.Inputs.Count);
    }

    private static void ConcurrentPages()
    {
        var sim = new Simulation();
        sim.Step();
        sim.Step(new(0, LT: 200, RT: 200));
        sim.Step(new(0, LT: 200));
        Equal(0, sim.Io.Inputs.Count);
        sim.Step();
        sim.Step(new(Buttons.A, RT: 200));
        sim.Step(new(Buttons.A | Buttons.B));
        Equal(InputKind.Next, sim.Io.Inputs.Single());
        Equal(1, sim.Io.Motors.Count);
    }

    private static void VibrationDuration()
    {
        foreach (var settings in new[] { Defaults, LightroomSettings })
        foreach (var pad in new Pad[] { new(0, RT: 200), new(0, LT: 200) })
        {
            var sim = new Simulation { Settings = settings };
            sim.Step();
            sim.Step(pad);
            Equal((0, (ushort)9830, (ushort)9830), sim.Io.Motors.Single());
            sim.Step(pad, 59);
            Equal(1, sim.Io.Motors.Count);
            sim.Step(pad, 1);
            sim.Step(pad, 1000);
            Equal(2, sim.Io.Motors.Count);
            Equal((0, (ushort)0, (ushort)0), sim.Io.Motors[1]);
        }
    }

    private static void ButtonsNeverVibrate()
    {
        foreach (var settings in new[] { Defaults, LightroomSettings })
        {
            var sim = new Simulation { Settings = settings };
            sim.Step();
            sim.Step(new(Buttons.A));
            sim.Step();
            sim.Step(new(Buttons.B));
            Equal(0, sim.Io.Motors.Count);
        }
    }

    private static void ShortcutVibrationSuppressed()
    {
        var sim = new Simulation { Settings = LightroomSettings };
        sim.Io.FailedShortcut = new Shortcut(0x27);
        sim.Step();
        sim.Step(new(Buttons.A, RT: 200));
        True(sim.Io.Shortcuts.Select(shortcut => shortcut.Key).Order().SequenceEqual(new ushort[] { 0x27, 0x31 }));
        Equal(0, sim.Io.Motors.Count);
        sim.Step();
        sim.Settings = LightroomSettings with { VibrationPercent = 0 };
        sim.Step(new(0, LT: 200));
        Equal(new Shortcut(0x25), sim.Io.Shortcuts.Last());
        Equal(0, sim.Io.Motors.Count);
    }

    private static void RapidVibration()
    {
        var sim = new Simulation();
        sim.Step();
        sim.Step(new(0, RT: 200));
        sim.Step();
        sim.Step(new(0, LT: 200));
        sim.Step(new Pad(), 59);
        Equal(2, sim.Io.Motors.Count);
        sim.Step(new Pad(), 1);
        Equal(((ushort)0, (ushort)0), (sim.Io.Motors.Last().Left, sim.Io.Motors.Last().Right));
    }

    private static void TriggerOnlyVibration()
    {
        foreach (var settings in new[] { Defaults, LightroomSettings })
        {
            var sim = new Simulation { Settings = settings with { GlobalVibrationMotors = VibrationMotors.BothTriggers } };
            var device = new SimulatedTriggerController();
            sim.Io.TriggerController = device;
            sim.Step();
            sim.Step(new(0, LT: 200));
            Equal(new RumbleState(LeftTrigger: 9830, RightTrigger: 9830), device.Motors.Single());
            sim.Step(new Pad());
            sim.Step(new(0, RT: 200));
            Equal(new RumbleState(LeftTrigger: 9830, RightTrigger: 9830), device.Motors.Last());
            sim.Step(new(0, RT: 200), 59);
            Equal(2, device.Motors.Count);
            sim.Step(new(0, RT: 200), 1);
            sim.Step(new(0, RT: 200), 100);
            Equal(3, device.Motors.Count);
            Equal(RumbleState.Zero, device.Motors.Last());

            sim.Step(new Pad());
            sim.Io.SendSuccessful = false;
            sim.Step(new(0, LT: 200));
            sim.Step(new Pad());
            sim.Io.SendSuccessful = true;
            sim.Settings = sim.Settings with { VibrationPercent = 0 };
            sim.Step(new(0, RT: 200));
            Equal(3, device.Motors.Count);
            Equal(0, sim.Io.Motors.Count);
        }

        var shortcuts = new Simulation
        {
            Settings = LightroomSettings with
            {
                Presets = LightroomSettings.Presets.SetItem(1, LightroomSettings.Presets[1] with
                {
                    Bindings = LightroomSettings.Presets[1].Bindings
                        .SetItem(Buttons.LT, Binding.Key(0x25, ButtonVibration.Custom(VibrationMotors.LeftTrigger | VibrationMotors.LeftGrip)))
                        .SetItem(Buttons.RT, Binding.Key(0x27, ButtonVibration.Custom(VibrationMotors.RightTrigger)))
                })
            }
        };
        var controller = new SimulatedTriggerController();
        shortcuts.Io.TriggerController = controller;
        shortcuts.Io.FailedShortcut = new Shortcut(0x25);
        shortcuts.Step();
        shortcuts.Step(new(0, LT: 200, RT: 200));
        Equal(new RumbleState(RightTrigger: 9830), controller.Motors.Single());
    }

    private static void TriggerDeviceSwitch()
    {
        var sim = new Simulation { Settings = Defaults with { GlobalVibrationMotors = VibrationMotors.BothTriggers } };
        var original = new SimulatedTriggerController();
        sim.Io.TriggerController = original;
        sim.Step();
        sim.Step(new(0, RT: 200));
        var replacement = new SimulatedTriggerController();
        sim.Io.TriggerController = replacement;
        sim.Step(new(0, RT: 200));
        Equal(RumbleState.Zero, original.Motors.Last());
        Equal(0, replacement.Motors.Count);
        Equal(1, sim.Io.Inputs.Count);
        sim.Step(new Pad());
        sim.Step(new(0, LT: 200));
        Equal(new RumbleState(LeftTrigger: 9830, RightTrigger: 9830), replacement.Motors.Single());

        sim.Settings = Defaults;
        sim.Step(new(0, LT: 200));
        Equal(RumbleState.Zero, replacement.Motors.Last());
        Equal(0, sim.Io.Motors.Count);
        sim.Step(new Pad());
        sim.Step(new(0, LT: 200));
        Equal((0, (ushort)9830, (ushort)9830), sim.Io.Motors.Single());
    }

    private static void PreviewVibration()
    {
        var sim = new Simulation { Settings = Defaults with { Enabled = false } };
        var device = new SimulatedTriggerController();
        sim.Io.TriggerController = device;
        sim.Io.Focus = null;
        var preview = new VibrationEffect(VibrationMotors.RightTrigger, 30, 35);
        var status = sim.Step(new(Buttons.A), allowPreview: true, preview: preview);
        Equal(PreviewResult.Started, status.Preview);
        Equal(new RumbleState(RightTrigger: 19660), device.Motors.Single());
        sim.Step(new Pad(), 34, allowPreview: true);
        Equal(1, device.Motors.Count);
        sim.Step(new Pad(), 1, allowPreview: true);
        Equal(RumbleState.Zero, device.Motors.Last());
        Equal(PreviewResult.ZeroStrength,
            sim.Step(new Pad(), allowPreview: true, preview: preview with { Percent = 0 }).Preview);
        Equal(2, device.Motors.Count);
        sim.Step(new Pad(), allowPreview: true, preview: preview with { Motors = VibrationMotors.LeftTrigger | VibrationMotors.LeftGrip });
        Equal(new RumbleState(LeftGrip: 19660, LeftTrigger: 19660), device.Motors.Last());
        sim.Step(new Pad(), 1);
        Equal(RumbleState.Zero, device.Motors.Last());
        sim.Step(new Pad(), allowPreview: true, preview: preview with { Motors = VibrationMotors.BothGrips });
        Equal((0, (ushort)19660, (ushort)19660), sim.Io.Motors.Single());
        sim.Step(new Pad(), 1, suspended: true, allowPreview: true);
        Equal((0, (ushort)0, (ushort)0), sim.Io.Motors.Last());
        Equal(0, sim.Io.Inputs.Count);
        Equal(0, sim.Io.Shortcuts.Count);
    }

    private static void TriggerFallback()
    {
        var sim = new Simulation { Settings = Defaults with { GlobalVibrationMotors = VibrationMotors.BothTriggers } };
        sim.Step();
        sim.Step(new(0, RT: 200));
        Equal(InputKind.Next, sim.Io.Inputs.Single());
        Equal(0, sim.Io.Motors.Count);
        sim.Io.Focus = null;
        var preview = new VibrationEffect(VibrationMotors.LeftTrigger, 15, 60);
        Equal(PreviewResult.NoController, sim.Step(new Pad(), allowPreview: true, preview: preview).Preview);

        var device = new SimulatedTriggerController { CanVibrate = false };
        sim.Io.TriggerController = device;
        Equal(PreviewResult.Failed, sim.Step(new Pad(), allowPreview: true, preview: preview).Preview);
        Equal(0, sim.Io.Motors.Count);

        var legacy = new Simulation { Settings = Defaults with { GlobalVibrationMotors = VibrationMotors.BothTriggers } };
        var foregroundOnly = new SimulatedTriggerController { SupportsBackgroundVibration = false, XInputSlot = null };
        legacy.Io.TriggerController = foregroundOnly;
        var status = legacy.Step(new Pad());
        True(status.TriggerConnected);
        Equal(false, status.BackgroundTriggers);
        legacy.Step(new Pad(0, RT: 200));
        Equal(InputKind.Next, legacy.Io.Inputs.Single());
        Equal(0, foregroundOnly.Motors.Count);
        legacy.Io.Focus = null;
        Equal(PreviewResult.Started, legacy.Step(new Pad(), allowPreview: true, preview: preview).Preview);
        Equal(new RumbleState(LeftTrigger: 9830), foregroundOnly.Motors.Single());
    }

    private static void VibrationAcrossFocus()
    {
        var preset = new MappingPreset(Guid.NewGuid(), "四马达试震",
            System.Collections.Immutable.ImmutableDictionary<Buttons, Binding>.Empty
            .Add(Buttons.LT, Binding.Key(0x25, ButtonVibration.Custom(VibrationMotors.LeftGrip)))
            .Add(Buttons.RT, Binding.Key(0x27, ButtonVibration.Custom(VibrationMotors.RightGrip)))
            .Add(Buttons.LB, Binding.Key(0x78, ButtonVibration.Custom(VibrationMotors.LeftTrigger)))
            .Add(Buttons.RB, Binding.Key(0x79, ButtonVibration.Custom(VibrationMotors.RightTrigger))));
        var sim = new Simulation { Settings = Defaults with { Presets = [preset], ActivePreset = preset.Id } };
        var device = new SimulatedTriggerController();
        sim.Io.TriggerController = device;
        var target = sim.Io.Focus;
        sim.Io.Focus = null;
        sim.Step(new Pad(0, LT: 200), allowPreview: true);
        Equal(0, sim.Io.Motors.Count);
        sim.Step(new Pad(), allowPreview: true);
        sim.Step(new Pad(0, LT: 200), allowPreview: true);
        Equal((0, (ushort)9830, (ushort)0), sim.Io.Motors.Single());
        sim.Step(new Pad(Buttons.LB), allowPreview: true);
        sim.Step(new Pad(), allowPreview: true);
        Equal(new RumbleState(LeftTrigger: 9830), device.Motors.Single());
        Equal(0, sim.Io.Shortcuts.Count);
        Equal(0, sim.Io.Inputs.Count);

        sim.Io.Focus = target;
        sim.Step(new Pad(Buttons.RB, RT: 200));
        Equal(RumbleState.Zero, device.Motors.Last());
        sim.Step();
        Equal(0, sim.Io.Shortcuts.Count);
        sim.Step(new Pad(Buttons.RB));
        sim.Step();
        Equal(new RumbleState(RightTrigger: 9830), device.Motors.Last());
        Equal(new Shortcut(0x79), sim.Io.Shortcuts.Single());
        sim.Step(new Pad(0, RT: 200));
        Equal((0, (ushort)0, (ushort)9830), sim.Io.Motors.Last());
        Equal(new Shortcut(0x27), sim.Io.Shortcuts.Last());
    }

    private static void WirelessTriggerWithoutSlot()
    {
        var preset = LightroomSettings.CurrentPreset!;
        var settings = LightroomSettings with
        {
            Presets = [preset with
            {
                Bindings = preset.Bindings
                    .Add(Buttons.LB, Binding.Key(0x31, ButtonVibration.Custom(VibrationMotors.LeftTrigger)))
                    .Add(Buttons.RB, Binding.Key(0x32, ButtonVibration.Custom(VibrationMotors.RightTrigger)))
            }]
        };
        var device = new SimulatedTriggerController { XInputSlot = null, Input = new Pad() };
        var io = new SimulatedIo { TriggerController = device };
        var loop = new ControllerLoop(io);
        var status = loop.Tick(settings, 0, suspended: false);
        True(status.BackgroundTriggers);
        io.Pads[0] = new Pad(Buttons.LB);
        loop.Tick(settings, 10, suspended: false);
        Equal(0, io.Shortcuts.Count);
        io.Pads[0] = new Pad();
        loop.Tick(settings, 20, suspended: false);
        Equal(new Shortcut(0x31), io.Shortcuts.Single());
        Equal(new RumbleState(LeftTrigger: 9830), device.Motors.Single());

        io.Pads[1] = new Pad();
        loop.Tick(settings, 600, suspended: false);
        io.Pads[0] = new Pad(Buttons.RB);
        loop.Tick(settings, 610, suspended: false);
        io.Pads[0] = new Pad();
        loop.Tick(settings, 620, suspended: false);
        Equal(1, io.Shortcuts.Count);
        Equal(RumbleState.Zero, device.Motors.Last());
    }

    private static void PerButtonVibrationModes()
    {
        var preset = new MappingPreset(Guid.NewGuid(), "逐键多选震动",
            System.Collections.Immutable.ImmutableDictionary<Buttons, Binding>.Empty
            .Add(Buttons.LT, Binding.Key(0x25, ButtonVibration.Custom(VibrationMotors.LeftTrigger | VibrationMotors.LeftGrip)))
            .Add(Buttons.RT, Binding.Key(0x27, ButtonVibration.Custom(VibrationMotors.All)))
            .Add(Buttons.A, Binding.Key(0x41, ButtonVibration.Custom(VibrationMotors.LeftGrip)))
            .Add(Buttons.B, Binding.Key(0x42, ButtonVibration.Custom(VibrationMotors.RightGrip)))
            .Add(Buttons.X, Binding.Key(0x58, ButtonVibration.Custom(VibrationMotors.BothTriggers)))
            .Add(Buttons.Y, Binding.Key(0x59, ButtonVibration.Global()))
            .Add(Buttons.L3, new(BindingAction.LeftClick, default, ButtonVibration.Custom(VibrationMotors.BothGrips))));

        var settings = Defaults with
        {
            Presets = [preset], ActivePreset = preset.Id,
            GlobalVibrationMotors = VibrationMotors.RightTrigger | VibrationMotors.LeftGrip
        };
        var sim = new Simulation { Settings = settings };
        var device = new SimulatedTriggerController();
        sim.Io.TriggerController = device;
        sim.Step();

        // LT: LeftTrigger + LeftGrip simultaneously
        sim.Step(new(0, LT: 200));
        Equal(new RumbleState(LeftGrip: 9830, LeftTrigger: 9830), device.Motors.Last());
        sim.Step();

        // RT: All 4 motors simultaneously
        sim.Step(new(0, RT: 200));
        Equal(new RumbleState(9830, 9830, 9830, 9830), device.Motors.Last());
        sim.Step();

        sim.Step(new(Buttons.A));
        Equal((0, (ushort)9830, (ushort)0), sim.Io.Motors.Last());
        sim.Step();

        sim.Step(new(Buttons.B));
        Equal((0, (ushort)0, (ushort)9830), sim.Io.Motors.Last());
        sim.Step();

        sim.Step(new(Buttons.X));
        Equal(new RumbleState(LeftTrigger: 9830, RightTrigger: 9830), device.Motors.Last());
        sim.Step();

        // Y follows custom GlobalVibrationMotors (RightTrigger | LeftGrip)
        sim.Step(new(Buttons.Y));
        Equal(new RumbleState(LeftGrip: 9830, RightTrigger: 9830), device.Motors.Last());
        sim.Step();

        // L3 LeftClick -> BothGrips (routed via XInput when available)
        sim.Step(new(Buttons.L3));
        Equal((0, (ushort)9830, (ushort)9830), sim.Io.Motors.Last());
    }

    private static void PerButtonCustomStrengthAndDuration()
    {
        var preset = new MappingPreset(Guid.NewGuid(), "自定义强度",
            System.Collections.Immutable.ImmutableDictionary<Buttons, Binding>.Empty
            .Add(Buttons.A, Binding.Key(0x41, ButtonVibration.Custom(VibrationMotors.RightGrip, percent: 50, milliseconds: 120)))
            .Add(Buttons.B, Binding.Key(0x42, ButtonVibration.Custom(VibrationMotors.LeftGrip))));

        var settings = Defaults with
        {
            Presets = [preset], ActivePreset = preset.Id,
            GlobalVibrationMotors = VibrationMotors.BothGrips, VibrationPercent = 20, VibrationMilliseconds = 40
        };
        var sim = new Simulation { Settings = settings };
        sim.Step();

        // A uses custom 50% (32768) for 120ms
        sim.Step(new(Buttons.A));
        Equal((0, (ushort)0, (ushort)32768), sim.Io.Motors.Last());
        sim.Step(new Pad(), 119);
        Equal(1, sim.Io.Motors.Count);
        sim.Step(new Pad(), 1);
        Equal((0, (ushort)0, (ushort)0), sim.Io.Motors.Last());

        // B follows global 20% (13107) for 40ms
        sim.Step(new(Buttons.B));
        Equal((0, (ushort)13107, (ushort)0), sim.Io.Motors.Last());
        sim.Step(new Pad(), 40);
        Equal((0, (ushort)0, (ushort)0), sim.Io.Motors.Last());

        // Round-trip JSON persistence check
        string path = Path.Combine(Path.GetTempPath(), $"kc-vib-{Guid.NewGuid():N}.json");
        try
        {
            var file = new PreferencesFile(path);
            file.Save(settings);
            var loaded = file.Load();
            Equal(ButtonVibration.Custom(VibrationMotors.RightGrip, 50, 120), loaded.Presets[0].Bindings[Buttons.A].Vibration);
            Equal(ButtonVibration.Custom(VibrationMotors.LeftGrip), loaded.Presets[0].Bindings[Buttons.B].Vibration);
        }
        finally
        {
            File.Delete(path);
        }
    }

    private static void WindowsGamepadReading()
    {
        var reading = new GameInputGamepads.GamepadState
        {
            Buttons = 0x100 | 0x04 | 0x400 | 0x01,
            LeftTrigger = 1, RightTrigger = 0.5f, LeftX = -1, LeftY = 1, RightX = 0.5f, RightY = -1
        };
        Equal(new Pad(Buttons.Left | Buttons.A | Buttons.LB | Buttons.Menu, 255, 128, -32768, 32767, -32768, 16384),
            reading.ToPad());
    }

    private static void Pointer()
    {
        var map = new Mapping();
        map.Step(default, true, true, 0, Defaults);
        var dead = map.Step(new(0, LX: 3000, LY: 3000), true, true, 10, Defaults);
        Equal(0, dead.X);
        Equal(0, dead.Y);
        var diagonal = map.Step(new(0, LX: 32767, LY: 32767), true, true, 20, Defaults);
        True(diagonal.X > 0 && diagonal.Y == -diagonal.X);
        Equal(0, map.Step(default, true, true, 30, Defaults).X);
        var normal = map.Step(new(0, LX: 32767), true, true, 40, Defaults);
        Equal(9, normal.X);
        var halfTilt = map.Step(new(0, LX: 20000), true, true, 50, Defaults);
        Equal(9, halfTilt.X);
        var faster = map.Step(new(0, LX: 32767), true, true, 60, Defaults with { MouseSpeed = 1800 });
        Equal(18, faster.X);
    }

    private static Preferences ArrowPreset(Preferences settings) => settings with
    {
        Presets = settings.Presets.SetItem(0, settings.Presets[0] with
        {
            Bindings = settings.Presets[0].Bindings
                .SetItem(Buttons.LeftStickLeft, Binding.Key(0x25, trigger: KeyTrigger.Repeat))
                .SetItem(Buttons.LeftStickUp, Binding.Key(0x26, trigger: KeyTrigger.Repeat))
                .SetItem(Buttons.LeftStickRight, Binding.Key(0x27, trigger: KeyTrigger.Repeat))
                .SetItem(Buttons.LeftStickDown, Binding.Key(0x28, trigger: KeyTrigger.Repeat))
                .SetItem(Buttons.RightStickLeft, Binding.Key(0x41, trigger: KeyTrigger.Repeat))
                .SetItem(Buttons.RightStickUp, Binding.Key(0x57, trigger: KeyTrigger.Repeat))
                .SetItem(Buttons.RightStickRight, Binding.Key(0x44, trigger: KeyTrigger.Repeat))
                .SetItem(Buttons.RightStickDown, Binding.Key(0x53, trigger: KeyTrigger.Repeat))
        })
    };

    private static void StickDirectionsAndRepeat()
    {
        var sim = new Simulation { Settings = ArrowPreset(Defaults) };
        void Held(params ushort[] keys) => True(sim.Io.HeldKeys.Order().SequenceEqual(keys.Order()));
        void Repeating(params ushort[] keys) => True(sim.Io.RepeatedKeys.Order().SequenceEqual(keys.Order()));
        sim.Step();
        sim.Step(new(0, LX: 3000, LY: -3000, RX: 3000, RY: -3000));
        Held();
        var forward = new Pad(0, LX: 24000, LY: 24000, RX: 24000, RY: 24000);
        var reverse = new Pad(0, LX: -24000, LY: -24000, RX: -24000, RY: -24000);
        sim.Step(forward);
        Held(0x27, 0x26, 0x44, 0x57);
        sim.Step(forward, 299);
        Repeating();
        sim.Step(forward, 1);
        Repeating(0x27, 0x26, 0x44, 0x57);
        sim.Step(forward, 60);
        Repeating(0x27, 0x26, 0x44, 0x57);
        sim.Step();
        Held();
        sim.Step(reverse);
        Held();
        sim.Step();
        Held();
        Repeating();
        sim.Step(forward, 100);
        sim.Step(reverse);
        Held();
        sim.Step(reverse, 50);
        Held(0x25, 0x28, 0x41, 0x53);
        sim.Step(reverse with { LY = 0, RY = 0 });
        Held(0x25, 0x41);
        sim.Step();
        Held();
        Equal(0, sim.Io.Inputs.Count);
    }

    private static void ReleaseLeftStickArrows()
    {
        var right = new Pad(0, LX: 32767);
        Action<Simulation>[] interruptions =
        [
            sim => { sim.Io.Focus = new(2, 6, 2); sim.Step(right); },
            sim => { sim.Settings = sim.Settings with { Enabled = false }; sim.Step(right); sim.Settings = ArrowPreset(Defaults); },
            sim => sim.Step(null),
            sim => sim.Step(right, suspended: true),
            sim => sim.Step(right, editingBindings: true),
            sim => sim.Step(right with { Buttons = Chord }),
            sim => { sim.Settings = Defaults with { ActivePreset = Defaults.Presets[1].Id }; sim.Step(right); sim.Settings = ArrowPreset(Defaults); }
        ];
        foreach (var interrupt in interruptions)
        {
            var sim = new Simulation { Settings = ArrowPreset(Defaults) };
            sim.Step();
            sim.Step(right);
            True(sim.Io.HeldKeys.SequenceEqual(new ushort[] { 0x27 }));
            interrupt(sim);
            Equal(0, sim.Io.HeldKeys.Length);
            sim.Step(right, 500);
            Equal(0, sim.Io.HeldKeys.Length);
            sim.Step();
            sim.Step(right);
            True(sim.Io.HeldKeys.SequenceEqual(new ushort[] { 0x27 }));
            sim.Loop.Stop();
            Equal(0, sim.Io.HeldKeys.Length);
        }
    }

    private static void Wheel()
    {
        static int Counts(short amplitude, int speed)
        {
            var map = new Mapping();
            map.Step(default, true, true, 0, Defaults);
            int ticks = 0;
            var settings = Defaults with { ScrollSpeed = speed };
            for (int i = 1; i <= 100; i++)
                ticks += map.Step(new(0, RY: amplitude), true, true, i * 10, settings).Wheel;
            Equal(0, map.Step(default, true, true, 1010, settings).Wheel);
            Equal(0, map.Step(default, true, true, 2000, settings).Wheel);
            return ticks;
        }

        Equal(0, Counts(6000, 4));
        Equal(4, Counts(32767, 4));
        Equal(-4, Counts(-32768, 4));
        Equal(8, Counts(32767, 8));
        Equal(4, Counts(20000, 4));
    }

    private static void Click()
    {
        var sim = new Simulation();
        sim.Step();
        sim.Step(new(Buttons.L3));
        sim.Step(new(Buttons.L3), 500);
        Equal(InputKind.Click, sim.Io.Inputs.Single());
        sim.Step();
        sim.Step(new(Buttons.L3));
        Equal(2, sim.Io.Inputs.Count);
    }

    private static void FocusLoss()
    {
        var sim = new Simulation();
        sim.Step();
        sim.Step(new(0, RT: 200));
        sim.Io.Focus = null;
        sim.Step(new(Buttons.A | Buttons.L3, LX: 32767, RY: 32767));
        sim.Step(new(0, LT: 200), 1000);
        sim.Step(new(0, RT: 200), 1000);
        Equal(1, sim.Io.Inputs.Count);
        Equal(2, sim.Io.Motors.Count);
        Equal((0, (ushort)0, (ushort)0), sim.Io.Motors.Last());
    }

    private static void RecheckForeground()
    {
        var sim = new Simulation();
        sim.Step();
        sim.Io.StillCurrent = false;
        sim.Step(new(Buttons.L3, RT: 255, LX: 32767));
        Equal(0, sim.Io.Inputs.Count);
        Equal(0, sim.Io.Motors.Count);
    }

    private static void FocusRearm()
    {
        var sim = new Simulation();
        sim.Step();
        sim.Io.Focus = new(1, 5, 2); // Lost and regained between two input samples.
        var held = new Pad(Buttons.A | Buttons.L3, LT: 135, LX: 32767, RY: 32767);
        sim.Step(held);
        sim.Step(held with { LT = 200 }, 300);
        Equal(0, sim.Io.Inputs.Count);
        sim.Step();
        sim.Step(new(Buttons.L3, LT: 200, LX: 32767));
        True(sim.Io.Inputs.SequenceEqual([InputKind.Previous, InputKind.Click, InputKind.Move]));
    }

    private static void Pause()
    {
        var sim = new Simulation();
        sim.Step();
        sim.Step(new(0, RT: 200));
        sim.Settings = Defaults with { Enabled = false };
        sim.Step(new(Buttons.L3));
        Equal((0, (ushort)0, (ushort)0), sim.Io.Motors.Last());
        sim.Settings = Defaults;
        sim.Step(new(Buttons.B | Buttons.L3));
        Equal(1, sim.Io.Inputs.Count);
        sim.Step();
        sim.Step(new(Buttons.B));
        Equal(InputKind.Previous, sim.Io.Inputs.Last());
    }

    private static void ExitChord()
    {
        var sim = new Simulation();
        sim.Step();
        sim.Step(new(0, RT: 200));
        var pad = new Pad(Chord | Buttons.B | Buttons.L3, LT: 200, LX: 32767, RY: 32767);
        True(sim.Step(pad).Counting);
        True(!sim.Step(pad, 1999).Exit);
        True(sim.Step(pad, 1).Exit);
        Equal(1, sim.Io.Inputs.Count);
        Equal(2, sim.Io.Motors.Count);

        var paused = new Simulation { Settings = Defaults with { Enabled = false } };
        paused.Step();
        paused.Step(new(Chord));
        True(paused.Step(new(Chord), 2000).Exit);
    }

    private static void ExitCancellation()
    {
        var sim = new Simulation();
        sim.Step();
        sim.Step(new(Chord));
        sim.Step(new(Chord), 1999);
        True(!sim.Step(new(Buttons.LB)).Counting);
        True(sim.Step(new(Chord)).Counting);
        sim.Io.Focus = null;
        True(!sim.Step(new(Chord), 2000).Exit);
        sim.Io.Focus = new(1, 5, 3);
        True(!sim.Step(new(Chord)).Counting);
        True(!sim.Step(new(Chord), 2000).Exit);
        sim.Step();
        True(sim.Step(new(Chord)).Counting);
    }

    private static void BackgroundChord()
    {
        var sim = new Simulation();
        sim.Io.Focus = null;
        sim.Step();
        sim.Step(new(Chord));
        True(!sim.Step(new(Chord), 3000).Exit);
        Equal(0, sim.Io.Motors.Count);
        Equal(0, sim.Io.Inputs.Count);
    }

    private static void Shutdown()
    {
        var sim = new Simulation();
        sim.Step();
        sim.Step(new(0, RT: 200));
        sim.Loop.Stop();
        sim.Loop.Stop();
        int reads = sim.Io.Reads;
        True(sim.Step(new(Buttons.A), 1000).Exit);
        Equal(reads, sim.Io.Reads);
        Equal(1, sim.Io.Inputs.Count);
        Equal(2, sim.Io.Motors.Count);
        Equal((0, (ushort)0, (ushort)0), sim.Io.Motors.Last());
    }

    private static void Reconnect()
    {
        var sim = new Simulation();
        sim.Io.Pads[2] = default(Pad);
        Equal<int?>(0, sim.Step().Slot);
        sim.Step(new(0, RT: 200));
        sim.Io.Pads[2] = new Pad(Buttons.B);
        Equal<int?>(2, sim.Step(null).Slot);
        Equal(1, sim.Io.Inputs.Count);
        Equal((0, (ushort)0, (ushort)0), sim.Io.Motors.Last());
        Equal<int?>(2, sim.Step().Slot);
        sim.Io.Pads[2] = null;
        Equal<int?>(0, sim.Step(new(Buttons.B)).Slot);
        Equal(1, sim.Io.Inputs.Count);
        sim.Step();
        sim.Step(new(Buttons.B));
        Equal(2, sim.Io.Inputs.Count);
    }

    private static void Suspend()
    {
        var sim = new Simulation();
        sim.Step();
        sim.Step(new(0, RT: 200));
        int reads = sim.Io.Reads;
        sim.Step(new(Buttons.B), suspended: true);
        Equal(reads, sim.Io.Reads);
        Equal((0, (ushort)0, (ushort)0), sim.Io.Motors.Last());
        sim.Step(new(Buttons.B), 1000);
        Equal(1, sim.Io.Inputs.Count);
        sim.Step();
        sim.Step(new(Buttons.B));
        Equal(2, sim.Io.Inputs.Count);
    }

    private static void PendingRelease()
    {
        var sim = new Simulation();
        sim.Step();
        sim.Io.InputReady = false;
        sim.Step(new(Buttons.A));
        sim.Io.InputReady = true;
        sim.Step(new(Buttons.A));
        Equal(0, sim.Io.Inputs.Count);
        sim.Step();
        sim.Step(new(Buttons.A));
        Equal(1, sim.Io.Inputs.Count);
    }

    private static void FailedPage()
    {
        var sim = new Simulation();
        sim.Step();
        sim.Io.SendSuccessful = false;
        sim.Step(new(0, RT: 255));
        Equal(0, sim.Io.Motors.Count);
    }

    private static void Mutex()
    {
        var name = $@"Local\KindleController.Tests.{Guid.NewGuid():N}";
        using (var first = new SingleInstance(name))
        {
            using var second = new SingleInstance(name);
            True(first.Acquired);
            True(!second.Acquired);
        }
        using var reopened = new SingleInstance(name);
        True(reopened.Acquired);
    }

    private static void Configuration()
    {
        var dir = Path.Combine(AppContext.BaseDirectory, $"settings-test-{Guid.NewGuid():N}");
        var path = Path.Combine(dir, "settings.json");
        try
        {
            var file = new PreferencesFile(path);
            Equal(Defaults, file.Load());
            var custom = Defaults.Presets[2] with
            {
                Bindings = Defaults.Presets[2].Bindings
                    .Add(Buttons.LeftStickRight, Binding.Key(0x27, trigger: KeyTrigger.Hold))
                    .Add(Buttons.Y, new(BindingAction.Keyboard, new(0x5A, Modifiers.Control)))
            };
            var updated = Defaults with { MouseSpeed = 1600, Enabled = false, ActivePreset = Defaults.Presets[1].Id,
                GlobalVibrationMotors = VibrationMotors.LeftTrigger | VibrationMotors.LeftGrip,
                Presets = Defaults.Presets.SetItem(2, custom) };
            file.Save(updated);
            var loaded = file.Load();
            Equal(1600, loaded.MouseSpeed);
            True(!loaded.Enabled);
            Equal(updated.ActivePreset, loaded.ActivePreset);
            Equal(VibrationMotors.LeftTrigger | VibrationMotors.LeftGrip, loaded.GlobalVibrationMotors);
            for (int index = 0; index < updated.Presets.Length; index++)
            {
                var expected = updated.Presets[index];
                var actual = loaded.Presets[index];
                Equal(expected.Id, actual.Id);
                Equal(expected.Name, actual.Name);
                True(expected.Bindings.OrderBy(x => x.Key).SequenceEqual(actual.Bindings.OrderBy(x => x.Key)));
            }
            file.Save(Defaults);
            Equal(Defaults.ActivePreset, file.Load().ActivePreset);
            file.Save(Defaults with { ActivePreset = null, Presets = [] });
            for (int attempt = 0; attempt < 2; attempt++)
            {
                var empty = file.Load();
                True(empty.Presets.IsEmpty && empty.ActivePreset is null && empty.CurrentPreset is null);
                file.Save(empty);
            }
            foreach (string broken in new[] { "not JSON", "null", """{"RightDeadZone":101}""",
                """{"ActivePreset":4}""", """{"VibrationMode":2}""", """{"GlobalVibrationMotors":99}""", """{"Presets":null}""",
                """{"Presets":[]}""",
                """{"Presets":{"Kindle":{"Bindings":null}}}""" })
            {
                File.WriteAllText(path, broken);
                bool failed = false;
                try { file.Load(); }
                catch (JsonException) { failed = true; }
                True(failed);
                Equal(broken, File.ReadAllText(path));
            }
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
            if (Directory.Exists(dir))
                Directory.Delete(dir);
        }
    }

    private static readonly Preferences LightroomSettings = Defaults with { ActivePreset = Defaults.Presets[1].Id };

    private static void MigrateConfiguration()
    {
        string path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, """
                {"MouseSpeed":1300,"VibrationPercent":33,"Enabled":false,
                 "Target":{"Path":"C:\\Reader.exe","WindowClass":"Reader"}}
                """);
            var file = new PreferencesFile(path);
            var migrated = file.Load();
            Equal(Defaults.ActivePreset, migrated.ActivePreset);
            Equal(1300, migrated.MouseSpeed);
            Equal(33, migrated.VibrationPercent);
            Equal(VibrationMotors.BothGrips, migrated.GlobalVibrationMotors);
            True(!migrated.Enabled);
            True(Defaults.Presets[0].Bindings.OrderBy(x => x.Key)
                .SequenceEqual(migrated.CurrentPreset!.Bindings.OrderBy(x => x.Key)));
            True(migrated.Presets.Select(preset => preset.Id).SequenceEqual(Defaults.Presets.Select(preset => preset.Id)));

            File.WriteAllText(path, """
                {"ActivePreset":3,"MouseSpeed":1200,"Presets":{
                  "Kindle":{"Target":{"Path":"C:\\Reader.exe","WindowClass":"Reader"},"Bindings":{"A":{"Action":2}}},
                  "Lightroom":{"Target":{"Path":"C:\\Lightroom.exe","WindowClass":"Lightroom"},"Bindings":{"B":{"Shortcut":{"Key":48}}}},
                  "Custom":{"Target":{"Path":"C:\\Other.exe","WindowClass":"Other"},"Bindings":{"X":{"Shortcut":{"Key":90,"Modifiers":1}}}}
                }}
                """);
            migrated = file.Load();
            Equal<Guid?>(Defaults.Presets[2].Id, migrated.ActivePreset);
            Equal(1200, migrated.MouseSpeed);
            Equal(BindingAction.NextPage, migrated.Presets[0].Bindings[Buttons.A].Action);
            Equal(Binding.Key(0x30), migrated.Presets[1].Bindings[Buttons.B]);
            Equal(BindingAction.ScrollPage, migrated.Presets[0].Bindings[Buttons.RightStickUp].Action);
            True(!migrated.Presets[2].Bindings.ContainsKey(Buttons.RightStickUp));
            var expected = new Shortcut(0x5A, Modifiers.Control);
            Equal(expected, migrated.CurrentPreset!.Bindings[Buttons.X].Shortcut);
            var sim = new Simulation { Settings = migrated };
            sim.Step();
            sim.Step(new(Buttons.X));
            Equal(expected, sim.Io.Shortcuts.Single());
            file.Save(migrated);
            using (var saved = JsonDocument.Parse(File.ReadAllText(path)))
            {
                True(!saved.RootElement.TryGetProperty("Target", out _));
                foreach (var entry in saved.RootElement.GetProperty("Presets").EnumerateArray())
                    True(!entry.TryGetProperty("Target", out _));
            }
            Equal(expected, file.Load().CurrentPreset!.Bindings[Buttons.X].Shortcut);

            File.WriteAllText(path, """
                {"ActivePreset":"00000000-0000-0000-0000-000000000001","Presets":[
                    {"Id":"00000000-0000-0000-0000-000000000001","Name":"旧摇杆预设","LeftStick":2,
                    "UseReadingSticks":true,"Bindings":{"A":{"Shortcut":{"Key":90}},
                    "LeftStickDown":{"Shortcut":{"Key":83},"Hold":true},
                    "RightStickRight":{"Shortcut":{"Key":68},"Hold":true},
                    "LT":{"Shortcut":{"Key":76},"Hold":true},
                    "RT":{"Shortcut":{"Key":82},"Hold":false}}}
                ]}
                """);
            migrated = file.Load();
            var bindings = migrated.CurrentPreset!.Bindings;
            Equal(Binding.Key(0x27, trigger: KeyTrigger.Hold), bindings[Buttons.LeftStickRight]);
            Equal(Binding.Key(0x53, trigger: KeyTrigger.Hold), bindings[Buttons.LeftStickDown]);
            Equal(Binding.Key(0x44, trigger: KeyTrigger.Hold), bindings[Buttons.RightStickRight]);
            Equal(Binding.Key(0x4C, trigger: KeyTrigger.Hold), bindings[Buttons.LT]);
            Equal(Binding.Key(0x52), bindings[Buttons.RT]);
            Equal(Binding.Key(0x5A), bindings[Buttons.A]);
            Equal(BindingAction.ScrollPage, bindings[Buttons.RightStickUp].Action);
            Equal(BindingAction.ScrollPage, bindings[Buttons.RightStickDown].Action);
            file.Save(migrated);
            True(!File.ReadAllText(path).Contains("UseReadingSticks", StringComparison.Ordinal));

            // Legacy VibrationMode + per-button Target migration check
            File.WriteAllText(path, """
                {"VibrationMode":1,"ActivePreset":"00000000-0000-0000-0000-000000000001","Presets":[
                    {"Id":"00000000-0000-0000-0000-000000000001","Name":"旧震动配置","Bindings":{
                        "LT":{"Action":1,"Vibration":{"Target":0}},
                        "RT":{"Action":2,"Vibration":{"Target":2,"Percent":40,"Milliseconds":90}},
                        "A":{"Action":2,"Vibration":{"Target":5}},
                        "B":{"Action":1,"Vibration":{"Target":1}}
                    }}
                ]}
                """);
            migrated = file.Load();
            Equal(VibrationMotors.BothTriggers, migrated.GlobalVibrationMotors);
            var vibBindings = migrated.CurrentPreset!.Bindings;
            Equal(ButtonVibration.Global(), vibBindings[Buttons.LT].Vibration);
            Equal(ButtonVibration.Custom(VibrationMotors.LeftTrigger, 40, 90), vibBindings[Buttons.RT].Vibration);
            Equal(ButtonVibration.Custom(VibrationMotors.LeftGrip), vibBindings[Buttons.A].Vibration);
            Equal(ButtonVibration.Off, vibBindings[Buttons.B].Vibration);
        }
        finally
        {
            File.Delete(path);
        }
    }

    private static void Lightroom()
    {
        var sim = new Simulation { Settings = LightroomSettings };
        True(sim.Step().Foreground);
        var combined = new Pad(Buttons.A | Buttons.B | Buttons.L3, LT: 200, RT: 200, LX: 32767, RY: 32767);
        ushort[] expected = [0x25, 0x27, 0x30, 0x31];
        sim.Step(combined);
        sim.Step(combined, 1000);
        True(sim.Io.Shortcuts.Select(x => x.Key).Order().SequenceEqual(expected));
        sim.Io.Focus = new(2, 6, 2);
        True(sim.Step(combined).Foreground);
        sim.Step(combined, 1000);
        Equal(4, sim.Io.Shortcuts.Count);
        sim.Step();
        sim.Step(combined);
        True(sim.Io.Shortcuts.Skip(4).Select(x => x.Key).Order().SequenceEqual(expected));
        Equal(0, sim.Io.Inputs.Count);
        Equal(3, sim.Io.Motors.Count);
        sim.Step(combined with { Buttons = Buttons.B });
        sim.Step(combined);
        Equal(new Shortcut(0x31), sim.Io.Shortcuts[8]);
        Equal(9, sim.Io.Shortcuts.Count);
    }

    private static void EditingBindings()
    {
        var sim = new Simulation { Settings = LightroomSettings };
        sim.Step();
        var held = new Pad(Buttons.A);
        var status = sim.Step(held, editingBindings: true);
        Equal<int?>(0, status.Slot);
        True(!status.Foreground);
        sim.Io.Focus = new(2, 6, 2);
        sim.Step(default(Pad), editingBindings: true);
        sim.Step(held, editingBindings: true);
        sim.Step(held);
        Equal(0, sim.Io.Shortcuts.Count);
        sim.Step();
        sim.Step(held);
        Equal(new Shortcut(0x31), sim.Io.Shortcuts.Single());
    }

    private static void PresetRearm()
    {
        var sim = new Simulation();
        sim.Step();
        sim.Settings = LightroomSettings;
        var held = new Pad(Buttons.A, RT: 135);
        sim.Step(held);
        held = held with { RT = 200 };
        sim.Step(held);
        Equal(0, sim.Io.Shortcuts.Count);
        sim.Step();
        sim.Step(held);
        Equal(2, sim.Io.Shortcuts.Count);
        sim.Io.Focus = null;
        sim.Step(held);
        sim.Io.Focus = new(1, 5, 2);
        sim.Step(held);
        sim.Step(null);
        sim.Step(held);
        Equal(2, sim.Io.Shortcuts.Count);
        sim.Step();
        sim.Io.StillCurrent = false;
        sim.Step(held);
        Equal(2, sim.Io.Shortcuts.Count);
    }

    private static void DeletedActivePreset()
    {
        var source = Defaults.Presets[0];
        var copy = source with
        {
            Id = Guid.NewGuid(), Name = "阅读副本", Bindings = source.Bindings.SetItem(Buttons.X, Binding.Key(0x5A))
        };
        True(!source.Bindings.ContainsKey(Buttons.X));
        var sim = new Simulation();
        sim.Step();
        var held = new Pad(Buttons.X, RT: 200, LX: 32767, RY: 32767);
        sim.Step(held);
        True(sim.Io.Motors[^1].Left > 0 && sim.Io.Motors[^1].Right > 0);
        int outputs = sim.Io.Inputs.Count;
        sim.Settings = Defaults with { Presets = Defaults.Presets.RemoveAt(0).Add(copy), ActivePreset = null };
        sim.Step(held, 1);
        Equal((0, (ushort)0, (ushort)0), sim.Io.Motors[^1]);
        sim.Settings = sim.Settings with { ActivePreset = copy.Id };
        sim.Step(held);
        sim.Step(held, 40);
        Equal(outputs, sim.Io.Inputs.Count);
        Equal(0, sim.Io.Shortcuts.Count);
        sim.Step();
        for (int index = 0; index < 8; index++)
            sim.Step(held, 40);
        True(sim.Io.Inputs.Skip(outputs).Contains(InputKind.Next));
        True(sim.Io.Inputs.Skip(outputs).Contains(InputKind.Move));
        True(sim.Io.Inputs.Skip(outputs).Contains(InputKind.Wheel));
        Equal(new Shortcut(0x5A), sim.Io.Shortcuts.Single());
    }

    private static void BoundExitChord()
    {
        var settings = LightroomSettings;
        var preset = settings.CurrentPreset!;
        var binding = new Binding(BindingAction.Keyboard, new(0x5A, Modifiers.Control));
        preset = preset with
        {
            Bindings = preset.Bindings.Add(Buttons.LB, binding).Add(Buttons.RB, binding)
                .Add(Buttons.Menu, binding).Add(Buttons.X, binding)
        };
        var sim = new Simulation { Settings = settings with { Presets = settings.Presets.SetItem(1, preset) } };
        sim.Step();
        sim.Step(new(Buttons.LB));
        Equal(0, sim.Io.Shortcuts.Count);
        sim.Step();
        Equal(binding.Shortcut, sim.Io.Shortcuts.Single());
        sim.Step(new(Buttons.X));
        Equal(binding.Shortcut, sim.Io.Shortcuts[1]);
        sim.Step(new(Buttons.LB));
        sim.Step(new(Buttons.LB | Buttons.RB));
        True(sim.Step(new(Chord)).Counting);
        sim.Step(new(Buttons.LB));
        sim.Step();
        Equal(2, sim.Io.Shortcuts.Count);
        True(sim.Step(new(Chord)).Counting);
        True(sim.Step(new(Chord), 2000).Exit);
    }

    private static void SidedKeys()
    {
        ushort[] keys = [0xA0, 0xA1, 0xA2, 0xA3, 0xA4, 0xA5, 0x5B, 0x5C];
        var shortcut = new Shortcut(0, Keys: [.. keys]);
        var binding = new Binding(BindingAction.Keyboard, shortcut, Trigger: KeyTrigger.Hold);
        var saved = JsonSerializer.Deserialize<Binding>(JsonSerializer.Serialize(binding));
        True(saved.IsValid && saved.Trigger == KeyTrigger.Hold && saved.Shortcut.OutputKeys().SequenceEqual(keys));
        var events = WindowsIo.ShortcutEvents(saved.Shortcut);
        True(events.Select(input => input.Data.Keyboard.Key).SequenceEqual(keys.Concat(keys.Reverse())));
        uint[] flags = [0, 0, 0, 1, 0, 1, 1, 1];
        True(events.Select(input => input.Data.Keyboard.Flags).SequenceEqual(flags.Concat(flags.Reverse().Select(flag => flag | 2))));
        Equal((ushort)0xA0, ShortcutCapture.CapturedKey(0x10, 0x002A0000));
        Equal((ushort)0xA1, ShortcutCapture.CapturedKey(0x10, 0x00360000));
        Equal((ushort)0xA2, ShortcutCapture.CapturedKey(0x11, 0x001D0000));
        Equal((ushort)0xA3, ShortcutCapture.CapturedKey(0x11, 0x011D0000));
        Equal((ushort)0xA4, ShortcutCapture.CapturedKey(0x12, 0x00380000));
        Equal((ushort)0xA5, ShortcutCapture.CapturedKey(0x12, 0x01380000));
    }

    private static void HeldShortcuts()
    {
        var sim = new Simulation();
        var binding = new Binding(BindingAction.Keyboard, new(0, Keys: [0xA3, 0x5A]), Trigger: KeyTrigger.Hold);
        var preset = Defaults.Presets[2] with { Bindings = Defaults.Presets[2].Bindings
            .Add(Buttons.A, binding).Add(Buttons.B, binding).Add(Buttons.Menu, binding) };
        sim.Settings = Defaults with { Presets = Defaults.Presets.SetItem(2, preset), ActivePreset = preset.Id };
        var a = new Pad(Buttons.A);
        void CheckHeld() => True(sim.Io.HeldKeys.SequenceEqual(new ushort[] { 0xA3, 0x5A }));
        void CheckReleased() => Equal(0, sim.Io.HeldKeys.Length);
        void PressA()
        {
            sim.Step();
            sim.Step(a);
            CheckHeld();
        }

        sim.Step(a);
        CheckReleased();
        PressA();
        sim.Step(a, elapsed: 2000);
        CheckHeld();
        Equal(0, sim.Io.Shortcuts.Count);
        sim.Step(new Pad(Buttons.A | Buttons.B));
        CheckHeld();
        sim.Step(new Pad(Buttons.B));
        CheckHeld();
        sim.Step();
        CheckReleased();

        foreach (Action interrupt in new Action[]
        {
            () => sim.Step(a, suspended: true),
            () => sim.Step(a, editingBindings: true),
            () => sim.Step(null),
            () => { sim.Io.Focus = new(2, 5, 2); sim.Step(a); },
            () => { var saved = sim.Settings; sim.Settings = Defaults; sim.Step(a); sim.Settings = saved; }
        })
        {
            PressA();
            interrupt();
            CheckReleased();
            sim.Step(a, elapsed: 500);
            CheckReleased();
        }

        sim.Step();
        sim.Step(new Pad(Buttons.Menu));
        CheckHeld();
        True(sim.Step(new Pad(Chord)).Counting);
        CheckReleased();
        sim.Step(new Pad(Buttons.Menu));
        CheckReleased();
        PressA();
        sim.Loop.Stop();
        CheckReleased();
    }

    private static void TriggerModes()
    {
        var pad = new Pad(0, LT: 200);
        foreach (var mode in Enum.GetValues<KeyTrigger>())
        {
            var binding = new Binding(BindingAction.Keyboard, new(0, Keys: [0xA2, 0x4C]),
                ButtonVibration.Off, mode);
            var preset = Defaults.Presets[2] with { Bindings = Defaults.Presets[2].Bindings.Add(Buttons.LT, binding) };
            var sim = new Simulation { Settings = Defaults with { Presets = [preset], ActivePreset = preset.Id } };
            sim.Step();
            sim.Step(pad);
            Equal(0, sim.Io.RepeatedKeys.Length);
            if (mode != KeyTrigger.Once)
                True(sim.Io.HeldKeys.SequenceEqual(new ushort[] { 0xA2, 0x4C }));
            else
                Equal(0, sim.Io.HeldKeys.Length);
            sim.Step(pad, 299);
            Equal(0, sim.Io.RepeatedKeys.Length);
            sim.Step(pad, 1);
            if (mode == KeyTrigger.Repeat)
                Equal((ushort)0x4C, sim.Io.RepeatedKeys.Single());
            else
                Equal(0, sim.Io.RepeatedKeys.Length);
            Equal(mode == KeyTrigger.Once ? 1 : 0, sim.Io.Shortcuts.Count);
            sim.Step(default(Pad), 60);
            Equal(0, sim.Io.HeldKeys.Length + sim.Io.RepeatedKeys.Length);
        }
    }

    private static void MouseActionsAndTriggers()
    {
        var preset = Defaults.Presets[2] with
        {
            Bindings = Defaults.Presets[2].Bindings
                .Add(Buttons.A, new(BindingAction.RightClick, Trigger: KeyTrigger.Once))
                .Add(Buttons.B, new(BindingAction.MiddleClick, Trigger: KeyTrigger.Hold))
                .Add(Buttons.X, new(BindingAction.LeftClick, Trigger: KeyTrigger.Repeat))
                .Add(Buttons.Up, new(BindingAction.WheelUp, Trigger: KeyTrigger.Once))
                .Add(Buttons.Down, new(BindingAction.WheelDown, Trigger: KeyTrigger.Repeat))
        };
        True(preset.IsValid);
        True(!new Binding(BindingAction.WheelUp, Trigger: KeyTrigger.Hold).IsValid);

        var sim = new Simulation { Settings = Defaults with { Presets = [preset], ActivePreset = preset.Id } };
        sim.Step();
        sim.Step(new(Buttons.A));
        Equal(InputKind.RightClick, sim.Io.Inputs.Single());
        sim.Step();

        sim.Step(new(Buttons.B));
        Equal(MouseButtonFlags.Middle, sim.Io.HeldMouse);
        sim.Step(new(Buttons.B), 200);
        Equal(MouseButtonFlags.Middle, sim.Io.HeldMouse);
        sim.Io.Focus = null;
        sim.Step(new(Buttons.B));
        Equal(MouseButtonFlags.None, sim.Io.HeldMouse);
        sim.Io.Focus = new(1, 5, 2);
        sim.Step();

        sim.Step(new(Buttons.X));
        Equal(2, sim.Io.Inputs.Count);
        Equal(InputKind.Click, sim.Io.Inputs[^1]);
        sim.Step(new(Buttons.X), 299);
        Equal(2, sim.Io.Inputs.Count);
        sim.Step(new(Buttons.X), 1);
        Equal(3, sim.Io.Inputs.Count);
        Equal(InputKind.Click, sim.Io.Inputs[^1]);
        sim.Step();

        sim.Step(new(Buttons.Up));
        Equal((InputKind.Wheel, 1), sim.Io.WheelEvents.Single());
        sim.Step();

        sim.Step(new(Buttons.Down));
        Equal((InputKind.Wheel, -1), sim.Io.WheelEvents[^1]);
        sim.Step(new(Buttons.Down), 300);
        Equal(3, sim.Io.WheelEvents.Count);
        Equal((InputKind.Wheel, -1), sim.Io.WheelEvents[^1]);
    }

    private static void VibrationWithoutOutput()
    {
        var sim = new Simulation();
        var preset = Defaults.Presets[2] with { Bindings = Defaults.Presets[2].Bindings.Add(Buttons.View,
            new(BindingAction.Vibration, Vibration: ButtonVibration.Custom(VibrationMotors.RightGrip, 30, 70))) };
        sim.Settings = Defaults with { Presets = Defaults.Presets.SetItem(2, preset), ActivePreset = preset.Id };
        True(sim.Settings.IsValid);
        sim.Step();
        sim.Step(new Pad(Buttons.View));
        sim.Step(new Pad(Buttons.View), elapsed: 20);
        var motor = sim.Io.Motors.Single();
        Equal((ushort)0, motor.Left);
        True(motor.Right > 0);
        Equal(0, sim.Io.Shortcuts.Count + sim.Io.Inputs.Count);
    }

    private static void ShortcutEvents()
    {
        var events = WindowsIo.ShortcutEvents(new(0x5A, Modifiers.Control | Modifiers.Shift));
        var keyboard = events.Select(input => (input.Data.Keyboard.Key, input.Data.Keyboard.Flags)).ToArray();
        (ushort, uint)[] expected = [(0xA2, 0), (0xA0, 0), (0x5A, 0), (0x5A, 2), (0xA0, 2), (0xA2, 2)];
        True(events.All(input => input.Type == 1));
        True(keyboard.SequenceEqual(expected));
        for (int sent = 1; sent < events.Length; sent++)
        {
            var cleanup = WindowsIo.RemainingReleases(events, sent)!;
            var keys = cleanup.Select(input => input.Data.Keyboard.Key);
            ushort[] expectedKeys = sent switch
            {
                1 or 5 => [0xA2], 2 or 4 => [0xA0, 0xA2], _ => [0x5A, 0xA0, 0xA2]
            };
            True(keys.SequenceEqual(expectedKeys));
            True(cleanup.All(input => input.Data.Keyboard.Flags == 2));
        }
        Equal(1u, WindowsIo.ShortcutEvents(new(0x25))[0].Data.Keyboard.Flags);
        Equal(0u, WindowsIo.ShortcutEvents(new(0x31))[0].Data.Keyboard.Flags);
    }

    private static void NativeLayout()
    {
        Equal(40, Marshal.SizeOf<Native.Input>());
        Equal(16, Marshal.SizeOf<Native.XInputState>());
        Equal(4, Marshal.SizeOf<Native.Vibration>());
    }

    private static int Probe()
    {
        var log = new LocalLog(Path.Combine(AppContext.BaseDirectory, "probe"));
        using var detector = new WindowDetector(log);
        using var io = new WindowsIo(detector, log);
        Console.WriteLine($"当前桌面是否检测到可映射的前台窗口：{detector.Foreground().HasValue}");
        for (int slot = 0; slot < 4; slot++)
            Console.WriteLine($"XInput {slot}：{(io.Read(slot).HasValue ? "可读取" : "未连接")}");
        Console.WriteLine($"Windows GameInput 手柄：{Task.Run(io.DescribeGameInput).GetAwaiter().GetResult()}");
        return 0;
    }

    private static void True(bool result)
    {
        if (!result) throw new InvalidOperationException("预期条件成立。");
    }

    private static void Equal<T>(T expected, T actual)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
            throw new InvalidOperationException($"预期 {expected}，实际 {actual}。");
    }

    private sealed class Simulation
    {
        internal readonly SimulatedIo Io = new();
        internal readonly ControllerLoop Loop;
        internal Preferences Settings = Defaults;
        private double time;

        internal Simulation() => Loop = new(Io);

        internal LoopStatus Step() => Step(new Pad());

        internal LoopStatus Step(Pad? pad, double elapsed = 10, bool suspended = false, bool editingBindings = false,
            bool allowPreview = false, VibrationEffect? preview = null)
        {
            Io.Pads[0] = pad;
            if (Io.TriggerController is { } device)
                device.Input = pad;
            time += elapsed;
            return Loop.Tick(Settings, time, suspended, editingBindings, allowPreview, preview);
        }
    }

    private sealed class SimulatedIo : IControllerIo
    {
        internal Focus? Focus = new(1, 5, 1);
        internal readonly Pad?[] Pads = [default(Pad), null, null, null];
        internal readonly List<InputKind> Inputs = [];
        internal readonly List<(InputKind Kind, int Delta)> WheelEvents = [];
        internal readonly List<Shortcut> Shortcuts = [];
        internal readonly List<(int Slot, ushort Left, ushort Right)> Motors = [];
        internal bool StillCurrent = true, InputReady = true, SendSuccessful = true;
        internal ushort[] HeldKeys = [];
        internal ushort[] RepeatedKeys = [];
        internal MouseButtonFlags HeldMouse;
        internal Shortcut? FailedShortcut;
        internal SimulatedTriggerController? TriggerController;
        internal int Reads;

        public Focus? Foreground() => Focus;
        public bool StillForeground(Focus focus) => StillCurrent && Focus == focus;
        public Pad? Read(int slot) { Reads++; return Pads[slot]; }
        public ITriggerController? FindTriggerController() => TriggerController;

        public bool Send(InputKind kind, int x, int y)
        {
            Inputs.Add(kind);
            if (kind == InputKind.Wheel)
                WheelEvents.Add((kind, x));
            return SendSuccessful;
        }

        public bool ReleasePendingInput() => InputReady;
        public bool SetHeldKeys(IReadOnlyList<ushort>? keys = null, IReadOnlySet<ushort>? repeats = null)
        {
            HeldKeys = keys?.Distinct().ToArray() ?? [];
            RepeatedKeys = repeats?.ToArray() ?? [];
            return true;
        }
        public bool SetHeldMouse(MouseButtonFlags buttons = MouseButtonFlags.None)
        {
            HeldMouse = buttons;
            return true;
        }
        public bool SendShortcut(Shortcut shortcut)
        {
            Shortcuts.Add(shortcut);
            return SendSuccessful && shortcut != FailedShortcut;
        }
        public bool SetVibration(int slot, ushort left, ushort right)
        {
            Motors.Add((slot, left, right));
            return true;
        }
    }

    private sealed class SimulatedTriggerController : ITriggerController
    {
        public bool SupportsBackgroundVibration { get; set; } = true;
        public int? XInputSlot { get; set; } = 0;
        internal Pad? Input;
        internal bool CanVibrate = true;
        internal readonly List<RumbleState> Motors = [];

        public Pad? Read() => Input;
        public bool SetVibration(ushort leftGrip, ushort rightGrip, ushort leftTrigger, ushort rightTrigger)
        {
            Motors.Add(new(leftGrip, rightGrip, leftTrigger, rightTrigger));
            return CanVibrate;
        }
    }
}
