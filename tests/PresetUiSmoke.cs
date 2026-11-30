using System.Reflection;
using KindleController;
using KindleController.Core;
using Shortcut = KindleController.Core.Shortcut;

internal static class PresetUiSmoke
{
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
                Require(GetPresetItems(menu)[1].Checked && file.Load().ActivePreset == 2, "托盘切换未保存");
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
                Require(loaded.ActivePreset == 2, "保存影响了当前预设");
                Require(loaded.VibrationMode == VibrationMode.Triggers, "震动模式未保存");
                Require(loaded.Presets.Custom.Bindings[Buttons.X].Shortcut == new Shortcut(0x5A), "录入的按键未保存");
                Require(loaded.Presets.Lightroom.Bindings[Buttons.A].Shortcut == new Shortcut(0x31), "保存覆盖了另一套预设");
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
            }
            Console.WriteLine("通过  托盘切换、设置页录入及保存、试震按钮、重启恢复预设与震动模式");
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
