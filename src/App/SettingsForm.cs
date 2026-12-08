using System.Collections.Immutable;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using KindleController.Core;
using Binding = KindleController.Core.Binding;
using Shortcut = KindleController.Core.Shortcut;

namespace KindleController;

internal sealed class SettingsForm : Form
{
    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(nint hwnd, int attr, ref int value, int size);

    private static readonly Color WindowBg = Color.FromArgb(18, 23, 34);
    private static readonly Color HeaderBg = Color.FromArgb(22, 28, 42);
    private static readonly Color SubBarBg = Color.FromArgb(19, 25, 38);
    private static readonly Color SidebarBg = Color.FromArgb(21, 27, 40);
    private static readonly Color CardBg = Color.FromArgb(27, 34, 50);
    private static readonly Color InputBg = Color.FromArgb(17, 22, 34);
    private static readonly Color BorderCol = Color.FromArgb(42, 53, 75);
    private static readonly Color TextPrimary = Color.FromArgb(234, 241, 252);
    private static readonly Color TextMuted = Color.FromArgb(142, 160, 188);
    private static readonly Color AccentCyan = Color.FromArgb(14, 165, 233);
    private static readonly Color AccentCyanSoft = Color.FromArgb(26, 56, 84);
    private static readonly Color AccentPurple = Color.FromArgb(139, 92, 246);
    private static readonly Color AccentEmerald = Color.FromArgb(16, 185, 129);
    private static readonly Color AccentAmber = Color.FromArgb(251, 191, 36);

    private static readonly (VibrationMotors Motor, string Label, Color Accent)[] MotorOptions =
    [
        (VibrationMotors.LeftTrigger, "左扳机", ControllerCanvasControl.CyanMotor),
        (VibrationMotors.RightTrigger, "右扳机", ControllerCanvasControl.AmberMotor),
        (VibrationMotors.LeftGrip, "左握把", ControllerCanvasControl.LeftGripMotor),
        (VibrationMotors.RightGrip, "右握把", ControllerCanvasControl.RightGripMotor)
    ];

    private static readonly (KeyTrigger Trigger, string Label)[] TriggerOptions =
    [
        (KeyTrigger.Once, "触发一次"),
        (KeyTrigger.Hold, "按住保持"),
        (KeyTrigger.Repeat, "按住连发")
    ];

    private static readonly (Buttons Button, string Title)[] ButtonTitles =
    [
        (Buttons.LT, "LT · 左扳机"), (Buttons.RT, "RT · 右扳机"),
        (Buttons.LB, "LB · 左肩键"), (Buttons.RB, "RB · 右肩键"),
        (Buttons.L3, "L3 · 左摇杆按下"), (Buttons.R3, "R3 · 右摇杆按下"),
        (Buttons.A, "A 键"), (Buttons.B, "B 键"), (Buttons.X, "X 键"), (Buttons.Y, "Y 键"),
        (Buttons.Up, "十字键 · 上"), (Buttons.Down, "十字键 · 下"),
        (Buttons.Left, "十字键 · 左"), (Buttons.Right, "十字键 · 右"),
        (Buttons.View, "View · 返回键"), (Buttons.Menu, "Menu · 菜单键"),
        (Buttons.LeftStickUp, "左摇杆 · 上"), (Buttons.LeftStickDown, "左摇杆 · 下"),
        (Buttons.LeftStickLeft, "左摇杆 · 左"), (Buttons.LeftStickRight, "左摇杆 · 右"),
        (Buttons.RightStickUp, "右摇杆 · 上"), (Buttons.RightStickDown, "右摇杆 · 下"),
        (Buttons.RightStickLeft, "右摇杆 · 左"), (Buttons.RightStickRight, "右摇杆 · 右")
    ];

    private readonly Func<int, VibrationEffect, bool> preview;
    private readonly Action<bool> setEditingBindings;
    private readonly Action<bool> setPreviewAvailable;
    private readonly Func<Preferences, bool> save;
    private readonly Action<Guid> activatePreset;
    private readonly ControllerCanvasControl canvas = new() { Dock = DockStyle.Fill };

    private readonly ComboBox presetPicker;
    private readonly Button activatePresetBtn, addPreset, copyPreset, renamePreset, deletePreset;
    private readonly Button mapViewBtn, vibViewBtn, followPadBtn, globalSettingsBtn;
    private readonly Label controllerBadge, viewHint, presetStatusLabel, mappingStatusLabel, footerStatus, noticeLabel;
    private readonly Button enableBtn, pauseBtn, saveBtn;

    // Global vibration controls (inside Global Parameters inspector)
    private readonly Dictionary<VibrationMotors, MotorToggleButton> globalMotorButtons = [];
    private readonly Button globalVibNoneBtn, testGlobalVibBtn;
    private readonly Label globalVibHint;
    private readonly TrackBar globalVibPercentTrack, globalVibMsTrack;
    private readonly NumericUpDown globalVibPercent, globalVibMs;

    // Inspector panels
    private readonly Panel inspectorHost;
    private readonly Label inspTitle, inspSubTag;
    private readonly Panel buttonInspector, globalInspector;

    // Button inspector controls
    private readonly Button mappingBox;
    private readonly Button recordKeyBtn, clearBindingBtn, resetBindingBtn, testButtonVibBtn;
    private readonly Button followGlobalBtn, noVibBtn;
    private readonly Control triggerSection;
    private readonly Dictionary<KeyTrigger, Button> triggerButtons = [];
    private readonly Label keyTriggerHint, chordHint, vibResolvedHint;
    private readonly Panel stickQuickCard;
    private readonly Label stickQuickTitle;
    private readonly Dictionary<VibrationMotors, MotorToggleButton> motorButtons = [];
    private readonly CheckBox customStrengthCheck;
    private readonly TrackBar buttonPercentTrack, buttonMsTrack;
    private readonly NumericUpDown buttonPercentNum, buttonMsNum;
    private readonly Panel triggerExtraCard, leftStickExtraCard, rightStickExtraCard;
    private readonly NumericUpDown triggerInlineNum, leftMouseInlineNum, leftDzInlineNum, rightScrollInlineNum, rightDzInlineNum;

    // Stick & Global parameter controls
    private readonly NumericUpDown globalMouseNum, globalLeftDzNum, globalScrollNum, globalRightDzNum, globalTriggerNum;

    private ImmutableArray<MappingPreset> drafts;
    private VibrationMotors globalMotors;
    private Guid? activePresetId;
    private string activePresetName = "未选择预设";
    private bool updatingUi;
    private bool dirty;
    private bool followPadSelection;
    private Buttons lastPressedButtons;
    private bool gripsAvailable, triggersAvailable, backgroundTriggers;
    private int nextPreviewId;
    private int? pendingPreviewId;
    private string previewFeedback = "";

    private MappingPreset? SelectedPreset =>
        presetPicker.SelectedIndex >= 0 && presetPicker.SelectedIndex < drafts.Length
            ? drafts[presetPicker.SelectedIndex] : null;

    public SettingsForm(Preferences settings, Func<Preferences, bool> save, Action<Guid> activatePreset,
        Action<bool> setEnabled, Action<bool> setEditingBindings, Action<bool> setPreviewAvailable,
        Func<int, VibrationEffect, bool> preview, Action exit)
    {
        this.save = save;
        this.activatePreset = activatePreset;
        this.preview = preview;
        this.setEditingBindings = setEditingBindings;
        this.setPreviewAvailable = setPreviewAvailable;
        drafts = settings.Presets;
        globalMotors = settings.GlobalVibrationMotors;
        activePresetId = settings.ActivePreset;
        activePresetName = settings.CurrentPreset?.Name ?? "未选择预设";

        SuspendLayout();

        Text = $"{Program.AppName} 设置";
        Icon = AppIcon.Default;
        AutoScaleDimensions = new SizeF(96f, 96f);
        AutoScaleMode = AutoScaleMode.Dpi;
        StartPosition = FormStartPosition.CenterScreen;
        MinimumSize = new Size(1080, 680);
        ClientSize = new Size(1240, 760);
        BackColor = WindowBg;
        ForeColor = TextPrimary;
        Font = new Font("Microsoft YaHei UI", 9f);

        // ===== 1. Top Header Bar (Preset Management + Connection Status) =====
        var header = new TableLayoutPanel
        {
            Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 2, RowCount = 1, BackColor = HeaderBg, Padding = new Padding(12, 8, 12, 8)
        };
        header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        header.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        header.Paint += (_, e) =>
        {
            using var pen = new Pen(BorderCol);
            e.Graphics.DrawLine(pen, 0, header.Height - 1, header.Width, header.Height - 1);
        };

        var headerLeft = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill, AutoSize = true, WrapContents = false, BackColor = Color.Transparent, Margin = Padding.Empty
        };
        presetPicker = StyledCombo(185, "编辑预设");
        activatePresetBtn = PrimaryButton("设为当前使用", ActivateSelectedPreset);
        addPreset = SmallButton("新建空白…", () =>
        {
            if (PresetNameForm.Read(this, "新建空白预设", "") is { } name)
                SaveDraft(drafts.Add(new(Guid.NewGuid(), name,
                    ImmutableDictionary<Buttons, Binding>.Empty)), drafts.Length);
        });
        copyPreset = SmallButton("复制…", () =>
        {
            if (SelectedPreset is not { } p)
                return;
            if (PresetNameForm.Read(this, "复制预设", p.Name + " 副本") is { } name)
                SaveDraft(drafts.Add(p with { Id = Guid.NewGuid(), Name = name }), drafts.Length);
        });
        renamePreset = SmallButton("改名…", () =>
        {
            if (SelectedPreset is not { } p)
                return;
            int idx = presetPicker.SelectedIndex;
            if (PresetNameForm.Read(this, "修改预设名称", p.Name) is { } name && name != p.Name)
                SaveDraft(drafts.SetItem(idx, p with { Name = name }), idx);
        });
        deletePreset = SmallButton("删除", () =>
        {
            if (presetPicker.SelectedIndex < 0)
                return;
            int idx = presetPicker.SelectedIndex;
            SaveDraft(drafts.RemoveAt(idx), Math.Min(idx, drafts.Length - 2));
        });
        headerLeft.Controls.AddRange([
            MutedLabel("预设", new Padding(0, 6, 6, 0)), presetPicker, activatePresetBtn, addPreset, copyPreset, renamePreset, deletePreset
        ]);

        var headerRight = new FlowLayoutPanel
        {
            AutoSize = true, WrapContents = false, BackColor = Color.Transparent, Margin = Padding.Empty
        };
        globalSettingsBtn = SmallButton("全局参数", () => SelectCanvasTarget(CanvasSelection.Global));
        controllerBadge = new Label
        {
            AutoSize = true, ForeColor = Color.FromArgb(167, 243, 208),
            BackColor = Color.FromArgb(20, 48, 44), Padding = new Padding(10, 4, 10, 4),
            Margin = new Padding(8, 2, 0, 0), Text = "Xbox：未连接"
        };
        headerRight.Controls.AddRange([globalSettingsBtn, controllerBadge]);
        header.Controls.Add(headerLeft, 0, 0);
        header.Controls.Add(headerRight, 1, 0);

        // ===== 2. Bottom Window Footer =====
        var footer = new TableLayoutPanel
        {
            Dock = DockStyle.Bottom, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 2, RowCount = 1, BackColor = HeaderBg, Padding = new Padding(12, 8, 12, 8)
        };
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        footer.Paint += (_, e) =>
        {
            using var pen = new Pen(BorderCol);
            e.Graphics.DrawLine(pen, 0, 0, footer.Width, 0);
        };

        var statusStack = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill, AutoSize = true, FlowDirection = FlowDirection.TopDown,
            WrapContents = false, BackColor = Color.Transparent, Margin = Padding.Empty
        };
        var statusTopLine = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = Padding.Empty };
        presetStatusLabel = MutedLabel("当前预设：—", new Padding(0, 0, 12, 0));
        mappingStatusLabel = MutedLabel("状态：—", new Padding(0, 0, 12, 0));
        footerStatus = new Label
        {
            AutoSize = true, ForeColor = AccentCyan, Margin = Padding.Empty, Text = ""
        };
        statusTopLine.Controls.AddRange([presetStatusLabel, mappingStatusLabel, footerStatus]);
        noticeLabel = new Label
        {
            AutoSize = true, ForeColor = AccentAmber, Margin = new Padding(0, 2, 0, 0), Text = ""
        };
        statusStack.Controls.AddRange([statusTopLine, noticeLabel]);

        var footerBtns = new FlowLayoutPanel
        {
            AutoSize = true, WrapContents = false, BackColor = Color.Transparent, Margin = Padding.Empty
        };
        enableBtn = SmallButton("启用映射", () => setEnabled(true));
        pauseBtn = SmallButton("暂停映射", () => setEnabled(false));
        saveBtn = PrimaryButton("保存设置", () =>
        {
            if (save(BuildPreferences()))
                ClearDirty("设置已保存。");
        });
        saveBtn.AccessibleName = "保存设置";
        var hideBtn = SmallButton("最小化到托盘", Hide);
        var exitBtn = SmallButton("退出程序", exit);
        footerBtns.Controls.AddRange([enableBtn, pauseBtn, saveBtn, hideBtn, exitBtn]);
        footer.Controls.Add(statusStack, 0, 0);
        footer.Controls.Add(footerBtns, 1, 0);

        // ===== 3. Right Inspector Sidebar =====
        var sidebar = new Panel
        {
            Dock = DockStyle.Right, Width = 396, BackColor = SidebarBg, Padding = new Padding(14, 12, 14, 8)
        };
        sidebar.Paint += (_, e) =>
        {
            using var pen = new Pen(BorderCol);
            e.Graphics.DrawLine(pen, 0, 0, 0, sidebar.Height);
        };

        var inspHeader = new FlowLayoutPanel
        {
            Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
            FlowDirection = FlowDirection.TopDown, WrapContents = false,
            BackColor = Color.Transparent, Padding = new Padding(0, 0, 0, 8)
        };
        inspTitle = new Label
        {
            Text = "LT · 左扳机", Font = new Font("Microsoft YaHei UI", 12f, FontStyle.Bold),
            ForeColor = TextPrimary, AutoSize = true, Margin = new Padding(0, 0, 0, 3)
        };
        inspSubTag = new Label
        {
            Text = "已映射", ForeColor = AccentCyan, AutoSize = true, Margin = Padding.Empty
        };
        inspHeader.Controls.AddRange([inspTitle, inspSubTag]);

        inspectorHost = new Panel { Dock = DockStyle.Fill, AutoScroll = true, BackColor = Color.Transparent };
        sidebar.Controls.Add(inspectorHost);
        sidebar.Controls.Add(inspHeader);

        // -- 3a. Button Inspector --
        buttonInspector = new FlowLayoutPanel
        {
            Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
            FlowDirection = FlowDirection.TopDown, WrapContents = false,
            BackColor = Color.Transparent, Padding = new Padding(0, 2, 0, 10)
        };

        // Card 1: Mapping (click directly to open Visual Keyboard + Mouse Picker)
        var mapCard = CreateCard("按键映射（点击直接设置键鼠）");
        mappingBox = new Button
        {
            Width = 324, Height = 44, FlatStyle = FlatStyle.Flat, Cursor = Cursors.Hand,
            BackColor = InputBg, ForeColor = TextPrimary, TextAlign = ContentAlignment.MiddleLeft,
            Padding = new Padding(10, 0, 10, 0), Margin = new Padding(0, 0, 0, 6),
            Font = new Font("Microsoft YaHei UI", 9.8f, FontStyle.Bold),
            Text = "未绑定（点击选择键盘或鼠标）", AccessibleName = "当前按键映射"
        };
        mappingBox.FlatAppearance.BorderColor = AccentCyan;
        mappingBox.FlatAppearance.BorderSize = 1;
        mappingBox.FlatAppearance.MouseOverBackColor = AccentCyanSoft;
        mappingBox.Click += (_, _) => CaptureShortcutForSelected();

        var mapBtnRow = new TableLayoutPanel
        {
            ColumnCount = 3, RowCount = 1, Width = 324, Height = 30, Margin = new Padding(0, 0, 0, 4),
            BackColor = Color.Transparent
        };
        mapBtnRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 42f));
        mapBtnRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 29f));
        mapBtnRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 29f));
        recordKeyBtn = PrimaryButton("设置键鼠…", CaptureShortcutForSelected);
        recordKeyBtn.AccessibleName = "录入按键…";
        clearBindingBtn = SmallButton("清除输出", ClearSelectedBinding);
        resetBindingBtn = SmallButton("恢复默认", ResetSelectedBinding);
        foreach (var b in new[] { recordKeyBtn, clearBindingBtn, resetBindingBtn })
        {
            b.AutoSize = false;
            b.Dock = DockStyle.Fill;
            b.Padding = Padding.Empty;
            b.Margin = new Padding(2, 0, 2, 0);
        }
        mapBtnRow.Controls.Add(recordKeyBtn, 0, 0);
        mapBtnRow.Controls.Add(clearBindingBtn, 1, 0);
        mapBtnRow.Controls.Add(resetBindingBtn, 2, 0);

        // Direct 3-button segmented trigger picker (no dropdown)
        var triggerWrap = new FlowLayoutPanel
        {
            AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
            FlowDirection = FlowDirection.TopDown, WrapContents = false,
            BackColor = Color.Transparent, Margin = new Padding(0, 4, 0, 2), Visible = false
        };
        triggerWrap.Controls.Add(MutedLabel("触发方式（点选即生效）", new Padding(0, 0, 0, 4)));
        var triggerGrid = new TableLayoutPanel
        {
            ColumnCount = 3, RowCount = 1, Width = 324, Height = 32, Margin = Padding.Empty,
            BackColor = Color.Transparent
        };
        for (int c = 0; c < 3; c++)
            triggerGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33.33f));
        for (int i = 0; i < TriggerOptions.Length; i++)
        {
            var (trig, label) = TriggerOptions[i];
            var btn = new Button
            {
                Text = label, Dock = DockStyle.Fill, FlatStyle = FlatStyle.Flat, Cursor = Cursors.Hand,
                Margin = new Padding(2, 0, 2, 0), Padding = Padding.Empty,
                Font = new Font("Microsoft YaHei UI", 8.6f, FontStyle.Bold),
                BackColor = InputBg, ForeColor = TextPrimary, AccessibleName = $"触发方式_{label}"
            };
            btn.FlatAppearance.BorderColor = BorderCol;
            btn.FlatAppearance.BorderSize = 1;
            btn.Click += (_, _) => OnKeyTriggerPicked(trig);
            triggerButtons[trig] = btn;
            triggerGrid.Controls.Add(btn, i, 0);
        }
        triggerWrap.Controls.Add(triggerGrid);
        triggerSection = triggerWrap;

        keyTriggerHint = MutedLabel("", new Padding(0, 3, 0, 2));
        keyTriggerHint.MaximumSize = new Size(322, 0);
        keyTriggerHint.Visible = false;

        chordHint = new Label
        {
            AutoSize = true, MaximumSize = new Size(322, 0), ForeColor = AccentAmber,
            Margin = new Padding(0, 4, 0, 0), Visible = false,
            Text = "LB、RB、Menu 单独绑定时在松开后触发，三键同按优先退出。"
        };
        mapCard.Controls.AddRange([mappingBox, mapBtnRow, triggerSection, keyTriggerHint, chordHint]);

        // Card 1b: Stick Quick-Apply Presets (shown when editing any stick direction)
        stickQuickCard = CreateCard("整根摇杆一键套用");
        stickQuickTitle = (Label)stickQuickCard.Controls[0];
        var stickQuickGrid = new TableLayoutPanel
        {
            ColumnCount = 3, RowCount = 2, Width = 324, Height = 64, Margin = new Padding(0, 2, 0, 0),
            BackColor = Color.Transparent
        };
        for (int c = 0; c < 3; c++)
            stickQuickGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33.33f));
        for (int r = 0; r < 2; r++)
            stickQuickGrid.RowStyles.Add(new RowStyle(SizeType.Percent, 50f));
        (string Label, Action Apply)[] stickPresets =
        [
            ("移动鼠标", () => ApplyStickPreset(StickPresetKind.MovePointer)),
            ("上下滚轮", () => ApplyStickPreset(StickPresetKind.ScrollPage)),
            ("方向键", () => ApplyStickPreset(StickPresetKind.Arrows)),
            ("WASD", () => ApplyStickPreset(StickPresetKind.Wasd)),
            ("清空摇杆", () => ApplyStickPreset(StickPresetKind.Clear))
        ];
        for (int i = 0; i < stickPresets.Length; i++)
        {
            var (label, apply) = stickPresets[i];
            var btn = new Button
            {
                Text = label, Dock = DockStyle.Fill, FlatStyle = FlatStyle.Flat, Cursor = Cursors.Hand,
                Margin = new Padding(2), Padding = Padding.Empty,
                Font = new Font("Microsoft YaHei UI", 8.4f),
                BackColor = InputBg, ForeColor = TextPrimary, AccessibleName = $"摇杆快捷_{label}"
            };
            btn.FlatAppearance.BorderColor = BorderCol;
            btn.FlatAppearance.BorderSize = 1;
            btn.Click += (_, _) => apply();
            stickQuickGrid.Controls.Add(btn, i % 3, i / 3);
        }
        stickQuickCard.Controls.Add(stickQuickGrid);
        stickQuickCard.Visible = false;

        // Card 2: Per-Button Vibration
        var vibCard = CreateCard("震动反馈（逐键独立配置）");
        var modeRow = new TableLayoutPanel
        {
            ColumnCount = 2, RowCount = 1, Width = 324, Height = 32, Margin = new Padding(0, 2, 0, 6),
            BackColor = Color.Transparent
        };
        modeRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));
        modeRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));

        followGlobalBtn = new Button
        {
            Text = "跟随全局", Dock = DockStyle.Fill, FlatStyle = FlatStyle.Flat, Cursor = Cursors.Hand,
            Margin = new Padding(0, 0, 3, 0), Padding = Padding.Empty,
            Font = new Font("Microsoft YaHei UI", 8.6f, FontStyle.Bold),
            BackColor = InputBg, ForeColor = TextPrimary, AccessibleName = "震动模式_跟随全局"
        };
        followGlobalBtn.FlatAppearance.BorderColor = BorderCol;
        followGlobalBtn.FlatAppearance.BorderSize = 1;
        followGlobalBtn.Click += (_, _) => OnFollowGlobalPicked();

        noVibBtn = new Button
        {
            Text = "无震动", Dock = DockStyle.Fill, FlatStyle = FlatStyle.Flat, Cursor = Cursors.Hand,
            Margin = new Padding(3, 0, 0, 0), Padding = Padding.Empty,
            Font = new Font("Microsoft YaHei UI", 8.6f, FontStyle.Bold),
            BackColor = InputBg, ForeColor = TextPrimary, AccessibleName = "震动模式_无震动"
        };
        noVibBtn.FlatAppearance.BorderColor = BorderCol;
        noVibBtn.FlatAppearance.BorderSize = 1;
        noVibBtn.Click += (_, _) => OnNoVibrationPicked();

        modeRow.Controls.Add(followGlobalBtn, 0, 0);
        modeRow.Controls.Add(noVibBtn, 1, 0);

        var motorHeaderRow = new TableLayoutPanel
        {
            ColumnCount = 2, RowCount = 1, Width = 324, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
            MinimumSize = new Size(324, 0), Margin = new Padding(0, 0, 0, 4),
            BackColor = Color.Transparent
        };
        motorHeaderRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
        motorHeaderRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        motorHeaderRow.Controls.Add(new Label
        {
            Text = "震动马达（2×2 多选）", ForeColor = TextMuted, AutoSize = true,
            Margin = new Padding(0, 2, 0, 2), Font = new Font("Microsoft YaHei UI", 8.2f)
        }, 0, 0);
        var gotoGlobalLink = new LinkLabel
        {
            Text = "去全局参数修改 →", AutoSize = true, LinkColor = AccentCyan, ActiveLinkColor = Color.White,
            VisitedLinkColor = AccentCyan, LinkBehavior = LinkBehavior.HoverUnderline,
            Font = new Font("Microsoft YaHei UI", 8.2f), Margin = new Padding(0, 2, 0, 2),
            AccessibleName = "前往全局震动参数"
        };
        gotoGlobalLink.LinkClicked += (_, _) => SelectCanvasTarget(CanvasSelection.Global);
        motorHeaderRow.Controls.Add(gotoGlobalLink, 1, 0);

        var motorGrid = CreateMotorGrid("震动目标", motorButtons, OnButtonMotorToggled);

        vibResolvedHint = new Label
        {
            AutoSize = true, MaximumSize = new Size(322, 0), ForeColor = TextMuted,
            Margin = new Padding(0, 0, 0, 4), Text = ""
        };
        customStrengthCheck = new CheckBox
        {
            Text = "单独调节此键强度与时长（取消则跟随全局）", AutoSize = true,
            ForeColor = TextPrimary, Margin = new Padding(0, 2, 0, 4), AccessibleName = "单独调节震动参数"
        };
        customStrengthCheck.CheckedChanged += (_, _) => OnCustomStrengthToggled();

        (buttonPercentTrack, buttonPercentNum, var pctRow) = SliderRow("强度 %", "强度（%）", 0, 100, 15, 1, OnButtonStrengthChanged);
        (buttonMsTrack, buttonMsNum, var msRow) = SliderRow("时长 ms", "时长（ms）", 10, 250, 60, 5, OnButtonStrengthChanged);
        testButtonVibBtn = PrimaryButton("试震当前按键", PreviewSelectedButton);
        testButtonVibBtn.AutoSize = false;
        testButtonVibBtn.Size = new Size(322, 32);
        testButtonVibBtn.Margin = new Padding(0, 6, 0, 0);

        vibCard.Controls.AddRange([modeRow, motorHeaderRow, motorGrid, vibResolvedHint, customStrengthCheck, pctRow, msRow, testButtonVibBtn]);

        // Card 3a: Contextual trigger threshold
        triggerExtraCard = CreateCard("扳机触发阈值（0–255）");
        triggerInlineNum = StyledNumber(32, 250, settings.TriggerThreshold, 1, "扳机触发阈值_快捷", 76);
        triggerInlineNum.ValueChanged += (_, _) => SyncTriggerThreshold((int)triggerInlineNum.Value);
        triggerExtraCard.Controls.Add(LabeledInline("触发阈值（越高需按越深）", triggerInlineNum));

        // Card 3b: Contextual left stick speed & deadzone
        leftStickExtraCard = CreateCard("左摇杆固定速度与死区");
        leftMouseInlineNum = StyledNumber(100, 2500, settings.MouseSpeed, 50, "左摇杆鼠标速度_快捷", 82);
        leftDzInlineNum = StyledNumber(5, 60, settings.LeftDeadZone, 1, "左摇杆死区_快捷", 82);
        leftMouseInlineNum.ValueChanged += (_, _) => SyncMouseSpeed((int)leftMouseInlineNum.Value);
        leftDzInlineNum.ValueChanged += (_, _) => SyncLeftDeadZone((int)leftDzInlineNum.Value);
        leftStickExtraCard.Controls.AddRange([
            LabeledInline("鼠标固定速度（像素/秒）", leftMouseInlineNum),
            LabeledInline("左摇杆死区（%）", leftDzInlineNum)
        ]);
        leftStickExtraCard.Visible = false;

        // Card 3c: Contextual right stick speed & deadzone
        rightStickExtraCard = CreateCard("右摇杆固定速度与死区");
        rightScrollInlineNum = StyledNumber(1, 20, settings.ScrollSpeed, 1, "右摇杆滚动速度_快捷", 82);
        rightDzInlineNum = StyledNumber(5, 60, settings.RightDeadZone, 1, "右摇杆死区_快捷", 82);
        rightScrollInlineNum.ValueChanged += (_, _) => SyncScrollSpeed((int)rightScrollInlineNum.Value);
        rightDzInlineNum.ValueChanged += (_, _) => SyncRightDeadZone((int)rightDzInlineNum.Value);
        rightStickExtraCard.Controls.AddRange([
            LabeledInline("滚动固定速度（格/秒）", rightScrollInlineNum),
            LabeledInline("右摇杆死区（%）", rightDzInlineNum)
        ]);
        rightStickExtraCard.Visible = false;

        buttonInspector.Controls.AddRange([mapCard, stickQuickCard, vibCard, triggerExtraCard, leftStickExtraCard, rightStickExtraCard]);

        // -- 3b. Global Settings Inspector --
        globalInspector = new FlowLayoutPanel
        {
            Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
            FlowDirection = FlowDirection.TopDown, WrapContents = false,
            BackColor = Color.Transparent, Padding = new Padding(0, 2, 0, 10), Visible = false
        };

        var globalVibCard = CreateCard("全局默认震动（供「跟随全局」按键使用）");
        var globalMotorGrid = CreateMotorGrid("全局震动", globalMotorButtons, OnGlobalMotorToggled);

        globalVibNoneBtn = new Button
        {
            Text = "清空（全局无震动）", Width = 324, Height = 30, FlatStyle = FlatStyle.Flat, Cursor = Cursors.Hand,
            BackColor = InputBg, ForeColor = TextMuted, Margin = new Padding(0, 0, 0, 6),
            Font = new Font("Microsoft YaHei UI", 8.4f), AccessibleName = "全局震动_无震动"
        };
        globalVibNoneBtn.FlatAppearance.BorderColor = BorderCol;
        globalVibNoneBtn.FlatAppearance.BorderSize = 1;
        globalVibNoneBtn.Click += (_, _) => OnGlobalClearMotors();

        globalVibHint = new Label
        {
            AutoSize = true, MaximumSize = new Size(322, 0), ForeColor = TextMuted,
            Margin = new Padding(0, 0, 0, 4), Text = ""
        };

        (globalVibPercentTrack, globalVibPercent, var globalPctRow) = SliderRow("默认强度", "全局震动强度", 0, 100, settings.VibrationPercent, 1, OnGlobalVibrationParamsChanged);
        (globalVibMsTrack, globalVibMs, var globalMsRow) = SliderRow("默认时长", "全局震动时长", 10, 250, settings.VibrationMilliseconds, 5, OnGlobalVibrationParamsChanged);

        testGlobalVibBtn = PrimaryButton("试震全局默认效果", PreviewGlobal);
        testGlobalVibBtn.AccessibleName = "试震全局默认效果";
        testGlobalVibBtn.AutoSize = false;
        testGlobalVibBtn.Size = new Size(322, 32);
        testGlobalVibBtn.Margin = new Padding(0, 6, 0, 0);

        globalVibCard.Controls.AddRange([globalMotorGrid, globalVibNoneBtn, globalVibHint, globalPctRow, globalMsRow, testGlobalVibBtn]);

        var globalCard = CreateCard("全局固定速度与死区参数");
        globalMouseNum = StyledNumber(100, 2500, settings.MouseSpeed, 50, "全局鼠标速度", 82);
        globalLeftDzNum = StyledNumber(5, 60, settings.LeftDeadZone, 1, "全局左摇杆死区", 82);
        globalScrollNum = StyledNumber(1, 20, settings.ScrollSpeed, 1, "全局滚动速度", 82);
        globalRightDzNum = StyledNumber(5, 60, settings.RightDeadZone, 1, "全局右摇杆死区", 82);
        globalTriggerNum = StyledNumber(32, 250, settings.TriggerThreshold, 1, "全局扳机阈值", 82);
        globalMouseNum.ValueChanged += (_, _) => SyncMouseSpeed((int)globalMouseNum.Value);
        globalLeftDzNum.ValueChanged += (_, _) => SyncLeftDeadZone((int)globalLeftDzNum.Value);
        globalScrollNum.ValueChanged += (_, _) => SyncScrollSpeed((int)globalScrollNum.Value);
        globalRightDzNum.ValueChanged += (_, _) => SyncRightDeadZone((int)globalRightDzNum.Value);
        globalTriggerNum.ValueChanged += (_, _) => SyncTriggerThreshold((int)globalTriggerNum.Value);
        globalCard.Controls.AddRange([
            LabeledInline("鼠标固定速度（像素/秒）", globalMouseNum),
            LabeledInline("左摇杆死区（%）", globalLeftDzNum),
            LabeledInline("滚动固定速度（格/秒）", globalScrollNum),
            LabeledInline("右摇杆死区（%）", globalRightDzNum),
            LabeledInline("扳机触发阈值（0–255）", globalTriggerNum)
        ]);
        globalInspector.Controls.AddRange([globalVibCard, globalCard]);

        inspectorHost.Controls.AddRange([buttonInspector, globalInspector]);

        // ===== 4. Center Workspace (View Switch Bar + Canvas + Bottom Global Vibration Bar) =====
        var centerContainer = new Panel { Dock = DockStyle.Fill, BackColor = WindowBg };

        var canvasTopBar = new TableLayoutPanel
        {
            Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 2, RowCount = 1, BackColor = SubBarBg, Padding = new Padding(14, 7, 14, 7)
        };
        canvasTopBar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        canvasTopBar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        canvasTopBar.Paint += (_, e) =>
        {
            using var pen = new Pen(BorderCol);
            e.Graphics.DrawLine(pen, 0, canvasTopBar.Height - 1, canvasTopBar.Width, canvasTopBar.Height - 1);
        };
        var viewToggleRow = new FlowLayoutPanel
        {
            AutoSize = true, WrapContents = false, BackColor = Color.Transparent, Margin = Padding.Empty
        };
        mapViewBtn = SegmentButton("映射视图", () => SetViewMode(CanvasViewMode.Mapping));
        vibViewBtn = SegmentButton("震动视图", () => SetViewMode(CanvasViewMode.Vibration));
        followPadBtn = SegmentButton("手柄定位", ToggleFollowPad);
        followPadBtn.Margin = new Padding(10, 1, 2, 1);
        viewToggleRow.Controls.AddRange([mapViewBtn, vibViewBtn, followPadBtn]);
        viewHint = new Label
        {
            Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleRight, ForeColor = TextMuted,
            Text = "点按键配键鼠与震动 · 开「手柄定位」按实体键直达"
        };
        canvasTopBar.Controls.Add(viewToggleRow, 0, 0);
        canvasTopBar.Controls.Add(viewHint, 1, 0);

        centerContainer.Controls.Add(canvas);
        centerContainer.Controls.Add(canvasTopBar);

        // Assemble root docking order (Fill added first, then Right, Top, Bottom)
        Controls.Add(centerContainer);
        Controls.Add(sidebar);
        Controls.Add(header);
        Controls.Add(footer);

        // Wire canvas events
        canvas.SelectionChanged += sel => SelectCanvasTarget(sel);
        canvas.ButtonDoubleClicked += btn =>
        {
            SelectCanvasTarget(CanvasSelection.ForButton(btn));
            CaptureShortcutForSelected();
        };
        canvas.MotorClicked += OnMotorHotspotClicked;

        presetPicker.SelectedIndexChanged += (_, _) =>
        {
            if (updatingUi) return;
            UpdatePresetButtons();
            RefreshCanvasAndInspector();
        };

        int initialIndex = settings.CurrentPreset is { } current ? drafts.IndexOf(current) : drafts.IsEmpty ? -1 : 0;
        RefreshPresets(initialIndex);
        UpdatePresetButtons();
        SetViewMode(CanvasViewMode.Mapping);
        StyleSegment(followPadBtn, false, AccentEmerald);
        SelectCanvasTarget(CanvasSelection.ForButton(Buttons.LT));

        HandleCreated += (_, _) => TryEnableDarkTitleBar();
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
        UpdatePreviewAvailability();

        ResumeLayout(false);
        PerformLayout();
    }

    internal void SelectButtonForTest(Buttons button) => SelectCanvasTarget(CanvasSelection.ForButton(button));
    internal void SelectGlobalForTest() => SelectCanvasTarget(CanvasSelection.Global);
    internal void SetViewModeForTest(CanvasViewMode mode) => SetViewMode(mode);

    private void ToggleFollowPad()
    {
        followPadSelection = !followPadSelection;
        StyleSegment(followPadBtn, followPadSelection, AccentEmerald);
        followPadBtn.Text = followPadSelection ? "● 手柄定位" : "手柄定位";
    }

    private void MarkDirty()
    {
        dirty = true;
        saveBtn.Text = "* 保存设置";
        saveBtn.FlatAppearance.BorderSize = 2;
        saveBtn.FlatAppearance.BorderColor = AccentAmber;
        footerStatus.ForeColor = AccentAmber;
        footerStatus.Text = "有未保存的改动（点击「保存设置」生效）。";
    }

    private void ClearDirty(string statusMessage)
    {
        dirty = false;
        saveBtn.Text = "保存设置";
        saveBtn.FlatAppearance.BorderSize = 0;
        footerStatus.ForeColor = AccentCyan;
        footerStatus.Text = statusMessage;
    }

    public void ShowStatus(string controllerText, Guid? currentActivePresetId, string presetText, string mappingText,
        bool canEnable, bool canPause, string noticeText, Polling.Snapshot snapshot)
    {
        bool prevGrips = gripsAvailable, prevTriggers = triggersAvailable, prevBackgroundTriggers = backgroundTriggers;
        Guid? prevActive = activePresetId;
        string prevActiveName = activePresetName;

        activePresetId = currentActivePresetId;
        activePresetName = presetText;
        bool connected = !snapshot.Failed && (snapshot.Status.Slot.HasValue || snapshot.Status.TriggerConnected);
        controllerBadge.Text = connected ? $"Xbox：{controllerText}" : "手柄未连接（请按西瓜键开机）";
        controllerBadge.ForeColor = connected ? Color.FromArgb(167, 243, 208) : Color.FromArgb(252, 165, 165);
        controllerBadge.BackColor = connected ? Color.FromArgb(20, 48, 44) : Color.FromArgb(56, 26, 32);

        presetStatusLabel.Text = $"当前预设：{presetText}";
        mappingStatusLabel.Text = $"状态：{mappingText}";
        enableBtn.Enabled = canEnable;
        pauseBtn.Enabled = canPause;
        noticeLabel.Text = noticeText;

        var pressed = snapshot.Status.PressedButtons;
        canvas.SetPressedButtons(pressed);
        if (followPadSelection && pressed != 0)
        {
            var newly = pressed & ~lastPressedButtons;
            if (newly != 0)
            {
                foreach (var (button, _) in ButtonTitles)
                {
                    if ((newly & button) != 0)
                    {
                        SelectCanvasTarget(CanvasSelection.ForButton(button));
                        break;
                    }
                }
            }
        }
        lastPressedButtons = pressed;

        gripsAvailable = !snapshot.Failed && snapshot.Status.Slot.HasValue;
        triggersAvailable = !snapshot.Failed && snapshot.Status.TriggerConnected;
        backgroundTriggers = triggersAvailable && snapshot.Status.BackgroundTriggers;
        if (pendingPreviewId.HasValue && pendingPreviewId == snapshot.PreviewId)
        {
            pendingPreviewId = null;
            previewFeedback = snapshot.Preview switch
            {
                PreviewResult.Started => "已发送试震。",
                PreviewResult.ZeroStrength => "当前震动强度为 0% 或已设为无震动。",
                PreviewResult.NoController => "手柄已断开或当前手柄不支持该马达。",
                PreviewResult.Failed => "试震发送失败，请检查手柄连接。",
                _ => "请在设置窗口处于前台时试震。"
            };
            footerStatus.ForeColor = AccentCyan;
            footerStatus.Text = previewFeedback;
        }
        if (prevActive != activePresetId || prevActiveName != activePresetName)
        {
            RefreshPresetLabels();
            UpdatePresetButtons();
        }
        if (prevTriggers != triggersAvailable || prevGrips != gripsAvailable || prevBackgroundTriggers != backgroundTriggers)
        {
            canvas.SetState(SelectedPreset, globalMotors, (int)globalVibPercent.Value, (int)globalVibMs.Value, triggersAvailable);
            RefreshInspector();
        }
        else
        {
            UpdatePreviewAvailability();
        }
    }

    private Preferences BuildPreferences() => new()
    {
        GlobalVibrationMotors = globalMotors,
        VibrationPercent = (int)globalVibPercent.Value,
        VibrationMilliseconds = (int)globalVibMs.Value,
        MouseSpeed = (int)globalMouseNum.Value,
        LeftDeadZone = (int)globalLeftDzNum.Value,
        ScrollSpeed = (int)globalScrollNum.Value,
        RightDeadZone = (int)globalRightDzNum.Value,
        TriggerThreshold = (int)globalTriggerNum.Value,
        Presets = drafts
    };

    private string FormatPresetLabel(MappingPreset preset) =>
        preset.Id == activePresetId ? $"● {preset.Name}（使用中）" : preset.Name;

    private void RefreshPresetLabels()
    {
        int selectedIndex = presetPicker.SelectedIndex;
        updatingUi = true;
        try
        {
            for (int i = 0; i < drafts.Length && i < presetPicker.Items.Count; i++)
            {
                string label = FormatPresetLabel(drafts[i]);
                if (!Equals(presetPicker.Items[i], label))
                    presetPicker.Items[i] = label;
            }
            if (selectedIndex >= 0 && selectedIndex < presetPicker.Items.Count)
                presetPicker.SelectedIndex = selectedIndex;
        }
        finally
        {
            updatingUi = false;
        }
    }

    private void RefreshPresets(int selectedIndex)
    {
        updatingUi = true;
        try
        {
            presetPicker.Items.Clear();
            foreach (var preset in drafts)
                presetPicker.Items.Add(FormatPresetLabel(preset));
            presetPicker.SelectedIndex = selectedIndex >= 0 && selectedIndex < drafts.Length ? selectedIndex : -1;
        }
        finally
        {
            updatingUi = false;
        }
        UpdatePresetButtons();
        RefreshCanvasAndInspector();
    }

    private void ActivateSelectedPreset()
    {
        if (SelectedPreset is not { } p)
            return;
        if (save(BuildPreferences()))
        {
            activatePreset(p.Id);
            ClearDirty($"已保存并切换当前预设为「{p.Name}」。");
        }
    }

    private void SaveDraft(ImmutableArray<MappingPreset> updated, int selectedIndex)
    {
        drafts = updated;
        RefreshPresets(selectedIndex);
        MarkDirty();
    }

    private void MutateSelectedPreset(Func<MappingPreset, MappingPreset> update)
    {
        if (presetPicker.SelectedIndex < 0 || presetPicker.SelectedIndex >= drafts.Length)
            return;
        int idx = presetPicker.SelectedIndex;
        var next = update(drafts[idx]);
        if (next == drafts[idx])
            return;
        drafts = drafts.SetItem(idx, next);
        MarkDirty();
        RefreshCanvasAndInspector();
    }

    private void UpdatePresetButtons()
    {
        var selectedPreset = SelectedPreset;
        bool hasPreset = selectedPreset is not null;
        copyPreset.Enabled = renamePreset.Enabled = deletePreset.Enabled = hasPreset;

        bool isActive = selectedPreset is not null && selectedPreset.Id == activePresetId;
        activatePresetBtn.Enabled = hasPreset && !isActive;
        if (!hasPreset)
        {
            activatePresetBtn.Text = "设为当前使用";
            activatePresetBtn.BackColor = CardBg;
            activatePresetBtn.ForeColor = TextMuted;
            viewHint.ForeColor = TextMuted;
            viewHint.Text = "请先新建一个预设。";
        }
        else if (isActive)
        {
            activatePresetBtn.Text = "✓ 当前使用中";
            activatePresetBtn.BackColor = Color.FromArgb(20, 48, 44);
            activatePresetBtn.ForeColor = Color.FromArgb(167, 243, 208);
            viewHint.ForeColor = TextMuted;
            viewHint.Text = "点按键配键鼠与震动 · 开「手柄定位」按实体键直达";
        }
        else
        {
            activatePresetBtn.Text = "设为当前使用";
            activatePresetBtn.BackColor = AccentCyan;
            activatePresetBtn.ForeColor = Color.White;
            viewHint.ForeColor = AccentAmber;
            viewHint.Text = $"正在编辑「{selectedPreset!.Name}」（当前生效的是「{activePresetName}」，点上方「设为当前使用」即可切换）";
        }
    }

    private void SetViewMode(CanvasViewMode mode)
    {
        canvas.ViewMode = mode;
        StyleSegment(mapViewBtn, mode == CanvasViewMode.Mapping, AccentCyan);
        StyleSegment(vibViewBtn, mode == CanvasViewMode.Vibration, AccentPurple);
    }

    private void SelectCanvasTarget(CanvasSelection selection)
    {
        canvas.Selected = selection;
        RefreshInspector();
    }

    private void RefreshCanvasAndInspector()
    {
        canvas.SetState(SelectedPreset, globalMotors, (int)globalVibPercent.Value, (int)globalVibMs.Value, triggersAvailable);
        RefreshInspector();
    }

    private void RefreshInspector()
    {
        updatingUi = true;
        try
        {
            var sel = canvas.Selected;
            var preset = SelectedPreset;
            bool hasPreset = preset is not null;

            buttonInspector.Visible = sel.Kind == CanvasTargetKind.Button;
            globalInspector.Visible = sel.Kind == CanvasTargetKind.Global;
            bool isGlobalSelected = sel.Kind == CanvasTargetKind.Global;
            globalSettingsBtn.BackColor = isGlobalSelected ? AccentCyan : CardBg;
            globalSettingsBtn.ForeColor = isGlobalSelected ? Color.White : TextPrimary;
            globalSettingsBtn.FlatAppearance.BorderColor = isGlobalSelected ? AccentCyan : BorderCol;

            if (sel.Kind == CanvasTargetKind.Button)
            {
                var btn = sel.Button;
                inspTitle.Text = GetButtonTitle(btn);
                Binding binding = default;
                bool hasBinding = hasPreset && preset!.Bindings.TryGetValue(btn, out binding);
                bool hasOutput = hasBinding && binding.Action != BindingAction.Vibration;
                bool isStick = (btn & StickDirections.All) != 0;
                bool isLeftStick = (btn & StickDirections.Left) != 0;
                bool isRightStick = isStick && !isLeftStick;
                bool supportsTrigger = hasOutput && binding.SupportsTrigger;

                inspSubTag.Text = !hasPreset ? "请先新建或选择一个预设"
                    : hasOutput ? $"已映射：{ControllerCanvasControl.ShortActionName(binding)}" : hasBinding ? "仅震动" : "未绑定";
                inspSubTag.ForeColor = hasBinding ? AccentCyan : TextMuted;

                buttonInspector.Enabled = hasPreset;

                if (hasOutput)
                {
                    mappingBox.Text = $"▶  {ControllerCanvasControl.ShortActionName(binding)}";
                    mappingBox.ForeColor = TextPrimary;
                    mappingBox.FlatAppearance.BorderColor = AccentCyan;
                }
                else
                {
                    mappingBox.Text = "未绑定 — 点击打开键盘/鼠标选择界面";
                    mappingBox.ForeColor = TextMuted;
                    mappingBox.FlatAppearance.BorderColor = BorderCol;
                }

                clearBindingBtn.Enabled = hasOutput;

                triggerSection.Visible = supportsTrigger;
                if (supportsTrigger)
                {
                    foreach (var (trig, tBtn) in triggerButtons)
                    {
                        bool enabled = trig != KeyTrigger.Hold || binding.SupportsHold;
                        bool selected = binding.Trigger == trig;
                        tBtn.Enabled = enabled;
                        tBtn.BackColor = !enabled ? CardBg : selected ? AccentCyan : InputBg;
                        tBtn.ForeColor = !enabled ? Color.FromArgb(80, 92, 114) : selected ? Color.White : TextPrimary;
                        tBtn.FlatAppearance.BorderColor = selected ? AccentCyan : BorderCol;
                        tBtn.FlatAppearance.BorderSize = selected ? 2 : 1;
                    }
                    keyTriggerHint.Visible = true;
                    keyTriggerHint.Text = DescribeTrigger(binding, isStick);
                }
                else if (hasOutput && binding.Action is BindingAction.MovePointer or BindingAction.ScrollPage)
                {
                    keyTriggerHint.Visible = true;
                    keyTriggerHint.Text = binding.Action == BindingAction.MovePointer
                        ? "固定速度连续移动：推过死区即以下方设定速度稳定移动指针，回中即停。"
                        : "固定速度连续滚动：推过死区即以下方设定速度稳定滚动页面，回中即停。";
                }
                else if (hasOutput && binding.Action is BindingAction.PreviousPage or BindingAction.NextPage)
                {
                    keyTriggerHint.Visible = true;
                    keyTriggerHint.Text = "阅读专用防误触：多键同向合并为一页，反向抵消，全部松开后可再翻。";
                }
                else
                {
                    keyTriggerHint.Visible = false;
                }

                bool hasDefaultPreset = hasPreset && MappingPreset.Defaults.Any(d => d.Id == preset!.Id);
                resetBindingBtn.Visible = hasDefaultPreset;
                chordHint.Visible = (btn & (Buttons.LB | Buttons.RB | Buttons.Menu)) != 0;
                chordHint.Text = hasOutput && binding.Trigger != KeyTrigger.Once
                    ? "三键同按会释放已发送的按键并进入退出计时。"
                    : "LB、RB、Menu 的单次动作在松开时触发，三键同按优先退出。";

                stickQuickCard.Visible = isStick;
                if (isStick)
                    stickQuickTitle.Text = isLeftStick ? "整根左摇杆一键套用" : "整根右摇杆一键套用";

                var vib = hasBinding ? binding.EffectiveVibration(btn) : ButtonVibration.Off;
                var resolved = VibrationResolver.ResolveMotors(vib, globalMotors);
                int effectivePct = vib.Percent ?? (int)globalVibPercent.Value;
                int effectiveMs = vib.Milliseconds ?? (int)globalVibMs.Value;

                bool isFollow = vib.FollowGlobal;
                bool isOff = vib.IsOff;
                StyleModeButton(followGlobalBtn, isFollow, AccentCyan);
                StyleModeButton(noVibBtn, isOff, Color.FromArgb(148, 163, 184));

                foreach (var (motor, _, _) in MotorOptions)
                {
                    var mBtn = motorButtons[motor];
                    bool lit = (resolved & motor) != 0;
                    mBtn.SetToggleState(lit, isFollow);
                }

                if (resolved == VibrationMotors.None)
                {
                    vibResolvedHint.ForeColor = TextMuted;
                    vibResolvedHint.Text = isFollow
                        ? "跟随全局（当前全局默认未启用马达）。"
                        : "此按键触发时不震动。";
                }
                else if (VibrationResolver.UsesTriggerMotors(resolved) && !backgroundTriggers)
                {
                    vibResolvedHint.ForeColor = AccentAmber;
                    string capability = triggersAvailable ? "当前接口仅支持设置窗口试震" : "等待检测扳机马达";
                    vibResolvedHint.Text = $"目标：{ControllerCanvasControl.FullMotorsName(resolved)} · {effectivePct}% · {effectiveMs}ms（{capability}）";
                }
                else
                {
                    vibResolvedHint.ForeColor = TextMuted;
                    string src = isFollow ? "（跟随全局）" : "";
                    string paramSrc = vib.Percent.HasValue || vib.Milliseconds.HasValue ? "自定义参数" : "跟随全局参数";
                    vibResolvedHint.Text = $"实际驱动：{ControllerCanvasControl.FullMotorsName(resolved)}{src} · {effectivePct}% · {effectiveMs}ms（{paramSrc}）";
                }

                bool canEditStrength = hasBinding && resolved != VibrationMotors.None;
                bool isCustomParams = hasBinding && (vib.Percent.HasValue || vib.Milliseconds.HasValue);
                customStrengthCheck.Enabled = canEditStrength;
                customStrengthCheck.Checked = isCustomParams;

                bool slidersEnabled = canEditStrength && isCustomParams;
                buttonPercentTrack.Enabled = buttonPercentNum.Enabled = slidersEnabled;
                buttonMsTrack.Enabled = buttonMsNum.Enabled = slidersEnabled;
                buttonPercentTrack.Value = Math.Clamp(effectivePct, 0, 100);
                buttonPercentNum.Value = Math.Clamp(effectivePct, 0, 100);
                buttonMsTrack.Value = Math.Clamp(effectiveMs, 10, 250);
                buttonMsNum.Value = Math.Clamp(effectiveMs, 10, 250);

                triggerExtraCard.Visible = btn is Buttons.LT or Buttons.RT;
                triggerInlineNum.Value = globalTriggerNum.Value;
                leftStickExtraCard.Visible = isLeftStick;
                leftMouseInlineNum.Value = globalMouseNum.Value;
                leftDzInlineNum.Value = globalLeftDzNum.Value;
                rightStickExtraCard.Visible = isRightStick;
                rightScrollInlineNum.Value = globalScrollNum.Value;
                rightDzInlineNum.Value = globalRightDzNum.Value;
            }
            else
            {
                inspTitle.Text = "全局参数";
                inspSubTag.Text = "所有「跟随全局」按键的默认震动与固定速度、死区参数";
                inspSubTag.ForeColor = TextMuted;

                foreach (var (motor, _, _) in MotorOptions)
                    globalMotorButtons[motor].SetToggleState((globalMotors & motor) != 0, false);

                globalVibNoneBtn.Enabled = globalMotors != VibrationMotors.None;
                globalVibHint.Text = globalMotors == VibrationMotors.None
                    ? "当前全局默认：无震动"
                    : $"已选：{ControllerCanvasControl.FullMotorsName(globalMotors)}";
                globalVibPercentTrack.Value = Math.Clamp((int)globalVibPercent.Value, 0, 100);
                globalVibMsTrack.Value = Math.Clamp((int)globalVibMs.Value, 10, 250);
            }
        }
        finally
        {
            updatingUi = false;
        }
        UpdatePreviewAvailability();
    }

    private static string DescribeTrigger(Binding binding, bool isStick) => binding.Action switch
    {
        BindingAction.WheelUp or BindingAction.WheelDown => binding.Trigger == KeyTrigger.Repeat
            ? (isStick ? "推住时持续滚动滚轮，回中即停。" : "按住时持续滚动滚轮，松开即停。")
            : (isStick ? "每推一次滚动一格。" : "每按一次滚动一格。"),
        BindingAction.LeftClick or BindingAction.RightClick or BindingAction.MiddleClick => binding.Trigger switch
        {
            KeyTrigger.Once => isStick ? "每推一次单击鼠标一次。" : "每按一次单击鼠标一次。",
            KeyTrigger.Hold => isStick ? "推住时按住鼠标键不放（可拖拽），回中松开。" : "按住多久就按住鼠标键多久（适合拖拽/框选）。",
            KeyTrigger.Repeat => isStick ? "推住时连续点击鼠标，回中即停。" : "按住时连续点击鼠标，松开即停。",
            _ => ""
        },
        _ => binding.Trigger switch
        {
            KeyTrigger.Once => isStick ? "每推一次，只发一次键。" : "每按一次，只发一次键。",
            KeyTrigger.Hold => isStick ? "推住时保持键盘键按下，回中就松键。" : "按住多久，键盘键就按住多久。",
            KeyTrigger.Repeat => isStick ? "推住时反复发键，回中就停。" : "按住时反复发键，松开就停。",
            _ => ""
        }
    };

    private enum StickPresetKind { MovePointer, ScrollPage, Arrows, Wasd, Clear }

    private void ApplyStickPreset(StickPresetKind kind)
    {
        if (canvas.Selected.Kind != CanvasTargetKind.Button)
            return;
        bool isLeft = (canvas.Selected.Button & StickDirections.Left) != 0;
        var up = isLeft ? Buttons.LeftStickUp : Buttons.RightStickUp;
        var down = isLeft ? Buttons.LeftStickDown : Buttons.RightStickDown;
        var left = isLeft ? Buttons.LeftStickLeft : Buttons.RightStickLeft;
        var right = isLeft ? Buttons.LeftStickRight : Buttons.RightStickRight;

        MutateSelectedPreset(preset =>
        {
            var bindings = preset.Bindings;
            Binding SetOrKeepVib(Buttons b, Binding next)
            {
                ButtonVibration? vib = bindings.TryGetValue(b, out var old) ? old.Vibration : null;
                return next with { Vibration = vib };
            }
            ImmutableDictionary<Buttons, Binding> ClearDir(ImmutableDictionary<Buttons, Binding> map, Buttons b)
            {
                if (!map.TryGetValue(b, out var old) || old.Action == BindingAction.Vibration)
                    return map;
                var vib = old.EffectiveVibration(b);
                return vib.IsOff
                    ? map.Remove(b)
                    : map.SetItem(b, new(BindingAction.Vibration, Vibration: vib));
            }

            switch (kind)
            {
                case StickPresetKind.MovePointer:
                    bindings = bindings
                        .SetItem(up, SetOrKeepVib(up, new(BindingAction.MovePointer)))
                        .SetItem(down, SetOrKeepVib(down, new(BindingAction.MovePointer)))
                        .SetItem(left, SetOrKeepVib(left, new(BindingAction.MovePointer)))
                        .SetItem(right, SetOrKeepVib(right, new(BindingAction.MovePointer)));
                    break;
                case StickPresetKind.ScrollPage:
                    bindings = bindings
                        .SetItem(up, SetOrKeepVib(up, new(BindingAction.ScrollPage)))
                        .SetItem(down, SetOrKeepVib(down, new(BindingAction.ScrollPage)));
                    bindings = ClearDir(ClearDir(bindings, left), right);
                    break;
                case StickPresetKind.Arrows:
                    bindings = bindings
                        .SetItem(up, SetOrKeepVib(up, Binding.Key(0x26, trigger: KeyTrigger.Hold)))
                        .SetItem(down, SetOrKeepVib(down, Binding.Key(0x28, trigger: KeyTrigger.Hold)))
                        .SetItem(left, SetOrKeepVib(left, Binding.Key(0x25, trigger: KeyTrigger.Hold)))
                        .SetItem(right, SetOrKeepVib(right, Binding.Key(0x27, trigger: KeyTrigger.Hold)));
                    break;
                case StickPresetKind.Wasd:
                    bindings = bindings
                        .SetItem(up, SetOrKeepVib(up, Binding.Key(0x57, trigger: KeyTrigger.Hold)))
                        .SetItem(down, SetOrKeepVib(down, Binding.Key(0x53, trigger: KeyTrigger.Hold)))
                        .SetItem(left, SetOrKeepVib(left, Binding.Key(0x41, trigger: KeyTrigger.Hold)))
                        .SetItem(right, SetOrKeepVib(right, Binding.Key(0x44, trigger: KeyTrigger.Hold)));
                    break;
                case StickPresetKind.Clear:
                    bindings = ClearDir(ClearDir(ClearDir(ClearDir(bindings, up), down), left), right);
                    break;
            }
            return preset with { Bindings = bindings };
        });
    }

    private void CaptureShortcutForSelected()
    {
        if (canvas.Selected.Kind != CanvasTargetKind.Button || SelectedPreset is not { } selected)
            return;
        var btn = canvas.Selected.Button;
        Binding? initial = selected.Bindings.TryGetValue(btn, out var current) && current.Action != BindingAction.Vibration
            ? current : null;
        setEditingBindings(true);
        try
        {
            if (ShortcutCapture.ReadBinding(this, btn, GetButtonTitle(btn), initial) is { } picked)
            {
                MutateSelectedPreset(preset =>
                {
                    ButtonVibration? existingVib = preset.Bindings.TryGetValue(btn, out var old) ? old.Vibration : null;
                    KeyTrigger trigger = ResolveDefaultTrigger(picked.Action, initial);
                    return preset with
                    {
                        Bindings = preset.Bindings.SetItem(btn,
                            new(picked.Action, picked.Action == BindingAction.Keyboard ? picked.Shortcut : default,
                                existingVib, trigger))
                    };
                });
            }
            else
            {
                RefreshInspector();
            }
        }
        finally
        {
            setEditingBindings(false);
        }
    }

    private static KeyTrigger ResolveDefaultTrigger(BindingAction nextAction, Binding? previous)
    {
        if (nextAction == BindingAction.Keyboard)
            return previous is { Action: BindingAction.Keyboard } ? previous.Value.Trigger : KeyTrigger.Hold;
        if (nextAction is BindingAction.LeftClick or BindingAction.RightClick or BindingAction.MiddleClick)
            return previous is { Action: BindingAction.LeftClick or BindingAction.RightClick or BindingAction.MiddleClick }
                ? previous.Value.Trigger : KeyTrigger.Once;
        if (nextAction is BindingAction.WheelUp or BindingAction.WheelDown)
            return previous is { Action: BindingAction.WheelUp or BindingAction.WheelDown }
                ? previous.Value.Trigger : KeyTrigger.Repeat;
        return KeyTrigger.Once;
    }

    private void OnKeyTriggerPicked(KeyTrigger trigger)
    {
        if (updatingUi || canvas.Selected.Kind != CanvasTargetKind.Button)
            return;
        var button = canvas.Selected.Button;
        MutateSelectedPreset(preset =>
        {
            if (!preset.Bindings.TryGetValue(button, out var binding) || !binding.SupportsTrigger)
                return preset;
            if (trigger == KeyTrigger.Hold && !binding.SupportsHold)
                return preset;
            return preset with { Bindings = preset.Bindings.SetItem(button, binding with { Trigger = trigger }) };
        });
    }

    private void ClearSelectedBinding()
    {
        if (canvas.Selected.Kind != CanvasTargetKind.Button)
            return;
        var btn = canvas.Selected.Button;
        MutateSelectedPreset(preset =>
        {
            if (!preset.Bindings.TryGetValue(btn, out var binding) || binding.Action == BindingAction.Vibration)
                return preset;
            var vibration = binding.EffectiveVibration(btn);
            return preset with
            {
                Bindings = vibration.IsOff
                    ? preset.Bindings.Remove(btn)
                    : preset.Bindings.SetItem(btn, new(BindingAction.Vibration, Vibration: vibration))
            };
        });
    }

    private void ResetSelectedBinding()
    {
        if (canvas.Selected.Kind != CanvasTargetKind.Button || SelectedPreset is not { } current)
            return;
        var defaults = MappingPreset.Defaults.FirstOrDefault(p => p.Id == current.Id);
        if (defaults is null)
            return;
        var btn = canvas.Selected.Button;
        MutateSelectedPreset(preset => defaults.Bindings.TryGetValue(btn, out var defBinding)
            ? preset with { Bindings = preset.Bindings.SetItem(btn, defBinding) }
            : preset with { Bindings = preset.Bindings.Remove(btn) });
    }

    private void OnFollowGlobalPicked()
    {
        if (updatingUi || canvas.Selected.Kind != CanvasTargetKind.Button)
            return;
        var btn = canvas.Selected.Button;
        MutateSelectedPreset(preset =>
        {
            bool exists = preset.Bindings.TryGetValue(btn, out var binding);
            if (!exists)
                binding = new(BindingAction.Vibration, Vibration: ButtonVibration.Global());
            var prev = binding.EffectiveVibration(btn);
            var nextVib = prev with { FollowGlobal = true, Motors = VibrationMotors.None };
            return preset with { Bindings = preset.Bindings.SetItem(btn, binding with { Vibration = nextVib }) };
        });
        PulseSelectedButtonPreview(btn);
    }

    private void OnNoVibrationPicked()
    {
        if (updatingUi || canvas.Selected.Kind != CanvasTargetKind.Button)
            return;
        var btn = canvas.Selected.Button;
        MutateSelectedPreset(preset =>
        {
            if (!preset.Bindings.TryGetValue(btn, out var binding))
                return preset;
            if (binding.Action == BindingAction.Vibration)
                return preset with { Bindings = preset.Bindings.Remove(btn) };
            var prev = binding.EffectiveVibration(btn);
            var nextVib = prev with { FollowGlobal = false, Motors = VibrationMotors.None };
            return preset with { Bindings = preset.Bindings.SetItem(btn, binding with { Vibration = nextVib }) };
        });
    }

    private void OnButtonMotorToggled(VibrationMotors motor)
    {
        if (updatingUi || canvas.Selected.Kind != CanvasTargetKind.Button)
            return;
        var btn = canvas.Selected.Button;
        MutateSelectedPreset(preset =>
        {
            bool exists = preset.Bindings.TryGetValue(btn, out var binding);
            if (!exists)
                binding = new(BindingAction.Vibration, Vibration: ButtonVibration.Off);
            var prev = binding.EffectiveVibration(btn);
            var baseMotors = prev.FollowGlobal ? globalMotors : prev.Motors;
            var nextMotors = baseMotors ^ motor;
            if (nextMotors == VibrationMotors.None)
            {
                if (binding.Action == BindingAction.Vibration)
                    return preset with { Bindings = preset.Bindings.Remove(btn) };
                return preset with
                {
                    Bindings = preset.Bindings.SetItem(btn,
                        binding with { Vibration = prev with { FollowGlobal = false, Motors = VibrationMotors.None } })
                };
            }
            var nextVib = prev with { FollowGlobal = false, Motors = nextMotors };
            return preset with { Bindings = preset.Bindings.SetItem(btn, binding with { Vibration = nextVib }) };
        });
        PulseSelectedButtonPreview(btn);
    }

    private void PulseSelectedButtonPreview(Buttons btn)
    {
        if (SelectedPreset is { } p && p.Bindings.TryGetValue(btn, out var updated))
        {
            var eff = VibrationResolver.Resolve(updated.EffectiveVibration(btn), BuildPreferences());
            canvas.PulseMotors(eff.ToRumble(), eff.Milliseconds);
        }
    }

    private void OnGlobalMotorToggled(VibrationMotors motor)
    {
        if (updatingUi)
            return;
        globalMotors ^= motor;
        pendingPreviewId = null;
        previewFeedback = "";
        MarkDirty();
        RefreshCanvasAndInspector();
        if (globalMotors != VibrationMotors.None)
        {
            var eff = new VibrationEffect(globalMotors, (int)globalVibPercent.Value, (int)globalVibMs.Value);
            canvas.PulseMotors(eff.ToRumble(), eff.Milliseconds);
        }
    }

    private void OnGlobalClearMotors()
    {
        if (updatingUi || globalMotors == VibrationMotors.None)
            return;
        globalMotors = VibrationMotors.None;
        pendingPreviewId = null;
        previewFeedback = "";
        MarkDirty();
        RefreshCanvasAndInspector();
    }

    private void OnGlobalVibrationParamsChanged()
    {
        if (updatingUi)
            return;
        MarkDirty();
        RefreshCanvasAndInspector();
    }

    private void OnCustomStrengthToggled()
    {
        if (updatingUi || canvas.Selected.Kind != CanvasTargetKind.Button)
            return;
        var btn = canvas.Selected.Button;
        bool custom = customStrengthCheck.Checked;
        MutateSelectedPreset(preset =>
        {
            if (!preset.Bindings.TryGetValue(btn, out var binding))
                return preset;
            var prev = binding.EffectiveVibration(btn);
            var nextVib = custom
                ? prev with { Percent = (int)globalVibPercent.Value, Milliseconds = (int)globalVibMs.Value }
                : prev with { Percent = null, Milliseconds = null };
            return preset with { Bindings = preset.Bindings.SetItem(btn, binding with { Vibration = nextVib }) };
        });
    }

    private void OnButtonStrengthChanged()
    {
        if (updatingUi || canvas.Selected.Kind != CanvasTargetKind.Button || !customStrengthCheck.Checked)
            return;
        var btn = canvas.Selected.Button;
        int pct = (int)buttonPercentNum.Value;
        int ms = (int)buttonMsNum.Value;
        MutateSelectedPreset(preset =>
        {
            if (!preset.Bindings.TryGetValue(btn, out var binding))
                return preset;
            var prev = binding.EffectiveVibration(btn);
            var nextVib = prev with { Percent = pct, Milliseconds = ms };
            return preset with { Bindings = preset.Bindings.SetItem(btn, binding with { Vibration = nextVib }) };
        });
    }

    private void SyncTriggerThreshold(int value) => SyncNumericPair(value, triggerInlineNum, globalTriggerNum);
    private void SyncMouseSpeed(int value) => SyncNumericPair(value, leftMouseInlineNum, globalMouseNum);
    private void SyncLeftDeadZone(int value) => SyncNumericPair(value, leftDzInlineNum, globalLeftDzNum);
    private void SyncScrollSpeed(int value) => SyncNumericPair(value, rightScrollInlineNum, globalScrollNum);
    private void SyncRightDeadZone(int value) => SyncNumericPair(value, rightDzInlineNum, globalRightDzNum);

    private void SyncNumericPair(int value, NumericUpDown first, NumericUpDown second)
    {
        if (updatingUi)
            return;
        updatingUi = true;
        try
        {
            first.Value = value;
            second.Value = value;
        }
        finally
        {
            updatingUi = false;
        }
        MarkDirty();
    }

    private void PreviewSelectedButton()
    {
        if (canvas.Selected.Kind != CanvasTargetKind.Button || SelectedPreset is not { } preset ||
            !preset.Bindings.TryGetValue(canvas.Selected.Button, out var binding))
            return;
        var btn = canvas.Selected.Button;
        var effect = VibrationResolver.Resolve(binding.EffectiveVibration(btn), BuildPreferences());
        SendPreview(effect);
    }

    private void PreviewGlobal()
    {
        if (globalMotors == VibrationMotors.None)
            return;
        var effect = new VibrationEffect(globalMotors, (int)globalVibPercent.Value, (int)globalVibMs.Value);
        SendPreview(effect);
    }

    private void OnMotorHotspotClicked(CanvasMotorZone zone)
    {
        var motor = zone switch
        {
            CanvasMotorZone.LeftTrigger => VibrationMotors.LeftTrigger,
            CanvasMotorZone.RightTrigger => VibrationMotors.RightTrigger,
            CanvasMotorZone.LeftGrip => VibrationMotors.LeftGrip,
            CanvasMotorZone.RightGrip => VibrationMotors.RightGrip,
            _ => VibrationMotors.None
        };
        if (motor == VibrationMotors.None)
            return;
        var effect = new VibrationEffect(motor, (int)globalVibPercent.Value, (int)globalVibMs.Value);
        SendPreview(effect);
    }

    private void SendPreview(VibrationEffect effect)
    {
        setPreviewAvailable(true);
        canvas.PulseMotors(effect.ToRumble(), effect.Milliseconds);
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
            footerStatus.ForeColor = AccentCyan;
            footerStatus.Text = previewFeedback;
        }
        UpdatePreviewAvailability();
    }

    private void UpdatePreviewAvailability()
    {
        bool anyController = gripsAvailable || triggersAvailable;
        testGlobalVibBtn.Enabled = globalMotors != VibrationMotors.None && anyController;
        if (!anyController && string.IsNullOrEmpty(previewFeedback) && !dirty)
        {
            footerStatus.ForeColor = AccentCyan;
            footerStatus.Text = "未检测到手柄：请按手柄西瓜键开机，连上后即可点试震。";
        }
        else if (anyController && footerStatus.Text == "未检测到手柄：请按手柄西瓜键开机，连上后即可点试震。")
        {
            footerStatus.Text = dirty ? "有未保存的改动（点击「保存设置」生效）。" : "";
        }

        if (canvas.Selected.Kind == CanvasTargetKind.Button && SelectedPreset is { } preset &&
            preset.Bindings.TryGetValue(canvas.Selected.Button, out var binding))
        {
            var resolved = VibrationResolver.ResolveMotors(binding.EffectiveVibration(canvas.Selected.Button), globalMotors);
            testButtonVibBtn.Enabled = resolved != VibrationMotors.None && anyController;
        }
        else
        {
            testButtonVibBtn.Enabled = false;
        }
    }

    private void TryEnableDarkTitleBar()
    {
        try
        {
            int useDark = 1;
            _ = DwmSetWindowAttribute(Handle, 20, ref useDark, sizeof(int));
        }
        catch { }
    }

    private static string GetButtonTitle(Buttons button)
    {
        foreach (var (b, title) in ButtonTitles)
        {
            if (b == button)
                return title;
        }
        return button.ToString();
    }

    private static void StyleSegment(Button button, bool active, Color accent)
    {
        button.BackColor = active ? accent : InputBg;
        button.ForeColor = active ? Color.White : TextMuted;
        button.FlatAppearance.BorderColor = active ? accent : BorderCol;
    }

    private static void StyleModeButton(Button button, bool active, Color accent)
    {
        button.BackColor = active ? Color.FromArgb(42, accent) : InputBg;
        button.ForeColor = active ? Color.White : TextMuted;
        button.FlatAppearance.BorderColor = active ? accent : BorderCol;
        button.FlatAppearance.BorderSize = active ? 2 : 1;
    }

    private static TableLayoutPanel CreateMotorGrid(string accessiblePrefix,
        Dictionary<VibrationMotors, MotorToggleButton> targetMap, Action<VibrationMotors> onToggle)
    {
        var grid = new TableLayoutPanel
        {
            ColumnCount = 2, RowCount = 2, Width = 324, Height = 78, Margin = new Padding(0, 2, 0, 6),
            BackColor = Color.Transparent
        };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));
        grid.RowStyles.Add(new RowStyle(SizeType.Percent, 50f));
        grid.RowStyles.Add(new RowStyle(SizeType.Percent, 50f));

        for (int i = 0; i < MotorOptions.Length; i++)
        {
            var (motor, label, accent) = MotorOptions[i];
            int col = i % 2;
            int row = i / 2;
            var btn = new MotorToggleButton(label, accent)
            {
                Dock = DockStyle.Fill,
                Margin = new Padding(col == 0 ? 0 : 3, row == 0 ? 0 : 3, col == 0 ? 3 : 0, row == 0 ? 3 : 0),
                AccessibleName = $"{accessiblePrefix}_{label}"
            };
            btn.Click += (_, _) => onToggle(motor);
            targetMap[motor] = btn;
            grid.Controls.Add(btn, col, row);
        }
        return grid;
    }

    private static FlowLayoutPanel CreateCard(string title)
    {
        var card = new FlowLayoutPanel
        {
            AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
            FlowDirection = FlowDirection.TopDown, WrapContents = false,
            MinimumSize = new Size(348, 0), BackColor = CardBg, Padding = new Padding(12, 10, 12, 12),
            Margin = new Padding(0, 0, 0, 10)
        };
        card.Paint += (_, e) =>
        {
            using var pen = new Pen(BorderCol);
            e.Graphics.DrawRectangle(pen, 0, 0, card.Width - 1, card.Height - 1);
        };
        card.Controls.Add(new Label
        {
            Text = title, AutoSize = true, ForeColor = TextMuted,
            Font = new Font("Microsoft YaHei UI", 8.5f, FontStyle.Bold),
            Margin = new Padding(0, 0, 0, 6)
        });
        return card;
    }

    private (TrackBar Track, NumericUpDown Num, Control Row) SliderRow(string label, string accessibleName, int min, int max, int initial,
        int step, Action onChanged)
    {
        var panel = new Panel
        {
            Width = 324, Height = 30, Margin = new Padding(0, 3, 0, 3), BackColor = Color.Transparent
        };
        var lbl = new Label
        {
            Text = label, ForeColor = TextMuted, AutoSize = false, Width = 62, Dock = DockStyle.Left,
            TextAlign = ContentAlignment.MiddleLeft
        };
        var num = StyledNumber(min, max, initial, step, accessibleName, 64);
        num.Dock = DockStyle.Right;
        var trackHost = new Panel { Dock = DockStyle.Fill, Padding = new Padding(4, 2, 6, 0), BackColor = Color.Transparent };
        var track = new TrackBar
        {
            Minimum = min, Maximum = max, Value = initial, SmallChange = step, LargeChange = step * 2,
            TickStyle = TickStyle.None, Dock = DockStyle.Fill, BackColor = CardBg, AutoSize = false
        };
        trackHost.Controls.Add(track);

        track.Scroll += (_, _) =>
        {
            if (updatingUi)
                return;
            int snapped = min + ((track.Value - min + step / 2) / step) * step;
            snapped = Math.Clamp(snapped, min, max);
            if (num.Value != snapped)
                num.Value = snapped;
        };
        num.ValueChanged += (_, _) =>
        {
            if (updatingUi)
                return;
            int val = (int)num.Value;
            if (track.Value != val)
                track.Value = val;
            onChanged();
        };

        panel.Controls.Add(trackHost);
        panel.Controls.Add(lbl);
        panel.Controls.Add(num);
        return (track, num, panel);
    }

    private static Control LabeledInline(string title, Control control)
    {
        var row = new TableLayoutPanel
        {
            ColumnCount = 2, RowCount = 1, Width = 322, Height = 30, Margin = new Padding(0, 3, 0, 3),
            BackColor = Color.Transparent
        };
        row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        row.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        row.Controls.Add(new Label
        {
            Text = title, ForeColor = TextMuted, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft
        }, 0, 0);
        row.Controls.Add(control, 1, 0);
        return row;
    }

    private static Label MutedLabel(string text, Padding margin) => new()
    {
        Text = text, AutoSize = true, ForeColor = TextMuted, Margin = margin
    };

    private static ComboBox StyledCombo(int width, string accessibleName) => new()
    {
        DropDownStyle = ComboBoxStyle.DropDownList, Width = width, AccessibleName = accessibleName,
        BackColor = InputBg, ForeColor = TextPrimary, FlatStyle = FlatStyle.Flat, Margin = new Padding(0, 2, 4, 2)
    };

    private static NumericUpDown StyledNumber(int min, int max, int value, int increment, string accessibleName, int width = 80) => new()
    {
        Minimum = min, Maximum = max, Value = Math.Clamp(value, min, max), Increment = increment,
        Width = width, BackColor = InputBg, ForeColor = TextPrimary, BorderStyle = BorderStyle.FixedSingle,
        AccessibleName = accessibleName, Margin = new Padding(0, 2, 4, 2)
    };

    private static Button SmallButton(string text, Action onClick)
    {
        var btn = new Button
        {
            Text = text, AutoSize = true, FlatStyle = FlatStyle.Flat, Cursor = Cursors.Hand,
            BackColor = CardBg, ForeColor = TextPrimary, Padding = new Padding(6, 2, 6, 2),
            Margin = new Padding(4, 1, 0, 1)
        };
        btn.FlatAppearance.BorderColor = BorderCol;
        btn.Click += (_, _) => onClick();
        return btn;
    }

    private static Button PrimaryButton(string text, Action onClick)
    {
        var btn = new Button
        {
            Text = text, AutoSize = true, FlatStyle = FlatStyle.Flat, Cursor = Cursors.Hand,
            BackColor = AccentCyan, ForeColor = Color.White, Font = new Font("Microsoft YaHei UI", 9f, FontStyle.Bold),
            Padding = new Padding(10, 3, 10, 3), Margin = new Padding(4, 1, 0, 1)
        };
        btn.FlatAppearance.BorderSize = 0;
        btn.Click += (_, _) => onClick();
        return btn;
    }

    private static Button SegmentButton(string text, Action onClick)
    {
        var btn = new Button
        {
            Text = text, AutoSize = true, FlatStyle = FlatStyle.Flat, Cursor = Cursors.Hand,
            BackColor = InputBg, ForeColor = TextMuted, Font = new Font("Microsoft YaHei UI", 9f, FontStyle.Bold),
            Padding = new Padding(10, 3, 10, 3), Margin = new Padding(2, 1, 2, 1)
        };
        btn.FlatAppearance.BorderColor = BorderCol;
        btn.Click += (_, _) => onClick();
        return btn;
    }
}

internal sealed class MotorToggleButton : Button
{
    private static readonly Color IdleBg = Color.FromArgb(17, 22, 34);
    private static readonly Color HoverBg = Color.FromArgb(24, 32, 49);
    private static readonly Color IdleBorder = Color.FromArgb(46, 59, 82);
    private static readonly Color IdleMark = Color.FromArgb(84, 100, 126);

    private readonly Color accent;
    private bool isActive;
    private bool isFollowPreview;
    private bool isHovered;

    public MotorToggleButton(string label, Color accent)
    {
        this.accent = accent;
        Text = label;
        FlatStyle = FlatStyle.Flat;
        Cursor = Cursors.Hand;
        TabStop = true;
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
        FlatAppearance.BorderSize = 0;
    }

    public void SetToggleState(bool active, bool followPreview)
    {
        if (isActive == active && isFollowPreview == followPreview)
            return;
        isActive = active;
        isFollowPreview = followPreview;
        Invalidate();
    }

    protected override void OnMouseEnter(EventArgs e)
    {
        base.OnMouseEnter(e);
        isHovered = true;
        Invalidate();
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        isHovered = false;
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
        g.Clear(Parent?.BackColor ?? Color.FromArgb(27, 34, 50));

        var rect = new RectangleF(1.2f, 1.2f, Math.Max(4f, Width - 2.4f), Math.Max(4f, Height - 2.4f));
        using var path = RoundedRect(rect, 7f);

        Color fillCol = !Enabled
            ? IdleBg
            : isActive
                ? Color.FromArgb(isFollowPreview ? (isHovered ? 46 : 34) : (isHovered ? 66 : 52), accent)
                : (isHovered ? HoverBg : IdleBg);
        using (var bg = new SolidBrush(fillCol))
            g.FillPath(bg, path);

        Color borderCol = !Enabled
            ? IdleBorder
            : isActive
                ? accent
                : (isHovered ? Color.FromArgb(145, accent) : IdleBorder);
        using (var pen = new Pen(borderCol, isActive ? (isFollowPreview ? 1.6f : 2.0f) : 1.1f))
        {
            if (isActive && isFollowPreview)
                pen.DashStyle = DashStyle.Dash;
            g.DrawPath(pen, path);
        }

        // Colored motor dot on the left (always visible so LT cyan & RT amber always stand out)
        float dotSize = 8f;
        float dotX = 11f;
        float dotY = (Height - dotSize) / 2f;
        using (var dotBrush = new SolidBrush(Color.FromArgb(Enabled ? (isActive ? 255 : 210) : 100, accent)))
            g.FillEllipse(dotBrush, dotX, dotY, dotSize, dotSize);

        // Motor label in signature color (bright white when custom selected)
        Color labelCol = !Enabled
            ? IdleMark
            : isActive && !isFollowPreview
                ? Color.White
                : accent;
        using var labelFont = new Font("Microsoft YaHei UI", 8.8f, isActive ? FontStyle.Bold : FontStyle.Regular);
        var textRect = new RectangleF(dotX + dotSize + 7f, 0, Math.Max(10f, Width - 56f), Height);
        using var textBrush = new SolidBrush(labelCol);
        var sf = new StringFormat { Alignment = StringAlignment.Near, LineAlignment = StringAlignment.Center, FormatFlags = StringFormatFlags.NoWrap };
        g.DrawString(Text, labelFont, textBrush, textRect, sf);

        // Right-side state indicator
        if (isActive && isFollowPreview)
        {
            using var badgeFont = new Font("Microsoft YaHei UI", 7.2f, FontStyle.Bold);
            var textSize = g.MeasureString("全局", badgeFont);
            float badgeW = MathF.Ceiling(textSize.Width) + 8f;
            float badgeH = MathF.Ceiling(textSize.Height) + 2f;
            var badgeRect = new RectangleF(Width - badgeW - 7f, (Height - badgeH) / 2f, badgeW, badgeH);
            using var badgePath = RoundedRect(badgeRect, 4f);
            using var badgeFill = new SolidBrush(Color.FromArgb(40, accent));
            g.FillPath(badgeFill, badgePath);
            using var badgeBrush = new SolidBrush(accent);
            var centerSf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center, FormatFlags = StringFormatFlags.NoWrap };
            g.DrawString("全局", badgeFont, badgeBrush, badgeRect, centerSf);
        }
        else if (isActive)
        {
            using var markFont = new Font("Segoe UI", 10f, FontStyle.Bold);
            using var markBrush = new SolidBrush(accent);
            var markRect = new RectangleF(Width - 26f, 0, 18f, Height);
            var centerSf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
            g.DrawString("✓", markFont, markBrush, markRect, centerSf);
        }
        else
        {
            using var markFont = new Font("Segoe UI", 8.5f, FontStyle.Regular);
            using var markBrush = new SolidBrush(IdleMark);
            var markRect = new RectangleF(Width - 24f, 0, 16f, Height);
            var centerSf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
            g.DrawString("○", markFont, markBrush, markRect, centerSf);
        }
    }

    private static GraphicsPath RoundedRect(RectangleF rect, float radius)
    {
        float d = Math.Min(radius * 2f, Math.Min(rect.Width, rect.Height));
        var path = new GraphicsPath();
        path.AddArc(rect.X, rect.Y, d, d, 180, 90);
        path.AddArc(rect.Right - d, rect.Y, d, d, 270, 90);
        path.AddArc(rect.Right - d, rect.Bottom - d, d, d, 0, 90);
        path.AddArc(rect.X, rect.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }
}

internal sealed class PresetNameForm : Form
{
    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(nint hwnd, int attr, ref int value, int size);

    private static readonly Color WindowBg = Color.FromArgb(18, 23, 34);
    private static readonly Color CardBg = Color.FromArgb(27, 34, 50);
    private static readonly Color InputBg = Color.FromArgb(17, 22, 34);
    private static readonly Color BorderCol = Color.FromArgb(42, 53, 75);
    private static readonly Color TextPrimary = Color.FromArgb(234, 241, 252);
    private static readonly Color TextMuted = Color.FromArgb(142, 160, 188);
    private static readonly Color AccentCyan = Color.FromArgb(14, 165, 233);

    private readonly TextBox name = new()
    {
        Width = 280, MaxLength = 40, AccessibleName = "预设名称",
        BackColor = InputBg, ForeColor = TextPrimary, BorderStyle = BorderStyle.FixedSingle,
        Margin = new Padding(0, 6, 0, 10)
    };

    private PresetNameForm(string title, string initialName)
    {
        SuspendLayout();
        Text = title;
        Icon = AppIcon.Default;
        StartPosition = FormStartPosition.CenterParent;
        AutoScaleDimensions = new SizeF(96f, 96f);
        AutoScaleMode = AutoScaleMode.Dpi;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = false;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        BackColor = WindowBg;
        ForeColor = TextPrimary;
        Font = new Font("Microsoft YaHei UI", 9f);

        var content = new FlowLayoutPanel
        {
            FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoSize = true,
            Padding = new Padding(16), Dock = DockStyle.Fill, BackColor = WindowBg
        };
        name.Text = initialName;
        var ok = new Button
        {
            Text = "确定", AutoSize = true, DialogResult = DialogResult.OK, FlatStyle = FlatStyle.Flat,
            Cursor = Cursors.Hand, BackColor = AccentCyan, ForeColor = Color.White,
            Font = new Font("Microsoft YaHei UI", 9f, FontStyle.Bold), Padding = new Padding(12, 3, 12, 3)
        };
        ok.FlatAppearance.BorderSize = 0;
        var cancel = new Button
        {
            Text = "取消", AutoSize = true, DialogResult = DialogResult.Cancel, FlatStyle = FlatStyle.Flat,
            Cursor = Cursors.Hand, BackColor = CardBg, ForeColor = TextPrimary,
            Padding = new Padding(10, 3, 10, 3), Margin = new Padding(6, 0, 0, 0)
        };
        cancel.FlatAppearance.BorderColor = BorderCol;

        var buttons = new FlowLayoutPanel { AutoSize = true, Margin = Padding.Empty };
        buttons.Controls.AddRange([ok, cancel]);
        content.Controls.AddRange([new Label { Text = "预设名称", AutoSize = true, ForeColor = TextMuted }, name, buttons]);
        Controls.Add(content);
        AcceptButton = ok;
        CancelButton = cancel;
        void ValidateName() => ok.Enabled = !string.IsNullOrWhiteSpace(name.Text) &&
            name.Text.Trim().Length <= name.MaxLength && !name.Text.Any(char.IsControl);
        name.TextChanged += (_, _) => ValidateName();
        HandleCreated += (_, _) =>
        {
            try { int useDark = 1; _ = DwmSetWindowAttribute(Handle, 20, ref useDark, sizeof(int)); }
            catch { }
        };
        Shown += (_, _) => { name.Focus(); name.SelectAll(); };
        ValidateName();
        ResumeLayout(false);
        PerformLayout();
    }

    public static string? Read(Form owner, string title, string initialName)
    {
        using var dialog = new PresetNameForm(title, initialName);
        return dialog.ShowDialog(owner) == DialogResult.OK ? dialog.name.Text.Trim() : null;
    }
}
