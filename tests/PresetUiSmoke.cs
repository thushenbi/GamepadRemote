using System.Reflection;
using System.Runtime.InteropServices;
using KindleController;
using KindleController.Core;
using Shortcut = KindleController.Core.Shortcut;

internal static class PresetUiSmoke
{
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern nint FindWindow(string className, string windowName);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PostMessage(nint hwnd, uint message, nint wParam, nint lParam);

    public static int Snapshot(string outputDir)
    {
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        Application.EnableVisualStyles();
        Directory.CreateDirectory(outputDir);
        var p0 = MappingPreset.Defaults[0];
        var updated = p0 with
        {
            Bindings = p0.Bindings
                .SetItem(Buttons.LT, new(BindingAction.PreviousPage, default, ButtonVibration.Custom(VibrationMotors.LeftTrigger | VibrationMotors.LeftGrip, 20, 55)))
                .SetItem(Buttons.RT, new(BindingAction.NextPage, default, ButtonVibration.Global()))
                .SetItem(Buttons.A, new(BindingAction.NextPage, default, ButtonVibration.Custom(VibrationMotors.BothGrips)))
                .SetItem(Buttons.B, new(BindingAction.PreviousPage, default, ButtonVibration.Custom(VibrationMotors.RightGrip, 30, 70)))
                .SetItem(Buttons.L3, new(BindingAction.LeftClick, default, ButtonVibration.Custom(VibrationMotors.LeftGrip, 25, 45)))
                .SetItem(Buttons.LeftStickRight, KindleController.Core.Binding.Key(0x27, trigger: KeyTrigger.Hold))
        };
        var prefs = new Preferences
        {
            GlobalVibrationMotors = VibrationMotors.RightTrigger | VibrationMotors.RightGrip,
            Presets = MappingPreset.Defaults.SetItem(0, updated)
        };
        using var form = new SettingsForm(prefs, _ => true, _ => { }, _ => { }, _ => { }, _ => { }, (_, _) => true, () => { });
        form.StartPosition = FormStartPosition.Manual;
        form.Location = new Point(-2000, -2000);
        form.Show();
        form.ShowStatus("已连接（支持扳机马达）", updated.Id, updated.Name, "已启用", false, true, "",
            new Polling.Snapshot(new LoopStatus(0, false, false, false, true)));
        Application.DoEvents();

        void Capture(string fileName)
        {
            using var bmp = new Bitmap(form.Width, form.Height);
            form.DrawToBitmap(bmp, new Rectangle(0, 0, form.Width, form.Height));
            bmp.Save(Path.Combine(outputDir, fileName), System.Drawing.Imaging.ImageFormat.Png);
        }

        form.SetViewModeForTest(CanvasViewMode.Mapping);
        form.SelectButtonForTest(Buttons.LT);
        Application.DoEvents();
        Capture("real-app-mapping.png");
        form.SelectButtonForTest(Buttons.RT);
        Application.DoEvents();
        Capture("real-app-follow-global.png");
        form.SelectGlobalForTest();
        Application.DoEvents();
        Capture("real-app-global.png");
        form.SelectButtonForTest(Buttons.LeftStickRight);
        Application.DoEvents();
        Capture("real-app-stick-direction.png");

        form.SetViewModeForTest(CanvasViewMode.Vibration);
        form.SelectButtonForTest(Buttons.LT);
        Application.DoEvents();
        Capture("real-app-vibration.png");

        form.SelectButtonForTest(Buttons.A);
        FindButton(form, "试震当前按键").PerformClick();
        Capture("real-app-both-grips.png");

        form.SetViewModeForTest(CanvasViewMode.Mapping);
        form.SelectButtonForTest(Buttons.X);
        InDialog<ShortcutCapture>(() => Find<Button>(form, b => b.AccessibleName == "录入按键…").PerformClick(), dialog =>
        {
            dialog.ClickVirtualKeyForTest(0xA2); // Left Ctrl
            dialog.ClickVirtualKeyForTest(0x43); // C
            Application.DoEvents();
            using var bmp = new Bitmap(dialog.Width, dialog.Height);
            dialog.DrawToBitmap(bmp, new Rectangle(0, 0, dialog.Width, dialog.Height));
            bmp.Save(Path.Combine(outputDir, "real-app-picker.png"), System.Drawing.Imaging.ImageFormat.Png);
            FindButton(dialog, "取消").PerformClick();
        });
        return 0;
    }

    public static int Run()
    {
        string directory = Path.Combine(Path.GetTempPath(), $"KindleController.Presets.{Guid.NewGuid():N}");
        try
        {
            var file = new PreferencesFile(Path.Combine(directory, "settings.json"));
            file.Save(new Preferences { Enabled = false });
            using (var tray = new TrayContext(directory, new LocalLog(directory)))
            {
                var menu = GetMenu(tray);
                GetPresetItems(menu)[1].PerformClick();
                Require(GetPresetItems(menu)[1].Checked && file.Load().ActivePreset == MappingPreset.Defaults[1].Id,
                    "托盘切换未保存");
                menu.Items[0].PerformClick();
                var settings = Application.OpenForms.OfType<SettingsForm>().Single();
                var picker = Find<ComboBox>(settings, control => control.AccessibleName == "编辑预设");
                Require(picker.SelectedIndex == 1, "设置页未选中当前预设");
                Require(!Descendants(settings).Any(control => control.AccessibleName == "震动模式"),
                    "旧版底部震动模式下拉框仍存在");
                settings.SelectGlobalForTest();
                // Default global is BothGrips (LeftGrip | RightGrip). Toggle LeftTrigger ON and RightGrip OFF -> LeftTrigger | LeftGrip
                Find<Button>(settings, button => button.AccessibleName == "全局震动_左扳机").PerformClick();
                Find<Button>(settings, button => button.AccessibleName == "全局震动_右握把").PerformClick();
                Require(file.Load().GlobalVibrationMotors == VibrationMotors.BothGrips, "全局震动在保存前已生效");
                Require(Find<Button>(settings, b => b.AccessibleName == "试震全局默认效果").Visible,
                    "全局试震按钮未显示");
                picker.SelectedIndex = 2;
                Require(!Descendants(settings).Any(control => control.Text is "选择窗口…" or "目标窗口状态"),
                    "设置页仍显示窗口关联");
                settings.SetViewModeForTest(CanvasViewMode.Vibration);
                settings.SetViewModeForTest(CanvasViewMode.Mapping);
                foreach (var (button, key) in new[] { (Buttons.LeftStickRight, Keys.Right), (Buttons.RightStickUp, Keys.W), (Buttons.LT, Keys.F6) })
                {
                    settings.SelectButtonForTest(button);
                    var mapBox = Find<Button>(settings, control => control.AccessibleName == "当前按键映射");
                    Require(mapBox.Text.Contains("未绑定"), "空白预设已绑定按键");
                    InDialog<ShortcutCapture>(() => Find<Button>(settings, b => b.AccessibleName == "录入按键…").PerformClick(), capture =>
                    {
                        var message = Message.Create(capture.Handle, 0x100, (nint)key, 0);
                        Require(capture.PreFilterMessage(ref message), "按键未接收键盘录入");
                        FindButton(capture, "确定").PerformClick();
                    });
                    var holdBtn = Find<Button>(settings, b => b.AccessibleName == "触发方式_按住保持");
                    var repeatBtn = Find<Button>(settings, b => b.AccessibleName == "触发方式_按住连发");
                    Require(holdBtn.Visible && repeatBtn.Visible && holdBtn.BackColor == Color.FromArgb(14, 165, 233),
                        "键盘映射的默认触发方式不是按住保持");
                    if (button == Buttons.LT)
                        repeatBtn.PerformClick();
                }

                settings.SelectButtonForTest(Buttons.X);
                InDialog<ShortcutCapture>(() => Find<Button>(settings, b => b.AccessibleName == "当前按键映射").PerformClick(), capture =>
                {
                    var key = Message.Create(capture.Handle, 0x100, (nint)Keys.Z, 0);
                    Require(capture.PreFilterMessage(ref key), "录入窗口未接收按键");
                    FindButton(capture, "确定").PerformClick();
                });
                // Click Follow Global first, then toggle RightGrip to test smooth FollowGlobal -> Custom handoff,
                // then toggle LeftTrigger and LeftGrip off leaving RightGrip + RightTrigger -> verify multi-select!
                Find<Button>(settings, button => button.AccessibleName == "震动模式_跟随全局").PerformClick();
                Find<Button>(settings, button => button.AccessibleName == "震动目标_右握把").PerformClick();
                var customVib = Find<CheckBox>(settings, cb => cb.AccessibleName == "单独调节震动参数");
                customVib.Checked = true;
                Find<NumericUpDown>(settings, num => num.AccessibleName == "强度（%）").Value = 45;
                Find<NumericUpDown>(settings, num => num.AccessibleName == "时长（ms）").Value = 95;

                settings.SelectButtonForTest(Buttons.View);
                Find<Button>(settings, button => button.AccessibleName == "震动目标_左握把").PerformClick();
                Find<Button>(settings, button => button.AccessibleName == "震动目标_左扳机").PerformClick();

                // Test virtual mouse selection (RightClick + Hold)
                settings.SelectButtonForTest(Buttons.R3);
                InDialog<ShortcutCapture>(() => Find<Button>(settings, b => b.AccessibleName == "录入按键…").PerformClick(), capture =>
                {
                    capture.SelectActionForTest(BindingAction.RightClick);
                    FindButton(capture, "确定").PerformClick();
                });
                Find<Button>(settings, b => b.AccessibleName == "触发方式_按住保持").PerformClick();

                // Test virtual keyboard click-to-combine (Right Ctrl + Right Shift + Left Win)
                settings.SelectButtonForTest(Buttons.Y);
                InDialog<ShortcutCapture>(() => Find<Button>(settings, b => b.AccessibleName == "录入按键…").PerformClick(), capture =>
                {
                    capture.ClickVirtualKeyForTest(0xA3); // Right Ctrl
                    capture.ClickVirtualKeyForTest(0xA1); // Right Shift
                    capture.ClickVirtualKeyForTest(0x5B); // Left Win
                    FindButton(capture, "确定").PerformClick();
                });
                Find<Button>(settings, b => b.AccessibleName == "保存设置").PerformClick();

                var loaded = file.Load();
                Require(loaded.ActivePreset == MappingPreset.Defaults[1].Id, "保存影响了当前预设");
                Require(loaded.GlobalVibrationMotors == (VibrationMotors.LeftTrigger | VibrationMotors.LeftGrip),
                    "全局默认震动多选组合未保存");
                Require(loaded.Presets[2].Bindings[Buttons.X].Shortcut == new Shortcut(0x5A), "录入的按键未保存");
                Require(loaded.Presets[2].Bindings[Buttons.X].Vibration ==
                    ButtonVibration.Custom(VibrationMotors.LeftTrigger | VibrationMotors.LeftGrip | VibrationMotors.RightGrip, 45, 95),
                    "跟随全局转自定义多选震动未保存");
                var heldBinding = loaded.Presets[2].Bindings[Buttons.Y];
                Require(heldBinding.Trigger == KeyTrigger.Hold && heldBinding.Shortcut.OutputKeys().SequenceEqual(new ushort[] { 0xA3, 0xA1, 0x5B }),
                    "虚拟键盘点选组合键和按住保持未保存");
                Require(loaded.Presets[2].Bindings[Buttons.R3] is
                    { Action: BindingAction.RightClick, Trigger: KeyTrigger.Hold }, "鼠标右键和按住保持未保存");
                Require(loaded.Presets[2].Bindings[Buttons.View] is
                    { Action: BindingAction.Vibration, Vibration: { FollowGlobal: false, Motors: VibrationMotors.LeftTrigger | VibrationMotors.LeftGrip } },
                    "独立多马达震动未保存");
                Require(loaded.Presets[2].Bindings[Buttons.LeftStickRight] == KindleController.Core.Binding.Key(0x27, trigger: KeyTrigger.Hold) &&
                    loaded.Presets[2].Bindings[Buttons.RightStickUp] == KindleController.Core.Binding.Key(0x57, trigger: KeyTrigger.Hold), "左右摇杆方向未保存");
                Require(loaded.Presets[2].Bindings[Buttons.LT].Trigger == KeyTrigger.Repeat, "扳机连发未保存");
                Require(loaded.Presets[0].Bindings[Buttons.LeftStickRight].Action == BindingAction.MovePointer, "编辑其他预设时覆盖了鼠标映射");
                Require(loaded.Presets[1].Bindings[Buttons.A].Shortcut == new Shortcut(0x31), "保存覆盖了另一套预设");
                Require(GetPresetItems(menu)[1].Checked, "编辑其他预设时改变了托盘选中项");
            }

            using (var reopened = new TrayContext(directory, new LocalLog(directory)))
            {
                var menu = GetMenu(reopened);
                Require(GetPresetItems(menu)[1].Checked, "重新启动未恢复上次选中的预设");
                menu.Items[0].PerformClick();
                var settings = Application.OpenForms.OfType<SettingsForm>().Single();
                Require(file.Load().GlobalVibrationMotors == (VibrationMotors.LeftTrigger | VibrationMotors.LeftGrip),
                    "重新启动未恢复全局震动多选组合");
                var picker = Find<ComboBox>(settings, control => control.AccessibleName == "编辑预设");
                picker.SelectedIndex = 2;
                settings.SelectButtonForTest(Buttons.LeftStickRight);
                Require(Find<Button>(settings, b => b.AccessibleName == "触发方式_按住保持").BackColor == Color.FromArgb(14, 165, 233),
                    "重新启动未恢复摇杆映射");
                settings.SelectButtonForTest(Buttons.X);
                Require(Find<CheckBox>(settings, cb => cb.AccessibleName == "单独调节震动参数").Checked,
                    "重新启动未恢复单键自定义震动参数");
                var save = Find<Button>(settings, b => b.AccessibleName == "保存设置");
                var delete = FindButton(settings, "删除");
                EnterName(settings, "新建空白…", "新应用");
                Require(picker.Items.Count == 4 && GetPresetItems(menu).Length == 3, "新预设在保存前已应用");
                picker.SelectedIndex = 0;
                EnterName(settings, "复制…", "阅读副本");
                EnterName(settings, "改名…", "夜间阅读");
                GetPresetItems(menu)[0].PerformClick();
                save.PerformClick();

                var loaded = file.Load();
                var empty = loaded.Presets[3];
                var copy = loaded.Presets[4];
                Require(loaded.Presets[2].Bindings[Buttons.LeftStickRight].Shortcut == new Shortcut(0x27), "取消编辑时覆盖了左摇杆映射");
                Require(loaded.Presets.Length == 5 && GetPresetItems(menu).Length == 5, "托盘未反映新增预设");
                Require(empty.Name == "新应用" && empty.Bindings.IsEmpty, "空白预设包含映射");
                Require(copy.Name == "夜间阅读" && copy.Id != loaded.Presets[0].Id &&
                    copy.Bindings.OrderBy(entry => entry.Key)
                        .SequenceEqual(loaded.Presets[0].Bindings.OrderBy(entry => entry.Key)), "复制或改名失败");
                Require(loaded.ActivePreset == loaded.Presets[0].Id, "保存覆盖了设置页打开期间的托盘切换");

                picker.SelectedIndex = 0;
                delete.PerformClick();
                using (File.Open(Path.Combine(directory, "settings.json"), FileMode.Open, FileAccess.Read, FileShare.Read))
                    SaveWithLockedFile(save);
                Require(file.Load().ActivePreset == loaded.ActivePreset && GetPresetItems(menu)[0].Checked,
                    "保存失败时更改了当前预设");
                save.PerformClick();
                Require(file.Load().ActivePreset is null && GetPresetItems(menu).All(item => !item.Checked),
                    "删除当前预设后自动选择了其他预设");
                Require(Descendants(settings).Any(control => control.Text == "当前预设：未选择预设"), "设置页未显示当前选择已清空");
                GetPresetItems(menu)[^1].PerformClick();
                Require(file.Load().ActivePreset == copy.Id, "无法手动选择副本");
                while (picker.Items.Count > 0)
                    delete.PerformClick();
                save.PerformClick();
                Require(file.Load().Presets.IsEmpty && GetPresetItems(menu).Length == 0, "删空后托盘仍显示预设");
            }

            using (var reopened = new TrayContext(directory, new LocalLog(directory)))
            {
                var menu = GetMenu(reopened);
                Require(GetPresetItems(menu).Length == 0 && file.Load().ActivePreset is null, "重启后空列表未保留");
                menu.Items[0].PerformClick();
                var settings = Application.OpenForms.OfType<SettingsForm>().Single();
                Require(!FindButton(settings, "删除").Enabled, "没有预设时仍可删除预设");
                EnterName(settings, "新建空白…", "重新开始");
                Find<Button>(settings, b => b.AccessibleName == "保存设置").PerformClick();
                Require(file.Load().ActivePreset is null && GetPresetItems(menu).Length == 1, "新建后自动启用预设");
                GetPresetItems(menu).Single().PerformClick();
                var loaded = file.Load();
                Require(loaded.ActivePreset == loaded.Presets.Single().Id && !loaded.Enabled,
                    "手动选择未保存或覆盖了暂停状态");
            }
            using (var reopened = new TrayContext(directory, new LocalLog(directory)))
            {
                var menu = GetMenu(reopened);
                menu.Items[0].PerformClick();
                var settings = Application.OpenForms.OfType<SettingsForm>().Single();
                EnterName(settings, "新建空白…", "第二预设");
                FindButton(settings, "设为当前使用").PerformClick();
                var loaded = file.Load();
                Require(loaded.ActivePreset == loaded.Presets[1].Id && GetPresetItems(menu)[1].Checked,
                    "设置页一键切换当前预设未生效");
            }
            Console.WriteLine("通过  预设管理、托盘切换、录入按键、左右摇杆方向设置、试震及重启恢复设置");
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(ex);
            return 1;
        }
        finally
        {
            if (Directory.Exists(directory))
            {
                foreach (string name in new[] { "settings.json", "settings.json.tmp", "KindleController.log", "KindleController.log.1" })
                    File.Delete(Path.Combine(directory, name));
                Directory.Delete(directory);
            }
        }
    }

    private static void SaveWithLockedFile(Button save)
    {
        using var timer = new System.Windows.Forms.Timer { Interval = 50 };
        bool dismissed = false;
        timer.Tick += (_, _) =>
        {
            nint dialog = FindWindow("#32770", "KindleController");
            if (dialog == 0 || Native.GetWindowThreadProcessId(dialog, out uint process) == 0 ||
                process != (uint)Environment.ProcessId)
                return;
            dismissed = PostMessage(dialog, 0x0010, 0, 0); // WM_CLOSE
            if (dismissed)
                timer.Stop();
        };
        timer.Start();
        save.PerformClick();
        Require(dismissed, "保存失败时未提示");
    }

    private static void EnterName(SettingsForm settings, string button, string name) =>
        InDialog<PresetNameForm>(() => FindButton(settings, button).PerformClick(), dialog =>
        {
            Find<TextBox>(dialog, control => control.AccessibleName == "预设名称").Text = name;
            FindButton(dialog, "确定").PerformClick();
        });

    private static ContextMenuStrip GetMenu(TrayContext tray) =>
        (ContextMenuStrip)typeof(TrayContext).GetField("menu", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(tray)!;

    private static ToolStripMenuItem[] GetPresetItems(ContextMenuStrip menu) =>
        menu.Items.OfType<ToolStripMenuItem>().Single(item => item.Text == "切换预设")
            .DropDownItems.OfType<ToolStripMenuItem>().ToArray();

    private static Button FindButton(Control parent, string text) => Find<Button>(parent, button => button.Text == text);

    private static T Find<T>(Control parent, Func<T, bool> predicate) where T : Control =>
        Descendants(parent).OfType<T>().Single(predicate);

    private static IEnumerable<Control> Descendants(Control parent)
    {
        foreach (Control child in parent.Controls)
        {
            yield return child;
            foreach (var descendant in Descendants(child))
                yield return descendant;
        }
    }

    private static void InDialog<T>(Action open, Action<T> interact) where T : Form
    {
        using var timer = new System.Windows.Forms.Timer { Interval = 50 };
        bool seen = false;
        Exception? failure = null;
        timer.Tick += (_, _) =>
        {
            if (Application.OpenForms.OfType<T>().SingleOrDefault() is not { } dialog)
                return;
            timer.Stop();
            seen = true;
            try
            {
                interact(dialog);
            }
            catch (Exception ex)
            {
                failure = ex;
                dialog.Close();
            }
        };
        timer.Start();
        open();
        if (failure is not null)
            throw new InvalidOperationException($"界面操作失败（{typeof(T).Name}）", failure);
        Require(seen, $"未打开预期窗口（{typeof(T).Name}）");
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(message);
    }
}
