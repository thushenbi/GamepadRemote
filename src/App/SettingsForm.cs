using KindleController.Core;

namespace KindleController;

internal sealed class SettingsForm : Form
{
    private readonly Label controller = StatusLabel();
    private readonly Label activePreset = StatusLabel();
    private readonly Label mapping = StatusLabel();
    private readonly Label notice = StatusLabel();
    private readonly Button enable, pause;
    private readonly TableLayoutPanel fields;
    private readonly NumericUpDown vibration, duration, mouse, left, scroll, right, trigger;

    public SettingsForm(Preferences settings, Func<Preferences, int, MappingPreset, bool> save,
        Action<bool> setEnabled, Action<bool> setEditingBindings, Action exit)
    {
        Text = "KindleController 设置";
        Icon = SystemIcons.Application;
        AutoScaleMode = AutoScaleMode.Dpi;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;

        fields = new TableLayoutPanel
        {
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 2,
            Padding = new Padding(16),
            Dock = DockStyle.Fill
        };
        fields.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        fields.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        Controls.Add(fields);

        AddRow("Xbox 手柄", controller);
        AddRow("当前预设", activePreset);
        AddRow("映射", mapping);
        var drafts = settings.Presets;
        var presetPicker = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList, Width = 220, AccessibleName = "编辑预设"
        };
        for (int number = 1; number <= 3; number++)
            presetPicker.Items.Add(PresetSet.Name(number));
        presetPicker.SelectedIndex = settings.ActivePreset - 1;
        int SelectedPreset() => presetPicker.SelectedIndex + 1;
        var presetControls = ButtonRow();
        presetControls.Controls.Add(presetPicker);
        presetControls.Controls.Add(MakeButton("编辑按键…", () =>
        {
            int number = SelectedPreset();
            var preset = drafts.Get(number);
            using var editor = new BindingsForm(number, preset.Bindings);
            setEditingBindings(true);
            try
            {
                if (editor.ShowDialog(this) == DialogResult.OK)
                    drafts = drafts.With(number, preset with { Bindings = editor.Bindings });
            }
            finally
            {
                setEditingBindings(false);
            }
        }));
        AddRow("编辑预设", presetControls);

        vibration = Number("震动强度（%）", 0, 100, settings.VibrationPercent);
        duration = Number("震动时长（毫秒）", 10, 250, settings.VibrationMilliseconds, 5);
        mouse = Number("鼠标满幅速度（像素/秒）", 100, 2500, settings.MouseSpeed, 50);
        left = Number("左摇杆死区（%）", 5, 60, settings.LeftDeadZone);
        scroll = Number("滚动满幅速度（格/秒）", 1, 20, settings.ScrollSpeed);
        right = Number("右摇杆死区（%）", 5, 60, settings.RightDeadZone);
        trigger = Number("扳机触发阈值（0–255）", 32, 250, settings.TriggerThreshold);
        var saved = StatusLabel();
        var buttons = ButtonRow();
        enable = MakeButton("启用映射", () => setEnabled(true));
        pause = MakeButton("暂停映射", () => setEnabled(false));
        buttons.Controls.AddRange([enable, pause, MakeButton("保存设置", () =>
        {
            int number = SelectedPreset();
            saved.Text = "";
            if (save(new Preferences
            {
                VibrationPercent = (int)vibration.Value, VibrationMilliseconds = (int)duration.Value,
                MouseSpeed = (int)mouse.Value, LeftDeadZone = (int)left.Value, ScrollSpeed = (int)scroll.Value,
                RightDeadZone = (int)right.Value, TriggerThreshold = (int)trigger.Value
            }, number, drafts.Get(number)))
                saved.Text = $"预设 {number} 已保存。";
        }), MakeButton("最小化到托盘", Hide), MakeButton("退出程序", exit)]);
        AddWide(buttons);
        AddWide(saved);
        notice.MaximumSize = new Size(460, 0);
        AddWide(notice);
        FormClosing += (_, e) =>
        {
            if (e.CloseReason is CloseReason.WindowsShutDown or CloseReason.ApplicationExitCall)
                return;
            e.Cancel = true;
            Hide();
        };
    }

    public void ShowStatus(string controllerText, string presetText, string mappingText,
        bool canEnable, bool canPause, string noticeText)
    {
        controller.Text = controllerText;
        activePreset.Text = presetText;
        mapping.Text = mappingText;
        enable.Enabled = canEnable;
        pause.Enabled = canPause;
        notice.Text = noticeText;
    }

    private static Label StatusLabel() => new()
    {
        AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(4, 6, 4, 6)
    };

    private NumericUpDown Number(string title, int minimum, int maximum, int value, int increment = 1)
    {
        var number = new NumericUpDown
        {
            Minimum = minimum, Maximum = maximum, Value = value, Increment = increment, Width = 110
        };
        AddRow(title, number);
        return number;
    }

    private void AddRow(string title, Control control)
    {
        int row = fields.RowCount++;
        var label = StatusLabel();
        label.Text = title;
        fields.Controls.Add(label, 0, row);
        fields.Controls.Add(control, 1, row);
    }

    private void AddWide(Control control)
    {
        fields.Controls.Add(control, 0, fields.RowCount++);
        fields.SetColumnSpan(control, 2);
    }

    private static FlowLayoutPanel ButtonRow() => new() { AutoSize = true, WrapContents = false };

    private static Button MakeButton(string text, Action action)
    {
        var button = new Button { Text = text, AutoSize = true, Padding = new Padding(4, 0, 4, 0) };
        button.Click += (_, _) => action();
        return button;
    }
}
