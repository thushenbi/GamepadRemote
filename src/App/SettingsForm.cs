using System.Collections.Immutable;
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
    private static readonly Color AccentPurple = Color.FromArgb(139, 92, 246);

    private static readonly (VibrationTarget Target, string Label, Color Accent)[] TargetOptions =
    [
        (VibrationTarget.FollowGlobal, "跟随全局", AccentCyan),
        (VibrationTarget.None, "无震动", ControllerCanvasControl.GrayMotor),
        (VibrationTarget.LeftTrigger, "左扳机", ControllerCanvasControl.CyanMotor),
        (VibrationTarget.RightTrigger, "右扳机", ControllerCanvasControl.AmberMotor),
        (VibrationTarget.BothTriggers, "双扳机", ControllerCanvasControl.SkyMotor),
        (VibrationTarget.LeftGrip, "左握把", ControllerCanvasControl.PurpleMotor),
        (VibrationTarget.RightGrip, "右握把", ControllerCanvasControl.PurpleMotor),
        (VibrationTarget.BothGrips, "双握把", ControllerCanvasControl.PurpleMotor)
    ];

    private static readonly (Buttons Button, string Title)[] ButtonTitles =
    [
        (Buttons.LT, "LT · 左扳机"), (Buttons.RT, "RT · 右扳机"),
        (Buttons.LB, "LB · 左肩键"), (Buttons.RB, "RB · 右肩键"),
        (Buttons.L3, "L3 · 左摇杆按下"), (Buttons.R3, "R3 · 右摇杆按下"),
        (Buttons.A, "A 键"), (Buttons.B, "B 键"), (Buttons.X, "X 键"), (Buttons.Y, "Y 键"),
        (Buttons.Up, "十字键 · 上"), (Buttons.Down, "十字键 · 下"),
        (Buttons.Left, "十字键 · 左"), (Buttons.Right, "十字键 · 右"),
        (Buttons.View, "View · 返回键"), (Buttons.Menu, "Menu · 菜单键")
    ];

    private readonly Func<int, VibrationEffect, bool> preview;
    private readonly Action<bool> setEditingBindings;
    private readonly Action<bool> setPreviewAvailable;
    private readonly Func<Preferences, bool> save;
    private readonly Action<Guid> activatePreset;
    private readonly ControllerCanvasControl canvas = new() { Dock = DockStyle.Fill };

    private readonly ComboBox presetPicker;
    private readonly Button activatePresetBtn, addPreset, copyPreset, renamePreset, deletePreset;
    private readonly Button mapViewBtn, vibViewBtn, globalSettingsBtn;
    private readonly Label controllerBadge, viewHint, presetStatusLabel, mappingStatusLabel, footerStatus, noticeLabel;
    private readonly Button enableBtn, pauseBtn, saveBtn;

    // Global vibration controls (bottom bar under canvas)
    private readonly ComboBox globalVibMode;
    private readonly NumericUpDown globalVibPercent, globalVibMs;
    private readonly Button previewLeftBtn, previewRightBtn;

    // Inspector panels
    private readonly Panel inspectorHost;
    private readonly Label inspTitle, inspSubTag;
    private readonly Panel buttonInspector, leftStickInspector, rightStickInspector, globalInspector;

    // Button inspector controls
    private readonly ComboBox actionPicker;
    private readonly Label shortcutDisplay, chordHint, vibResolvedHint;
    private readonly Button recordKeyBtn, clearBindingBtn, resetBindingBtn, testButtonVibBtn;
    private readonly Dictionary<VibrationTarget, Button> targetButtons = [];
    private readonly CheckBox customStrengthCheck;
    private readonly TrackBar buttonPercentTrack, buttonMsTrack;
    private readonly NumericUpDown buttonPercentNum, buttonMsNum;
    private readonly Panel triggerExtraCard;
    private readonly NumericUpDown triggerInlineNum;

    // Stick & Global parameter controls
    private readonly ComboBox leftStickModeCombo;
    private readonly CheckBox rightStickEnableCheck;
    private readonly NumericUpDown mouseSpeedNum, leftDeadZoneNum, scrollSpeedNum, rightDeadZoneNum, triggerThresholdNum;
    private readonly NumericUpDown globalMouseNum, globalLeftDzNum, globalScrollNum, globalRightDzNum, globalTriggerNum;

    private ImmutableArray<MappingPreset> drafts;
    private Guid? activePresetId;
    private string activePresetName = "未选择预设";
    private bool updatingUi;
    private bool gripsAvailable, triggersAvailable, backgroundTriggers;
    private int nextPreviewId;
    private int? pendingPreviewId;
    private string previewFeedback = "";

    private VibrationMode SelectedGlobalMode =>
        globalVibMode.SelectedIndex == 1 ? VibrationMode.Triggers : VibrationMode.Grips;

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
        activePresetId = settings.ActivePreset;
        activePresetName = settings.CurrentPreset?.Name ?? "未选择预设";

        SuspendLayout();

        Text = "KindleController 设置";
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
        presetPicker = StyledCombo(155, "编辑预设");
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
            AutoSize = true, ForeColor = Color.FromArgb(251, 191, 36), Margin = new Padding(0, 2, 0, 0), Text = ""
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
                footerStatus.Text = "设置已保存。";
        });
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

        // Card 1: Mapping
        var mapCard = CreateCard("按键映射");
        actionPicker = StyledCombo(322, "按键动作");
        actionPicker.Items.AddRange(["未绑定", "键盘快捷键", "上一页（方向左键）", "下一页（方向右键）", "鼠标左键单击"]);
        actionPicker.SelectedIndexChanged += (_, _) => OnActionChanged();
        shortcutDisplay = new Label
        {
            AutoSize = true, ForeColor = TextPrimary, Font = new Font("Microsoft YaHei UI", 9.5f, FontStyle.Bold),
            Margin = new Padding(0, 4, 0, 4), Text = "当前输出：未绑定"
        };
        var mapBtnRow = new TableLayoutPanel
        {
            ColumnCount = 3, RowCount = 1, Width = 324, Height = 32, Margin = new Padding(0, 2, 0, 0),
            BackColor = Color.Transparent
        };
        mapBtnRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 38f));
        mapBtnRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 31f));
        mapBtnRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 31f));
        recordKeyBtn = PrimaryButton("录入按键…", CaptureShortcutForSelected);
        clearBindingBtn = SmallButton("清空绑定", ClearSelectedBinding);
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
        chordHint = new Label
        {
            AutoSize = true, MaximumSize = new Size(322, 0), ForeColor = Color.FromArgb(251, 191, 36),
            Margin = new Padding(0, 4, 0, 0), Visible = false,
            Text = "LB、RB、Menu 单独绑定时在松开后触发，三键同按优先退出。"
        };
        mapCard.Controls.AddRange([actionPicker, shortcutDisplay, mapBtnRow, chordHint]);

        // Card 2: Per-Button Vibration
        var vibCard = CreateCard("震动反馈（逐键独立配置）");
        var motorGrid = new TableLayoutPanel
        {
            ColumnCount = 4, RowCount = 2, Width = 324, Height = 68, Margin = new Padding(0, 2, 0, 6),
            BackColor = Color.Transparent
        };
        for (int c = 0; c < 4; c++)
            motorGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 25f));
        for (int r = 0; r < 2; r++)
            motorGrid.RowStyles.Add(new RowStyle(SizeType.Percent, 50f));

        for (int i = 0; i < TargetOptions.Length; i++)
        {
            var (target, label, _) = TargetOptions[i];
            var btn = new Button
            {
                Text = label, Dock = DockStyle.Fill, FlatStyle = FlatStyle.Flat,
                Margin = new Padding(2), Padding = Padding.Empty, Cursor = Cursors.Hand,
                Font = new Font("Microsoft YaHei UI", 8.2f),
                BackColor = InputBg, ForeColor = TextPrimary, AccessibleName = $"震动目标_{label}"
            };
            btn.FlatAppearance.BorderColor = BorderCol;
            btn.FlatAppearance.BorderSize = 1;
            btn.Click += (_, _) => OnButtonVibrationTargetPicked(target);
            targetButtons[target] = btn;
            motorGrid.Controls.Add(btn, i % 4, i / 4);
        }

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

        vibCard.Controls.AddRange([motorGrid, vibResolvedHint, customStrengthCheck, pctRow, msRow, testButtonVibBtn]);

        // Card 3: Contextual trigger threshold
        triggerExtraCard = CreateCard("扳机触发阈值（0–255）");
        triggerInlineNum = StyledNumber(32, 250, settings.TriggerThreshold, 1, "扳机触发阈值_快捷", 76);
        triggerInlineNum.ValueChanged += (_, _) => SyncTriggerThreshold((int)triggerInlineNum.Value);
        triggerExtraCard.Controls.Add(LabeledInline("触发阈值（越高需按越深）", triggerInlineNum));

        buttonInspector.Controls.AddRange([mapCard, vibCard, triggerExtraCard]);

        // -- 3b. Left Stick Inspector --
        leftStickInspector = new FlowLayoutPanel
        {
            Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
            FlowDirection = FlowDirection.TopDown, WrapContents = false,
            BackColor = Color.Transparent, Padding = new Padding(0, 2, 0, 10), Visible = false
        };
        var lsCard = CreateCard("左摇杆映射与手感");
        leftStickModeCombo = StyledCombo(322, "左摇杆方向");
        leftStickModeCombo.Items.AddRange(["未绑定", "移动鼠标", "键盘方向键（↑ ↓ ← →）"]);
        leftStickModeCombo.SelectedIndexChanged += (_, _) => OnLeftStickModeChanged();
        mouseSpeedNum = StyledNumber(100, 2500, settings.MouseSpeed, 50, "鼠标满幅速度", 82);
        leftDeadZoneNum = StyledNumber(5, 60, settings.LeftDeadZone, 1, "左摇杆死区", 82);
        mouseSpeedNum.ValueChanged += (_, _) => SyncGlobalNumeric(globalMouseNum, mouseSpeedNum);
        leftDeadZoneNum.ValueChanged += (_, _) => SyncGlobalNumeric(globalLeftDzNum, leftDeadZoneNum);
        lsCard.Controls.AddRange([
            MutedLabel("左摇杆方向模式", new Padding(0, 0, 0, 4)), leftStickModeCombo,
            LabeledInline("鼠标满幅速度（像素/秒）", mouseSpeedNum),
            LabeledInline("左摇杆死区（%）", leftDeadZoneNum)
        ]);
        leftStickInspector.Controls.Add(lsCard);

        // -- 3c. Right Stick Inspector --
        rightStickInspector = new FlowLayoutPanel
        {
            Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
            FlowDirection = FlowDirection.TopDown, WrapContents = false,
            BackColor = Color.Transparent, Padding = new Padding(0, 2, 0, 10), Visible = false
        };
        var rsCard = CreateCard("右摇杆滚轮与手感");
        rightStickEnableCheck = new CheckBox
        {
            Text = "启用右摇杆上下滚动页面", AutoSize = true, ForeColor = TextPrimary,
            Margin = new Padding(0, 2, 0, 6), AccessibleName = "右摇杆滚动开关"
        };
        rightStickEnableCheck.CheckedChanged += (_, _) => OnRightStickToggled();
        scrollSpeedNum = StyledNumber(1, 20, settings.ScrollSpeed, 1, "滚动满幅速度", 82);
        rightDeadZoneNum = StyledNumber(5, 60, settings.RightDeadZone, 1, "右摇杆死区", 82);
        scrollSpeedNum.ValueChanged += (_, _) => SyncGlobalNumeric(globalScrollNum, scrollSpeedNum);
        rightDeadZoneNum.ValueChanged += (_, _) => SyncGlobalNumeric(globalRightDzNum, rightDeadZoneNum);
        rsCard.Controls.AddRange([
            rightStickEnableCheck,
            LabeledInline("滚动满幅速度（格/秒）", scrollSpeedNum),
            LabeledInline("右摇杆死区（%）", rightDeadZoneNum)
        ]);
        rightStickInspector.Controls.Add(rsCard);

        // -- 3d. Global Settings Inspector --
        globalInspector = new FlowLayoutPanel
        {
            Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
            FlowDirection = FlowDirection.TopDown, WrapContents = false,
            BackColor = Color.Transparent, Padding = new Padding(0, 2, 0, 10), Visible = false
        };
        var globalCard = CreateCard("全局移动与触发参数");
        globalMouseNum = StyledNumber(100, 2500, settings.MouseSpeed, 50, "全局鼠标速度", 82);
        globalLeftDzNum = StyledNumber(5, 60, settings.LeftDeadZone, 1, "全局左摇杆死区", 82);
        globalScrollNum = StyledNumber(1, 20, settings.ScrollSpeed, 1, "全局滚动速度", 82);
        globalRightDzNum = StyledNumber(5, 60, settings.RightDeadZone, 1, "全局右摇杆死区", 82);
        globalTriggerNum = StyledNumber(32, 250, settings.TriggerThreshold, 1, "全局扳机阈值", 82);
        globalMouseNum.ValueChanged += (_, _) => SyncGlobalNumeric(mouseSpeedNum, globalMouseNum);
        globalLeftDzNum.ValueChanged += (_, _) => SyncGlobalNumeric(leftDeadZoneNum, globalLeftDzNum);
        globalScrollNum.ValueChanged += (_, _) => SyncGlobalNumeric(scrollSpeedNum, globalScrollNum);
        globalRightDzNum.ValueChanged += (_, _) => SyncGlobalNumeric(rightDeadZoneNum, globalRightDzNum);
        globalTriggerNum.ValueChanged += (_, _) => SyncTriggerThreshold((int)globalTriggerNum.Value);
        triggerThresholdNum = globalTriggerNum;
        globalCard.Controls.AddRange([
            LabeledInline("鼠标满幅速度（像素/秒）", globalMouseNum),
            LabeledInline("左摇杆死区（%）", globalLeftDzNum),
            LabeledInline("滚动满幅速度（格/秒）", globalScrollNum),
            LabeledInline("右摇杆死区（%）", globalRightDzNum),
            LabeledInline("扳机触发阈值（0–255）", globalTriggerNum)
        ]);
        globalInspector.Controls.Add(globalCard);

        inspectorHost.Controls.AddRange([buttonInspector, leftStickInspector, rightStickInspector, globalInspector]);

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
        viewToggleRow.Controls.AddRange([mapViewBtn, vibViewBtn]);
        viewHint = new Label
        {
            Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleRight, ForeColor = TextMuted,
            Text = "点击任意按键配置映射与震动 · 切到「震动视图」可总览整支手柄马达分配"
        };
        canvasTopBar.Controls.Add(viewToggleRow, 0, 0);
        canvasTopBar.Controls.Add(viewHint, 1, 0);

        var globalVibBar = new FlowLayoutPanel
        {
            Dock = DockStyle.Bottom, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
            WrapContents = true, BackColor = SubBarBg, Padding = new Padding(12, 7, 12, 7)
        };
        globalVibBar.Paint += (_, e) =>
        {
            using var pen = new Pen(BorderCol);
            e.Graphics.DrawLine(pen, 0, 0, globalVibBar.Width, 0);
        };
        globalVibMode = StyledCombo(136, "震动模式");
        globalVibMode.Items.AddRange(["双握把同步短震", "同侧扳机轻震"]);
        globalVibMode.SelectedIndex = settings.VibrationMode == VibrationMode.Triggers ? 1 : 0;
        globalVibPercent = StyledNumber(0, 100, settings.VibrationPercent, 1, "全局震动强度", 56);
        globalVibMs = StyledNumber(10, 250, settings.VibrationMilliseconds, 5, "全局震动时长", 60);
        previewLeftBtn = SmallButton("试左侧", () => PreviewGlobal(Buttons.LT));
        previewRightBtn = SmallButton("试右侧", () => PreviewGlobal(Buttons.RT));

        globalVibMode.SelectedIndexChanged += (_, _) =>
        {
            pendingPreviewId = null;
            previewFeedback = "";
            RefreshCanvasAndInspector();
            UpdatePreviewAvailability();
        };
        globalVibPercent.ValueChanged += (_, _) => RefreshCanvasAndInspector();
        globalVibMs.ValueChanged += (_, _) => RefreshCanvasAndInspector();

        globalVibBar.Controls.AddRange([
            MutedLabel("全局默认震动", new Padding(0, 6, 6, 0)), globalVibMode,
            MutedLabel("强度%", new Padding(10, 6, 4, 0)), globalVibPercent,
            MutedLabel("时长ms", new Padding(8, 6, 4, 0)), globalVibMs,
            previewLeftBtn, previewRightBtn
        ]);

        centerContainer.Controls.Add(canvas);
        centerContainer.Controls.Add(canvasTopBar);
        centerContainer.Controls.Add(globalVibBar);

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
            UpdatePresetButtons();
            RefreshCanvasAndInspector();
        };

        int initialIndex = settings.CurrentPreset is { } current ? drafts.IndexOf(current) : drafts.IsEmpty ? -1 : 0;
        RefreshPresets(initialIndex);
        UpdatePresetButtons();
        SetViewMode(CanvasViewMode.Mapping);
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
    internal void SelectLeftStickForTest() => SelectCanvasTarget(CanvasSelection.LeftStick);
    internal void SetViewModeForTest(CanvasViewMode mode) => SetViewMode(mode);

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
            footerStatus.Text = previewFeedback;
        }
        if (prevActive != activePresetId || prevActiveName != activePresetName)
            UpdatePresetButtons();
        if (prevTriggers != triggersAvailable || prevGrips != gripsAvailable || prevBackgroundTriggers != backgroundTriggers)
        {
            canvas.SetState(SelectedPreset, SelectedGlobalMode, (int)globalVibPercent.Value, (int)globalVibMs.Value, triggersAvailable);
            RefreshInspector();
        }
        else
        {
            UpdatePreviewAvailability();
        }
    }

    private Preferences BuildPreferences() => new()
    {
        VibrationMode = SelectedGlobalMode,
        VibrationPercent = (int)globalVibPercent.Value,
        VibrationMilliseconds = (int)globalVibMs.Value,
        MouseSpeed = (int)globalMouseNum.Value,
        LeftDeadZone = (int)globalLeftDzNum.Value,
        ScrollSpeed = (int)globalScrollNum.Value,
        RightDeadZone = (int)globalRightDzNum.Value,
        TriggerThreshold = (int)triggerThresholdNum.Value,
        Presets = drafts
    };

    private void RefreshPresets(int selectedIndex)
    {
        updatingUi = true;
        try
        {
            presetPicker.Items.Clear();
            foreach (var preset in drafts)
                presetPicker.Items.Add(preset.Name);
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
            footerStatus.Text = $"已保存并切换当前预设为「{p.Name}」。";
        }
    }

    private void SaveDraft(ImmutableArray<MappingPreset> updated, int selectedIndex)
    {
        drafts = updated;
        RefreshPresets(selectedIndex);
        footerStatus.Text = "有未保存的改动（点击「保存设置」生效）。";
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
        footerStatus.Text = "有未保存的改动（点击「保存设置」生效）。";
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
            viewHint.Text = "点击任意按键配置映射与震动 · 切到「震动视图」可总览整支手柄马达分配";
        }
        else
        {
            activatePresetBtn.Text = "设为当前使用";
            activatePresetBtn.BackColor = AccentCyan;
            activatePresetBtn.ForeColor = Color.White;
            viewHint.ForeColor = Color.FromArgb(251, 191, 36);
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
        canvas.SetState(SelectedPreset, SelectedGlobalMode, (int)globalVibPercent.Value, (int)globalVibMs.Value, triggersAvailable);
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
            leftStickInspector.Visible = sel.Kind == CanvasTargetKind.LeftStick;
            rightStickInspector.Visible = sel.Kind == CanvasTargetKind.RightStick;
            globalInspector.Visible = sel.Kind == CanvasTargetKind.Global;

            if (sel.Kind == CanvasTargetKind.Button)
            {
                var btn = sel.Button;
                inspTitle.Text = GetButtonTitle(btn);
                Binding binding = default;
                bool hasBinding = hasPreset && preset!.Bindings.TryGetValue(btn, out binding);

                inspSubTag.Text = !hasPreset ? "请先新建或选择一个预设"
                    : hasBinding ? $"已映射：{ControllerCanvasControl.ShortActionName(binding)}" : "未绑定";
                inspSubTag.ForeColor = hasBinding ? AccentCyan : TextMuted;

                buttonInspector.Enabled = hasPreset;
                actionPicker.SelectedIndex = !hasBinding ? 0 : binding.Action switch
                {
                    BindingAction.Keyboard => 1,
                    BindingAction.PreviousPage => 2,
                    BindingAction.NextPage => 3,
                    BindingAction.LeftClick => 4,
                    _ => 0
                };
                shortcutDisplay.Text = hasBinding
                    ? $"当前输出：{ControllerCanvasControl.ShortActionName(binding)}"
                    : "当前输出：未绑定";
                clearBindingBtn.Enabled = hasBinding;
                bool hasDefaultPreset = hasPreset && MappingPreset.Defaults.Any(d => d.Id == preset!.Id);
                resetBindingBtn.Visible = hasDefaultPreset;
                chordHint.Visible = (btn & (Buttons.LB | Buttons.RB | Buttons.Menu)) != 0;

                var vib = hasBinding ? binding.EffectiveVibration(btn) : new ButtonVibration(VibrationTarget.None);
                var resolved = VibrationResolver.ResolveTarget(vib.Target, SelectedGlobalMode, btn);
                int effectivePct = vib.Percent ?? (int)globalVibPercent.Value;
                int effectiveMs = vib.Milliseconds ?? (int)globalVibMs.Value;

                foreach (var (target, _, accent) in TargetOptions)
                {
                    var tBtn = targetButtons[target];
                    tBtn.Enabled = hasBinding;
                    bool isSelected = hasBinding && vib.Target == target;
                    tBtn.BackColor = isSelected ? Color.FromArgb(34, accent) : InputBg;
                    tBtn.ForeColor = !hasBinding ? TextMuted : isSelected ? Color.White : TextPrimary;
                    tBtn.FlatAppearance.BorderColor = isSelected ? accent : BorderCol;
                    tBtn.FlatAppearance.BorderSize = isSelected ? 2 : 1;
                }

                if (!hasBinding)
                {
                    vibResolvedHint.ForeColor = TextMuted;
                    vibResolvedHint.Text = "先为该按键绑定动作后，即可配置专属震动反馈。";
                }
                else if (resolved == VibrationTarget.None)
                {
                    vibResolvedHint.ForeColor = TextMuted;
                    vibResolvedHint.Text = "此按键触发时不震动。";
                }
                else if (VibrationResolver.UsesTriggerMotors(resolved) && !backgroundTriggers)
                {
                    vibResolvedHint.ForeColor = Color.FromArgb(251, 191, 36);
                    string capability = triggersAvailable ? "当前接口仅支持设置窗口试震" : "等待检测扳机马达";
                    vibResolvedHint.Text = $"目标：{ControllerCanvasControl.ShortTargetName(resolved)}马达 · {effectivePct}% · {effectiveMs}ms（{capability}）";
                }
                else
                {
                    vibResolvedHint.ForeColor = TextMuted;
                    string src = vib.Target == VibrationTarget.FollowGlobal ? "（跟随全局模式）" : "";
                    string paramSrc = vib.Percent.HasValue || vib.Milliseconds.HasValue ? "自定义参数" : "跟随全局参数";
                    vibResolvedHint.Text = $"实际驱动：{ControllerCanvasControl.ShortTargetName(resolved)}马达{src} · {effectivePct}% · {effectiveMs}ms（{paramSrc}）";
                }

                bool canEditStrength = hasBinding && resolved != VibrationTarget.None;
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
            }
            else if (sel.Kind == CanvasTargetKind.LeftStick)
            {
                inspTitle.Text = "左摇杆方向";
                inspSubTag.Text = hasPreset ? $"预设：{preset!.Name}" : "无可用预设";
                inspSubTag.ForeColor = AccentCyan;
                leftStickInspector.Enabled = hasPreset;
                leftStickModeCombo.SelectedIndex = hasPreset ? (int)preset!.EffectiveLeftStick : 0;
            }
            else if (sel.Kind == CanvasTargetKind.RightStick)
            {
                inspTitle.Text = "右摇杆方向";
                inspSubTag.Text = hasPreset ? $"预设：{preset!.Name}" : "无可用预设";
                inspSubTag.ForeColor = AccentCyan;
                rightStickInspector.Enabled = hasPreset;
                rightStickEnableCheck.Checked = hasPreset && preset!.UseReadingSticks;
            }
            else
            {
                inspTitle.Text = "全局参数";
                inspSubTag.Text = "适用于所有预设的默认移动与触发手感";
                inspSubTag.ForeColor = TextMuted;
            }
        }
        finally
        {
            updatingUi = false;
        }
        UpdatePreviewAvailability();
    }

    private void OnActionChanged()
    {
        if (updatingUi || canvas.Selected.Kind != CanvasTargetKind.Button)
            return;
        var btn = canvas.Selected.Button;
        int idx = actionPicker.SelectedIndex;
        if (idx == 0)
        {
            ClearSelectedBinding();
            return;
        }
        if (idx == 1)
        {
            if (SelectedPreset is { } p && p.Bindings.TryGetValue(btn, out var cur) && cur.Action == BindingAction.Keyboard)
                return;
            CaptureShortcutForSelected();
            return;
        }
        var action = idx switch
        {
            2 => BindingAction.PreviousPage,
            3 => BindingAction.NextPage,
            4 => BindingAction.LeftClick,
            _ => BindingAction.PreviousPage
        };
        MutateSelectedPreset(preset =>
        {
            ButtonVibration? existingVib = preset.Bindings.TryGetValue(btn, out var old) ? old.Vibration : null;
            return preset with { Bindings = preset.Bindings.SetItem(btn, new(action, default, existingVib)) };
        });
    }

    private void CaptureShortcutForSelected()
    {
        if (canvas.Selected.Kind != CanvasTargetKind.Button || SelectedPreset is null)
            return;
        var btn = canvas.Selected.Button;
        setEditingBindings(true);
        try
        {
            if (ShortcutCapture.Read(this) is { } shortcut)
            {
                MutateSelectedPreset(preset =>
                {
                    ButtonVibration? existingVib = preset.Bindings.TryGetValue(btn, out var old) ? old.Vibration : null;
                    return preset with { Bindings = preset.Bindings.SetItem(btn, new(BindingAction.Keyboard, shortcut, existingVib)) };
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

    private void ClearSelectedBinding()
    {
        if (canvas.Selected.Kind != CanvasTargetKind.Button)
            return;
        var btn = canvas.Selected.Button;
        MutateSelectedPreset(preset => preset with { Bindings = preset.Bindings.Remove(btn) });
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

    private void OnButtonVibrationTargetPicked(VibrationTarget target)
    {
        if (updatingUi || canvas.Selected.Kind != CanvasTargetKind.Button)
            return;
        var btn = canvas.Selected.Button;
        MutateSelectedPreset(preset =>
        {
            if (!preset.Bindings.TryGetValue(btn, out var binding))
                return preset;
            var prev = binding.EffectiveVibration(btn);
            var nextVib = prev with { Target = target };
            return preset with { Bindings = preset.Bindings.SetItem(btn, binding with { Vibration = nextVib }) };
        });
        if (SelectedPreset is { } p && p.Bindings.TryGetValue(btn, out var updated))
        {
            var eff = VibrationResolver.Resolve(updated.EffectiveVibration(btn), btn, BuildPreferences());
            canvas.PulseMotors(eff.ToRumble(), eff.Milliseconds);
        }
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

    private void OnLeftStickModeChanged()
    {
        if (updatingUi)
            return;
        var mode = (LeftStickMode)leftStickModeCombo.SelectedIndex;
        MutateSelectedPreset(preset => preset with { LeftStick = mode });
    }

    private void OnRightStickToggled()
    {
        if (updatingUi)
            return;
        bool enabled = rightStickEnableCheck.Checked;
        MutateSelectedPreset(preset => preset with
        {
            UseReadingSticks = enabled,
            LeftStick = preset.LeftStick ?? preset.EffectiveLeftStick
        });
    }

    private void SyncTriggerThreshold(int value)
    {
        if (updatingUi)
            return;
        updatingUi = true;
        try
        {
            triggerInlineNum.Value = value;
            globalTriggerNum.Value = value;
        }
        finally
        {
            updatingUi = false;
        }
        footerStatus.Text = "有未保存的改动（点击「保存设置」生效）。";
    }

    private void SyncGlobalNumeric(NumericUpDown? peer, NumericUpDown source)
    {
        if (updatingUi || peer is null)
            return;
        updatingUi = true;
        try
        {
            peer.Value = source.Value;
        }
        finally
        {
            updatingUi = false;
        }
        footerStatus.Text = "有未保存的改动（点击「保存设置」生效）。";
    }

    private void PreviewSelectedButton()
    {
        if (canvas.Selected.Kind != CanvasTargetKind.Button || SelectedPreset is not { } preset ||
            !preset.Bindings.TryGetValue(canvas.Selected.Button, out var binding))
            return;
        var btn = canvas.Selected.Button;
        var effect = VibrationResolver.Resolve(binding.EffectiveVibration(btn), btn, BuildPreferences());
        SendPreview(effect);
    }

    private void PreviewGlobal(Buttons side)
    {
        var effect = new VibrationEffect(VibrationTarget.FollowGlobal,
            (int)globalVibPercent.Value, (int)globalVibMs.Value, SelectedGlobalMode, side);
        SendPreview(effect);
    }

    private void OnMotorHotspotClicked(CanvasMotorZone zone)
    {
        var target = zone switch
        {
            CanvasMotorZone.LeftTrigger => VibrationTarget.LeftTrigger,
            CanvasMotorZone.RightTrigger => VibrationTarget.RightTrigger,
            CanvasMotorZone.LeftGrip => VibrationTarget.LeftGrip,
            CanvasMotorZone.RightGrip => VibrationTarget.RightGrip,
            _ => VibrationTarget.None
        };
        if (target == VibrationTarget.None)
            return;
        var effect = new VibrationEffect(target, (int)globalVibPercent.Value, (int)globalVibMs.Value, SelectedGlobalMode);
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
            footerStatus.Text = previewFeedback;
        }
        UpdatePreviewAvailability();
    }

    private void UpdatePreviewAvailability()
    {
        bool anyController = gripsAvailable || triggersAvailable;
        previewLeftBtn.Enabled = previewRightBtn.Enabled = anyController;
        if (!anyController && string.IsNullOrEmpty(previewFeedback))
            footerStatus.Text = "未检测到手柄：请按手柄西瓜键开机，连上后即可点试震。";
        else if (anyController && footerStatus.Text == "未检测到手柄：请按手柄西瓜键开机，连上后即可点试震。")
            footerStatus.Text = "";

        if (canvas.Selected.Kind == CanvasTargetKind.Button && SelectedPreset is { } preset &&
            preset.Bindings.TryGetValue(canvas.Selected.Button, out var binding))
        {
            var resolved = VibrationResolver.ResolveTarget(binding.EffectiveVibration(canvas.Selected.Button).Target,
                SelectedGlobalMode, canvas.Selected.Button);
            testButtonVibBtn.Enabled = resolved != VibrationTarget.None && anyController;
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
        catch
        {
            // Ignore on Windows versions without dark titlebar attribute.
        }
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
