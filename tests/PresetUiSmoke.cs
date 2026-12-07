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
                var vibration = Find<ComboBox>(settings, control => control.AccessibleName == "震动模式");
                Require(vibration.SelectedIndex == 0, "默认震动模式异常");
                vibration.SelectedIndex = 1;
                Require(file.Load().VibrationMode == VibrationMode.Grips, "震动模式在保存前已生效");
                Require(FindButton(settings, "试左侧").Visible && FindButton(settings, "试右侧").Visible,
                    "试震按钮未显示");
                picker.SelectedIndex = 2;
                Require(!Descendants(settings).Any(control => control.Text is "选择窗口…" or "目标窗口状态"),
                    "设置页仍显示窗口关联");
                InDialog<BindingsForm>(() => FindButton(settings, "编辑按键…").PerformClick(), editor =>
                {
                    var stick = Find<ComboBox>(editor, control => control.AccessibleName == "左摇杆方向");
                    Require(stick.SelectedIndex == (int)LeftStickMode.Disabled, "空白预设已绑定左摇杆方向");
                    stick.SelectedIndex = (int)LeftStickMode.ArrowKeys;
                    var list = Find<ListView>(editor, _ => true);
                    list.Items.Cast<ListViewItem>().Single(item => item.Text == "X").Selected = true;
                    InDialog<ShortcutCapture>(() => FindButton(editor, "录入按键…").PerformClick(), capture =>
                    {
                        var key = Message.Create(capture.Handle, 0x100, (nint)Keys.Z, 0);
                        Require(capture.PreFilterMessage(ref key), "录入窗口未接收按键");
                        FindButton(capture, "确定").PerformClick();
                    });
                    FindButton(editor, "确定").PerformClick();
                });
                FindButton(settings, "保存设置").PerformClick();

                var loaded = file.Load();
                Require(loaded.ActivePreset == MappingPreset.Defaults[1].Id, "保存影响了当前预设");
                Require(loaded.VibrationMode == VibrationMode.Triggers, "震动模式未保存");
                Require(loaded.Presets[2].Bindings[Buttons.X].Shortcut == new Shortcut(0x5A), "录入的按键未保存");
                Require(loaded.Presets[2].EffectiveLeftStick == LeftStickMode.ArrowKeys, "左摇杆方向键未保存");
                Require(loaded.Presets[0].EffectiveLeftStick == LeftStickMode.Mouse, "编辑其他预设时覆盖了鼠标映射");
                Require(loaded.Presets[1].Bindings[Buttons.A].Shortcut == new Shortcut(0x31), "保存覆盖了另一套预设");
                Require(GetPresetItems(menu)[1].Checked, "编辑其他预设时改变了托盘选中项");
            }

            using (var reopened = new TrayContext(directory, new LocalLog(directory)))
            {
                var menu = GetMenu(reopened);
                Require(GetPresetItems(menu)[1].Checked, "重新启动未恢复上次选中的预设");
                menu.Items[0].PerformClick();
                var settings = Application.OpenForms.OfType<SettingsForm>().Single();
                Require(Find<ComboBox>(settings, control => control.AccessibleName == "震动模式").SelectedIndex == 1,
                    "重新启动未恢复震动模式");
                var picker = Find<ComboBox>(settings, control => control.AccessibleName == "编辑预设");
                picker.SelectedIndex = 2;
                InDialog<BindingsForm>(() => FindButton(settings, "编辑按键…").PerformClick(), editor =>
                {
                    var stick = Find<ComboBox>(editor, control => control.AccessibleName == "左摇杆方向");
                    Require(stick.SelectedIndex == (int)LeftStickMode.ArrowKeys, "重新启动未恢复左摇杆方向键");
                    stick.SelectedIndex = (int)LeftStickMode.Mouse;
                    FindButton(editor, "取消").PerformClick();
                });
                var save = FindButton(settings, "保存设置");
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
                Require(loaded.Presets[2].EffectiveLeftStick == LeftStickMode.ArrowKeys, "取消编辑时覆盖了左摇杆映射");
                Require(loaded.Presets.Length == 5 && GetPresetItems(menu).Length == 5, "托盘未反映新增预设");
                Require(empty.Name == "新应用" && empty.Bindings.IsEmpty && !empty.UseReadingSticks, "空白预设包含映射");
                Require(copy.Name == "夜间阅读" && copy.Id != loaded.Presets[0].Id && copy.UseReadingSticks &&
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
                Require(Descendants(settings).Any(control => control.Text == "未选择预设"), "设置页未显示当前选择已清空");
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
                Require(!FindButton(settings, "编辑按键…").Enabled, "没有预设时仍可打开按键编辑");
                EnterName(settings, "新建空白…", "重新开始");
                FindButton(settings, "保存设置").PerformClick();
                Require(file.Load().ActivePreset is null && GetPresetItems(menu).Length == 1, "新建后自动启用预设");
                GetPresetItems(menu).Single().PerformClick();
                var loaded = file.Load();
                Require(loaded.ActivePreset == loaded.Presets.Single().Id && !loaded.Enabled,
                    "手动选择未保存或覆盖了暂停状态");
            }
            Console.WriteLine("通过  预设管理、托盘切换、按键录入、左摇杆设置、试震及重启恢复设置");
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
