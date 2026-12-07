using System.Collections.Immutable;
using KindleController.Core;
using Binding = KindleController.Core.Binding;

namespace KindleController;

internal sealed class SettingsForm : Form
{
    private readonly Label controller = StatusLabel();
    private readonly Label activePreset = StatusLabel();
    private readonly Label mapping = StatusLabel();
    private readonly Label notice = StatusLabel();
    private readonly Label previewStatus = StatusLabel();
    private readonly Button enable, pause;
    private readonly Button previewLeft, previewRight;
    private readonly TableLayoutPanel fields;
    private readonly NumericUpDown vibration, duration, mouse, left, scroll, right, trigger;
    private readonly ComboBox vibrationMode;
    private readonly Func<int, VibrationEffect, bool> preview;
    private bool gripsAvailable, triggersAvailable;
    private int nextPreviewId;
    private int? pendingPreviewId;
    private string previewFeedback = "";

    private VibrationMode SelectedVibrationMode =>
        vibrationMode.SelectedIndex == 1 ? VibrationMode.Triggers : VibrationMode.Grips;

    public SettingsForm(Preferences settings, Func<Preferences, bool> save,
        Action<bool> setEnabled, Action<bool> setEditingBindings, Action<bool> setPreviewAvailable,
        Func<int, VibrationEffect, bool> preview, Action exit)
    {
        this.preview = preview;
        Text = "KindleController 设置";
        Icon = AppIcon.Default;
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
        activePreset.MaximumSize = new Size(460, 0);
        var saved = StatusLabel();

        void RefreshPresets(int selectedIndex)
        {
            presetPicker.Items.Clear();
            foreach (var preset in drafts)
                presetPicker.Items.Add(preset.Name);
            presetPicker.SelectedIndex = selectedIndex;
        }

        void SaveDraft(ImmutableArray<MappingPreset> updated, int selectedIndex)
        {
            drafts = updated;
            RefreshPresets(selectedIndex);
            saved.Text = "有未保存的预设改动。";
        }

        var add = MakeButton("新建空白…", () =>
        {
            if (PresetNameForm.Read(this, "新建空白预设", "") is { } name)
                SaveDraft(drafts.Add(new(Guid.NewGuid(), name,
                    ImmutableDictionary<Buttons, Binding>.Empty)), drafts.Length);
        });
        var copy = MakeButton("复制…", () =>
        {
            var preset = drafts[presetPicker.SelectedIndex];
            if (PresetNameForm.Read(this, "复制预设", preset.Name + " 副本") is { } name)
                SaveDraft(drafts.Add(preset with { Id = Guid.NewGuid(), Name = name }), drafts.Length);
        });
        var rename = MakeButton("改名…", () =>
        {
            int index = presetPicker.SelectedIndex;
            var preset = drafts[index];
            if (PresetNameForm.Read(this, "修改预设名称", preset.Name) is { } name && name != preset.Name)
                SaveDraft(drafts.SetItem(index, preset with { Name = name }), index);
        });
        var delete = MakeButton("删除", () =>
        {
            int index = presetPicker.SelectedIndex;
            SaveDraft(drafts.RemoveAt(index), Math.Min(index, drafts.Length - 2));
        });
        var edit = MakeButton("编辑按键…", () =>
        {
            int index = presetPicker.SelectedIndex;
            var preset = drafts[index];
            using var editor = new BindingsForm(preset);
            setEditingBindings(true);
            try
            {
                if (editor.ShowDialog(this) == DialogResult.OK)
                {
                    var leftStick = editor.LeftStick == preset.EffectiveLeftStick ? preset.LeftStick : editor.LeftStick;
                    SaveDraft(drafts.SetItem(index, preset with { Bindings = editor.Bindings, LeftStick = leftStick }), index);
                }
            }
            finally
            {
                setEditingBindings(false);
            }
        });
        void UpdatePresetButtons() => copy.Enabled = rename.Enabled = delete.Enabled = edit.Enabled =
            presetPicker.SelectedIndex >= 0;
        presetPicker.SelectedIndexChanged += (_, _) => UpdatePresetButtons();
        int initialIndex = settings.CurrentPreset is { } current ? drafts.IndexOf(current) : drafts.IsEmpty ? -1 : 0;
        RefreshPresets(initialIndex);
        UpdatePresetButtons();

        AddRow("管理预设", presetPicker);
        var presetButtons = ButtonRow();
        presetButtons.Controls.AddRange([add, copy, rename, delete, edit]);
        AddRow("", presetButtons);

        vibrationMode = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList, Width = 220, AccessibleName = "震动模式"
        };
        vibrationMode.Items.AddRange(["双握把同步短震", "同侧扳机轻震"]);
        vibrationMode.SelectedIndex = settings.VibrationMode == VibrationMode.Triggers ? 1 : 0;
        AddRow("震动模式", vibrationMode);
        vibration = Number("震动强度（%）", 0, 100, settings.VibrationPercent);
        duration = Number("震动时长（毫秒）", 10, 250, settings.VibrationMilliseconds, 5);
        previewLeft = MakeButton("试左侧", () => Preview(Buttons.LT));
        previewRight = MakeButton("试右侧", () => Preview(Buttons.RT));
        var previewButtons = ButtonRow();
        previewButtons.Controls.AddRange([previewLeft, previewRight]);
        AddRow("试震", previewButtons);
        previewStatus.MaximumSize = new Size(460, 0);
        AddWide(previewStatus);
        vibrationMode.SelectedIndexChanged += (_, _) =>
        {
            pendingPreviewId = null;
            previewFeedback = "";
            UpdatePreview();
        };
        mouse = Number("鼠标满幅速度（像素/秒）", 100, 2500, settings.MouseSpeed, 50);
        left = Number("左摇杆死区（%）", 5, 60, settings.LeftDeadZone);
        scroll = Number("滚动满幅速度（格/秒）", 1, 20, settings.ScrollSpeed);
        right = Number("右摇杆死区（%）", 5, 60, settings.RightDeadZone);
        trigger = Number("扳机触发阈值（0–255）", 32, 250, settings.TriggerThreshold);
        var buttons = ButtonRow();
        enable = MakeButton("启用映射", () => setEnabled(true));
        pause = MakeButton("暂停映射", () => setEnabled(false));
        buttons.Controls.AddRange([enable, pause, MakeButton("保存设置", () =>
        {
            if (save(new Preferences
            {
                VibrationMode = SelectedVibrationMode, VibrationPercent = (int)vibration.Value,
                VibrationMilliseconds = (int)duration.Value,
                MouseSpeed = (int)mouse.Value, LeftDeadZone = (int)left.Value, ScrollSpeed = (int)scroll.Value,
                RightDeadZone = (int)right.Value, TriggerThreshold = (int)trigger.Value,
                Presets = drafts
            }))
                saved.Text = "设置已保存。";
        }), MakeButton("最小化到托盘", Hide), MakeButton("退出程序", exit)]);
        AddWide(buttons);
        AddWide(saved);
        notice.MaximumSize = new Size(460, 0);
        AddWide(notice);
        Activated += (_, _) => setPreviewAvailable(true);
        Deactivate += (_, _) => setPreviewAvailable(false);
        VisibleChanged += (_, _) =>
        {
            if (!Visible)
                setPreviewAvailable(false);
        };
        FormClosing += (_, e) =>
        {
            if (e.CloseReason is CloseReason.WindowsShutDown or CloseReason.ApplicationExitCall)
                return;
            e.Cancel = true;
            Hide();
        };
        UpdatePreview();
    }

    public void ShowStatus(string controllerText, string presetText, string mappingText,
        bool canEnable, bool canPause, string noticeText, Polling.Snapshot snapshot)
    {
        controller.Text = controllerText;
        activePreset.Text = presetText;
        mapping.Text = mappingText;
        enable.Enabled = canEnable;
        pause.Enabled = canPause;
        notice.Text = noticeText;
        gripsAvailable = !snapshot.Failed && snapshot.Status.Slot.HasValue;
        triggersAvailable = !snapshot.Failed && snapshot.Status.TriggerConnected;
        if (pendingPreviewId.HasValue && pendingPreviewId == snapshot.PreviewId)
        {
            pendingPreviewId = null;
            previewFeedback = snapshot.Preview switch
            {
                PreviewResult.Started => "已发送试震。",
                PreviewResult.ZeroStrength => "当前震动强度为 0%。",
                PreviewResult.NoController => "手柄已断开或未被当前模式识别。",
                PreviewResult.Failed => "试震发送失败，请检查手柄连接。",
                _ => "请在设置窗口处于前台时试震。"
            };
        }
        UpdatePreview();
    }

    private void Preview(Buttons side)
    {
        var effect = new VibrationEffect(SelectedVibrationMode, side, (int)vibration.Value, (int)duration.Value);
        int id = ++nextPreviewId;
        if (preview(id, effect))
        {
            pendingPreviewId = id;
            previewFeedback = "";
        }
        else
        {
            pendingPreviewId = null;
            previewFeedback = "当前无法试震。";
        }
        UpdatePreview();
    }

    private void UpdatePreview()
    {
        bool triggers = SelectedVibrationMode == VibrationMode.Triggers;
        previewLeft.Enabled = previewRight.Enabled = triggers ? triggersAvailable : gripsAvailable;
        previewStatus.Text = previewLeft.Enabled ? previewFeedback :
            triggers && gripsAvailable ? "当前连接未检测到可用于扳机试震的手柄。" : "未检测到可试震的手柄。";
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

internal sealed class PresetNameForm : Form
{
    private readonly TextBox name = new() { Width = 260, MaxLength = 40, AccessibleName = "预设名称" };

    private PresetNameForm(string title, string initialName)
    {
        Text = title;
        Icon = AppIcon.Default;
        StartPosition = FormStartPosition.CenterParent;
        AutoScaleMode = AutoScaleMode.Dpi;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = false;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        var content = new FlowLayoutPanel
        {
            FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoSize = true,
            Padding = new Padding(12), Dock = DockStyle.Fill
        };
        name.Text = initialName;
        var ok = new Button { Text = "确定", AutoSize = true, DialogResult = DialogResult.OK };
        var cancel = new Button { Text = "取消", AutoSize = true, DialogResult = DialogResult.Cancel };
        var buttons = new FlowLayoutPanel { AutoSize = true };
        buttons.Controls.AddRange([ok, cancel]);
        content.Controls.AddRange([new Label { Text = "预设名称", AutoSize = true }, name, buttons]);
        Controls.Add(content);
        AcceptButton = ok;
        CancelButton = cancel;
        void ValidateName() => ok.Enabled = !string.IsNullOrWhiteSpace(name.Text) &&
            name.Text.Trim().Length <= name.MaxLength && !name.Text.Any(char.IsControl);
        name.TextChanged += (_, _) => ValidateName();
        Shown += (_, _) => { name.Focus(); name.SelectAll(); };
        ValidateName();
    }

    public static string? Read(Form owner, string title, string initialName)
    {
        using var dialog = new PresetNameForm(title, initialName);
        return dialog.ShowDialog(owner) == DialogResult.OK ? dialog.name.Text.Trim() : null;
    }
}
