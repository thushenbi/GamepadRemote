using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using KindleController.Core;
using Binding = KindleController.Core.Binding;
using Shortcut = KindleController.Core.Shortcut;

namespace KindleController;

internal readonly record struct PickedBinding(BindingAction Action, Shortcut Shortcut = default);

internal sealed class ShortcutCapture : Form, IMessageFilter
{
    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(nint hwnd, int attr, ref int value, int size);

    private static readonly Color WindowBg = Color.FromArgb(18, 23, 34);
    private static readonly Color HeaderBg = Color.FromArgb(22, 28, 42);
    private static readonly Color CardBg = Color.FromArgb(27, 34, 50);
    private static readonly Color InputBg = Color.FromArgb(17, 22, 34);
    private static readonly Color BorderCol = Color.FromArgb(42, 53, 75);
    private static readonly Color TextPrimary = Color.FromArgb(234, 241, 252);
    private static readonly Color TextMuted = Color.FromArgb(142, 160, 188);
    private static readonly Color AccentCyan = Color.FromArgb(14, 165, 233);
    private static readonly Color AccentCyanSoft = Color.FromArgb(30, 58, 86);
    private static readonly Color AccentEmerald = Color.FromArgb(16, 185, 129);

    private readonly List<ushort> keys = [];
    private readonly HashSet<ushort> down = [];
    private BindingAction selectedAction = BindingAction.Keyboard;

    private readonly FlowLayoutPanel chipHost;
    private readonly Label statusLabel;
    private readonly Button recordToggleBtn;
    private readonly Button clearBtn;
    private readonly Button mainTabBtn, extraTabBtn;
    private readonly VirtualKeyboardCanvas keyboardCanvas;
    private readonly VirtualMouseCanvas mouseCanvas;
    private readonly Dictionary<BindingAction, Button> specialButtons = [];
    private readonly Button okBtn;

    private bool recording;

    private ShortcutCapture(Buttons targetButton, string buttonTitle, Binding? initial)
    {
        SuspendLayout();

        Text = string.IsNullOrWhiteSpace(buttonTitle) ? "选择键盘或鼠标映射" : $"设置映射 — {buttonTitle}";
        Icon = AppIcon.Default;
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.Sizable;
        AutoScaleDimensions = new SizeF(96f, 96f);
        AutoScaleMode = AutoScaleMode.Dpi;
        MinimizeBox = false;
        MaximizeBox = true;
        MinimumSize = new Size(920, 480);
        ClientSize = new Size(1220, 620);
        BackColor = WindowBg;
        ForeColor = TextPrimary;
        Font = new Font("Microsoft YaHei UI", 9.5f);
        ImeMode = ImeMode.Disable;
        KeyPreview = false;

        if (initial is { } b && b.Action != BindingAction.Vibration)
        {
            selectedAction = b.Action;
            if (b.Action == BindingAction.Keyboard && b.Shortcut.IsValid)
                keys.AddRange(b.Shortcut.OutputKeys());
        }

        // ===== 1. Top Preview & Controls Bar =====
        var topBar = new TableLayoutPanel
        {
            Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 2, RowCount = 1, BackColor = HeaderBg, Padding = new Padding(14, 10, 14, 10)
        };
        topBar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        topBar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        topBar.Paint += (_, e) =>
        {
            using var pen = new Pen(BorderCol);
            e.Graphics.DrawLine(pen, 0, topBar.Height - 1, topBar.Width, topBar.Height - 1);
        };

        chipHost = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill, Height = 36, WrapContents = false, AutoScroll = true,
            BackColor = InputBg, Padding = new Padding(6, 4, 6, 4), Margin = new Padding(0, 0, 10, 0)
        };
        chipHost.Paint += (_, e) =>
        {
            using var pen = new Pen(recording ? AccentCyan : BorderCol, recording ? 1.5f : 1f);
            e.Graphics.DrawRectangle(pen, 0, 0, chipHost.Width - 1, chipHost.Height - 1);
        };

        var topActions = new FlowLayoutPanel
        {
            AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
            WrapContents = false, BackColor = Color.Transparent, Margin = Padding.Empty
        };
        recordToggleBtn = StyledButton("⌨ 实体键盘直录", () => SetRecording(!recording));
        recordToggleBtn.AccessibleName = "实体键盘直录";
        recordToggleBtn.Padding = new Padding(10, 5, 10, 5);
        clearBtn = StyledButton("清空", () =>
        {
            SetRecording(false);
            keys.Clear();
            selectedAction = BindingAction.Keyboard;
            RefreshState();
        });
        clearBtn.Padding = new Padding(10, 5, 10, 5);
        topActions.Controls.AddRange([recordToggleBtn, clearBtn]);
        topBar.Controls.Add(chipHost, 0, 0);
        topBar.Controls.Add(topActions, 1, 0);

        // ===== 2. Bottom Footer Bar =====
        var footer = new TableLayoutPanel
        {
            Dock = DockStyle.Bottom, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 2, RowCount = 1, BackColor = HeaderBg, Padding = new Padding(14, 9, 14, 9)
        };
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        footer.Paint += (_, e) =>
        {
            using var pen = new Pen(BorderCol);
            e.Graphics.DrawLine(pen, 0, 0, footer.Width, 0);
        };

        statusLabel = new Label
        {
            Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft,
            ForeColor = TextMuted, Text = ""
        };
        var footerBtns = new FlowLayoutPanel
        {
            AutoSize = true, WrapContents = false, BackColor = Color.Transparent, Margin = Padding.Empty
        };
        okBtn = PrimaryButton("确定", () => DialogResult = DialogResult.OK);
        okBtn.Padding = new Padding(18, 5, 18, 5);
        var cancelBtn = StyledButton("取消", () => DialogResult = DialogResult.Cancel);
        cancelBtn.Padding = new Padding(16, 5, 16, 5);
        footerBtns.Controls.AddRange([okBtn, cancelBtn]);
        footer.Controls.Add(statusLabel, 0, 0);
        footer.Controls.Add(footerBtns, 1, 0);

        // ===== 3. Center Split: Left Virtual Keyboard + Right Mouse & Special Actions =====
        var body = new TableLayoutPanel
        {
            Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1,
            BackColor = WindowBg, Padding = new Padding(14, 10, 14, 10)
        };
        body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 75f));
        body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 25f));
        body.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        // -- Left: Keyboard Panel --
        var kbCard = new Panel
        {
            Dock = DockStyle.Fill, BackColor = CardBg, Padding = new Padding(10, 8, 10, 10),
            Margin = new Padding(0, 0, 10, 0)
        };
        kbCard.Paint += (_, e) =>
        {
            using var pen = new Pen(BorderCol);
            e.Graphics.DrawRectangle(pen, 0, 0, kbCard.Width - 1, kbCard.Height - 1);
        };

        var kbHeader = new TableLayoutPanel
        {
            Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 2, RowCount = 1, BackColor = Color.Transparent, Padding = new Padding(0, 0, 0, 6)
        };
        kbHeader.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        kbHeader.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

        var tabRow = new FlowLayoutPanel
        {
            AutoSize = true, WrapContents = false, BackColor = Color.Transparent, Margin = Padding.Empty
        };
        mainTabBtn = SegmentButton("主键盘 + 方向区", () => SwitchKeyboardTab(0));
        extraTabBtn = SegmentButton("小键盘 + 媒体/功能键", () => SwitchKeyboardTab(1));
        tabRow.Controls.AddRange([mainTabBtn, extraTabBtn]);

        var kbTip = new Label
        {
            Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleRight,
            ForeColor = TextMuted, Font = new Font("Microsoft YaHei UI", 8.2f),
            Text = "点选组合 · 再点取消"
        };
        kbHeader.Controls.Add(tabRow, 0, 0);
        kbHeader.Controls.Add(kbTip, 1, 0);

        keyboardCanvas = new VirtualKeyboardCanvas { Dock = DockStyle.Fill };
        keyboardCanvas.KeyClicked += OnVirtualKeyClicked;
        kbCard.Controls.Add(keyboardCanvas);
        kbCard.Controls.Add(kbHeader);

        // -- Right: Mouse Schematic + Special Actions --
        var rightStack = new TableLayoutPanel
        {
            Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2,
            BackColor = Color.Transparent, Margin = Padding.Empty
        };
        rightStack.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        rightStack.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        rightStack.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        var mouseCard = new Panel
        {
            Dock = DockStyle.Fill, BackColor = CardBg, Padding = new Padding(10, 8, 10, 8),
            Margin = new Padding(0, 0, 0, 8)
        };
        mouseCard.Paint += (_, e) =>
        {
            using var pen = new Pen(BorderCol);
            e.Graphics.DrawRectangle(pen, 0, 0, mouseCard.Width - 1, mouseCard.Height - 1);
        };
        var mouseTitle = new Label
        {
            Dock = DockStyle.Top, AutoSize = true, Text = "鼠标操作（直接点选）",
            ForeColor = TextMuted, Font = new Font("Microsoft YaHei UI", 8.5f, FontStyle.Bold),
            Padding = new Padding(0, 0, 0, 4)
        };
        mouseCanvas = new VirtualMouseCanvas { Dock = DockStyle.Fill };
        mouseCanvas.ActionClicked += OnNonKeyboardActionPicked;
        mouseCard.Controls.Add(mouseCanvas);
        mouseCard.Controls.Add(mouseTitle);

        var specialCard = new TableLayoutPanel
        {
            Dock = DockStyle.Fill, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 1, RowCount = 0,
            BackColor = CardBg, Padding = new Padding(10, 8, 10, 10), Margin = Padding.Empty
        };
        specialCard.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
        specialCard.Paint += (_, e) =>
        {
            using var pen = new Pen(BorderCol);
            e.Graphics.DrawRectangle(pen, 0, 0, specialCard.Width - 1, specialCard.Height - 1);
        };

        bool isStick = (targetButton & StickDirections.All) != 0;
        bool isVertical = (targetButton & StickDirections.Vertical) != 0;
        if (isStick)
        {
            specialCard.RowCount += 2;
            specialCard.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            specialCard.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            specialCard.Controls.Add(new Label
            {
                Text = "摇杆恒速输出", AutoSize = true, ForeColor = TextMuted,
                Font = new Font("Microsoft YaHei UI", 8.5f, FontStyle.Bold), Margin = new Padding(0, 0, 0, 4)
            }, 0, specialCard.RowCount - 2);
            var stickGrid = new TableLayoutPanel
            {
                ColumnCount = isVertical ? 2 : 1, RowCount = 1, Height = 34,
                Dock = DockStyle.Fill, BackColor = Color.Transparent, Margin = new Padding(0, 0, 0, 8)
            };
            stickGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, isVertical ? 50f : 100f));
            if (isVertical)
                stickGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));
            stickGrid.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
            stickGrid.Controls.Add(AddSpecialButton(BindingAction.MovePointer, "移动鼠标"), 0, 0);
            if (isVertical)
                stickGrid.Controls.Add(AddSpecialButton(BindingAction.ScrollPage, "滚动页面"), 1, 0);
            specialCard.Controls.Add(stickGrid, 0, specialCard.RowCount - 1);
        }

        specialCard.RowCount += 2;
        specialCard.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        specialCard.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        specialCard.Controls.Add(new Label
        {
            Text = "阅读专用（防连翻）", AutoSize = true, ForeColor = TextMuted,
            Font = new Font("Microsoft YaHei UI", 8.5f, FontStyle.Bold), Margin = new Padding(0, 0, 0, 4)
        }, 0, specialCard.RowCount - 2);
        var readGrid = new TableLayoutPanel
        {
            ColumnCount = 2, RowCount = 1, Height = 34,
            Dock = DockStyle.Fill, BackColor = Color.Transparent, Margin = Padding.Empty
        };
        readGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));
        readGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));
        readGrid.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
        readGrid.Controls.Add(AddSpecialButton(BindingAction.PreviousPage, "上一页"), 0, 0);
        readGrid.Controls.Add(AddSpecialButton(BindingAction.NextPage, "下一页"), 1, 0);
        specialCard.Controls.Add(readGrid, 0, specialCard.RowCount - 1);

        rightStack.Controls.Add(mouseCard, 0, 0);
        rightStack.Controls.Add(specialCard, 0, 1);

        body.Controls.Add(kbCard, 0, 0);
        body.Controls.Add(rightStack, 1, 0);

        Controls.Add(body);
        Controls.Add(topBar);
        Controls.Add(footer);

        CancelButton = cancelBtn;
        SwitchKeyboardTab(0);
        RefreshState();

        HandleCreated += (_, _) => TryEnableDarkTitleBar();
        Shown += (_, _) =>
        {
            ClampToScreen();
            if (initial is null || initial.Value.Action == BindingAction.Vibration)
                SetRecording(true);
        };
        Deactivate += (_, _) => SetRecording(false);

        ResumeLayout(false);
        PerformLayout();
    }

    private void ClampToScreen()
    {
        var area = Screen.FromControl(Owner ?? this).WorkingArea;
        int maxW = (int)(area.Width * 0.92);
        int maxH = (int)(area.Height * 0.88);
        if (Width > maxW || Height > maxH)
        {
            Size = new Size(Math.Min(Width, maxW), Math.Min(Height, maxH));
            CenterToParent();
        }
    }

    private Button AddSpecialButton(BindingAction action, string label)
    {
        var btn = new Button
        {
            Text = label, Dock = DockStyle.Fill, FlatStyle = FlatStyle.Flat, Cursor = Cursors.Hand,
            BackColor = InputBg, ForeColor = TextPrimary, Margin = new Padding(2, 0, 2, 0),
            Padding = Padding.Empty,
            Font = new Font("Microsoft YaHei UI", 9f), AccessibleName = $"特殊动作_{label}"
        };
        btn.FlatAppearance.BorderColor = BorderCol;
        btn.FlatAppearance.BorderSize = 1;
        btn.Click += (_, _) => OnNonKeyboardActionPicked(action);
        specialButtons[action] = btn;
        return btn;
    }

    private void SwitchKeyboardTab(int tab)
    {
        keyboardCanvas.TabIndexMode = tab;
        StyleSegment(mainTabBtn, tab == 0);
        StyleSegment(extraTabBtn, tab == 1);
    }

    private void OnVirtualKeyClicked(ushort vk)
    {
        SetRecording(false);
        if (selectedAction != BindingAction.Keyboard)
        {
            selectedAction = BindingAction.Keyboard;
            keys.Clear();
        }
        int existing = keys.IndexOf(vk);
        if (existing >= 0)
            keys.RemoveAt(existing);
        else
            keys.Add(vk);
        RefreshState();
    }

    private void OnNonKeyboardActionPicked(BindingAction action)
    {
        SetRecording(false);
        keys.Clear();
        selectedAction = action;
        RefreshState();
    }

    private void SetRecording(bool value)
    {
        recording = value;
        down.Clear();
        recordToggleBtn.BackColor = recording ? AccentCyan : CardBg;
        recordToggleBtn.ForeColor = recording ? Color.White : TextPrimary;
        recordToggleBtn.FlatAppearance.BorderColor = recording ? AccentCyan : BorderCol;
        recordToggleBtn.Text = recording ? "● 正在监听键盘…" : "⌨ 实体键盘直录";
        chipHost.Invalidate();
        UpdateStatusText();
    }

    private void RefreshState()
    {
        keyboardCanvas.SetSelectedKeys(selectedAction == BindingAction.Keyboard ? keys : []);
        mouseCanvas.SelectedAction = selectedAction;
        foreach (var (action, btn) in specialButtons)
        {
            bool active = selectedAction == action;
            btn.BackColor = active ? AccentCyanSoft : InputBg;
            btn.ForeColor = active ? Color.White : TextPrimary;
            btn.FlatAppearance.BorderColor = active ? AccentCyan : BorderCol;
            btn.FlatAppearance.BorderSize = active ? 2 : 1;
        }

        chipHost.SuspendLayout();
        chipHost.Controls.Clear();
        if (selectedAction == BindingAction.Keyboard)
        {
            if (keys.Count == 0)
            {
                chipHost.Controls.Add(new Label
                {
                    AutoSize = true, ForeColor = TextMuted, Margin = new Padding(4, 6, 4, 0),
                    Text = recording ? "请按下实体键盘（支持组合键），或直接点击下方虚拟键盘 / 鼠标" : "未选择 — 点击下方虚拟键盘或鼠标即可添加"
                });
            }
            else
            {
                for (int i = 0; i < keys.Count; i++)
                {
                    if (i > 0)
                    {
                        chipHost.Controls.Add(new Label
                        {
                            Text = "+", AutoSize = true, ForeColor = TextMuted,
                            Font = new Font("Microsoft YaHei UI", 9.5f, FontStyle.Bold),
                            Margin = new Padding(2, 5, 2, 0)
                        });
                    }
                    ushort vk = keys[i];
                    chipHost.Controls.Add(CreateChip(KeyName(vk), () =>
                    {
                        SetRecording(false);
                        keys.Remove(vk);
                        RefreshState();
                    }));
                }
            }
        }
        else
        {
            chipHost.Controls.Add(CreateChip(ActionDisplayName(selectedAction), () =>
            {
                selectedAction = BindingAction.Keyboard;
                keys.Clear();
                RefreshState();
            }, AccentEmerald));
        }
        chipHost.ResumeLayout();

        bool hasSelection = selectedAction != BindingAction.Keyboard || keys.Count > 0;
        okBtn.Enabled = hasSelection;
        clearBtn.Enabled = hasSelection;
        UpdateStatusText();
    }

    private void UpdateStatusText()
    {
        if (recording)
        {
            statusLabel.ForeColor = AccentCyan;
            statusLabel.Text = "正在监听实体键盘：按单键或同时按组合键即可录入；也可以直接点击下方虚拟键鼠。";
            return;
        }
        statusLabel.ForeColor = TextMuted;
        if (selectedAction != BindingAction.Keyboard)
            statusLabel.Text = $"已选择：{ActionDisplayName(selectedAction)}（点击「确定」应用）";
        else if (keys.Count > 0)
            statusLabel.Text = $"已选择：{string.Join(" + ", keys.Select(KeyName))}（可继续点选其他键组成组合键）";
        else
            statusLabel.Text = "提示：左键点击虚拟键盘可多选组合键，右侧可直接点选鼠标按键与滚轮。";
    }

    private static Button CreateChip(string label, Action onRemove, Color? accent = null)
    {
        var border = accent ?? AccentCyan;
        var chip = new Button
        {
            Text = $"{label}  ×", AutoSize = true, FlatStyle = FlatStyle.Flat,
            Cursor = Cursors.Hand, BackColor = AccentCyanSoft, ForeColor = Color.White,
            Font = new Font("Microsoft YaHei UI", 8.8f, FontStyle.Bold),
            Padding = new Padding(8, 3, 8, 3), Margin = new Padding(2, 1, 2, 1)
        };
        chip.FlatAppearance.BorderColor = border;
        chip.FlatAppearance.BorderSize = 1;
        chip.Click += (_, _) => onRemove();
        return chip;
    }

    internal void ClickVirtualKeyForTest(ushort vk) => OnVirtualKeyClicked(vk);
    internal void SelectActionForTest(BindingAction action) => OnNonKeyboardActionPicked(action);

    public static PickedBinding? ReadBinding(Form owner, Buttons targetButton, string buttonTitle, Binding? initial = null)
    {
        using var dialog = new ShortcutCapture(targetButton, buttonTitle, initial);
        Application.AddMessageFilter(dialog);
        try
        {
            if (dialog.ShowDialog(owner) != DialogResult.OK)
                return null;
            if (dialog.selectedAction != BindingAction.Keyboard)
                return new PickedBinding(dialog.selectedAction);
            if (dialog.keys.Count == 0)
                return null;
            var shortcut = dialog.keys.Count == 1
                ? new Shortcut(dialog.keys[0])
                : new Shortcut(0, Keys: [.. dialog.keys]);
            return new PickedBinding(BindingAction.Keyboard, shortcut);
        }
        finally
        {
            Application.RemoveMessageFilter(dialog);
        }
    }

    public bool PreFilterMessage(ref Message message)
    {
        if (!recording || message.Msg is not (0x100 or 0x101 or 0x104 or 0x105) ||
            FromChildHandle(message.HWnd) is not { } recipient || (recipient != this && !Contains(recipient)))
            return false;

        ushort rawKey = (ushort)message.WParam;
        int flags = (int)message.LParam;
        // Recover real key if Chinese IME translated it to VK_PROCESSKEY (0xE5).
        if (rawKey == 0xE5)
        {
            uint scan = (uint)((flags >> 16) & 0xFF);
            uint mapped = Native.MapVirtualKey(scan, 1);
            if (mapped is >= 0x08 and <= 0xFE)
                rawKey = (ushort)mapped;
            else
                return true;
        }
        ushort key = CapturedKey(rawKey, flags);
        if (!new Shortcut(key).IsValid)
            return true;

        if (message.Msg is 0x100 or 0x104)
        {
            if (!down.Add(key))
                return true;
            selectedAction = BindingAction.Keyboard;
            if (down.Count == 1)
                keys.Clear();
            if (!keys.Contains(key))
                keys.Add(key);
            RefreshState();
        }
        else if (down.Remove(key) && down.Count == 0)
        {
            SetRecording(false);
        }
        return true;
    }

    internal static ushort CapturedKey(ushort key, int messageFlags) => key switch
    {
        0x10 => (messageFlags & 0xFF0000) == 0x360000 ? (ushort)0xA1 : (ushort)0xA0,
        0x11 => (messageFlags & 0x01000000) != 0 ? (ushort)0xA3 : (ushort)0xA2,
        0x12 => (messageFlags & 0x01000000) != 0 ? (ushort)0xA5 : (ushort)0xA4,
        _ => key
    };

    internal static string Display(Shortcut shortcut) => string.Join(" + ", shortcut.OutputKeys().Select(KeyName));

    internal static string ActionDisplayName(BindingAction action) => action switch
    {
        BindingAction.LeftClick => "鼠标左键",
        BindingAction.RightClick => "鼠标右键",
        BindingAction.MiddleClick => "鼠标中键",
        BindingAction.WheelUp => "鼠标滚轮上",
        BindingAction.WheelDown => "鼠标滚轮下",
        BindingAction.MovePointer => "移动鼠标（恒速）",
        BindingAction.ScrollPage => "滚动页面（恒速）",
        BindingAction.PreviousPage => "上一页（防连翻）",
        BindingAction.NextPage => "下一页（防连翻）",
        _ => "未绑定"
    };

    internal static string KeyName(ushort key) => key switch
    {
        >= 0x30 and <= 0x39 => ((char)key).ToString(),
        >= 0x41 and <= 0x5A => ((char)key).ToString(),
        >= 0x60 and <= 0x69 => $"小键盘 {key - 0x60}",
        >= 0x70 and <= 0x87 => $"F{key - 0x6F}",
        0x08 => "Backspace",
        0x09 => "Tab",
        0x0D => "Enter",
        0x10 => "Shift",
        0x11 => "Ctrl",
        0x12 => "Alt",
        0x13 => "Pause",
        0x14 => "CapsLock",
        0x1B => "Esc",
        0x20 => "空格（Space）",
        0x21 => "PageUp",
        0x22 => "PageDown",
        0x23 => "End",
        0x24 => "Home",
        0x25 => "方向左键",
        0x26 => "方向上键",
        0x27 => "方向右键",
        0x28 => "方向下键",
        0x2C => "PrintScreen",
        0x2D => "Insert",
        0x2E => "Delete",
        0x5B => "左 Win",
        0x5C => "右 Win",
        0x5D => "菜单键",
        0x6A => "小键盘 *",
        0x6B => "小键盘 +",
        0x6D => "小键盘 -",
        0x6E => "小键盘 .",
        0x6F => "小键盘 /",
        0x90 => "NumLock",
        0x91 => "ScrollLock",
        0xA0 => "左 Shift",
        0xA1 => "右 Shift",
        0xA2 => "左 Ctrl",
        0xA3 => "右 Ctrl",
        0xA4 => "左 Alt",
        0xA5 => "右 Alt",
        0xA6 => "浏览器后退",
        0xA7 => "浏览器前进",
        0xA8 => "浏览器刷新",
        0xA9 => "浏览器停止",
        0xAA => "浏览器搜索",
        0xAC => "浏览器主页",
        0xAD => "静音",
        0xAE => "音量-",
        0xAF => "音量+",
        0xB0 => "下一曲",
        0xB1 => "上一曲",
        0xB2 => "媒体停止",
        0xB3 => "播放/暂停",
        0xBA => ";",
        0xBB => "=",
        0xBC => ",",
        0xBD => "-",
        0xBE => ".",
        0xBF => "/",
        0xC0 => "`",
        0xDB => "[",
        0xDC => "\\",
        0xDD => "]",
        0xDE => "'",
        _ => ((Keys)key).ToString()
    };

    private void TryEnableDarkTitleBar()
    {
        try
        {
            int useDark = 1;
            _ = DwmSetWindowAttribute(Handle, 20, ref useDark, sizeof(int));
        }
        catch { }
    }

    private static Button StyledButton(string text, Action onClick)
    {
        var btn = new Button
        {
            Text = text, AutoSize = true, FlatStyle = FlatStyle.Flat, Cursor = Cursors.Hand,
            BackColor = CardBg, ForeColor = TextPrimary, Padding = new Padding(8, 2, 8, 2),
            Margin = new Padding(4, 0, 0, 0)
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
            Padding = new Padding(10, 2, 10, 2), Margin = new Padding(4, 0, 0, 0)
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
            BackColor = InputBg, ForeColor = TextMuted, Font = new Font("Microsoft YaHei UI", 8.5f, FontStyle.Bold),
            Padding = new Padding(8, 2, 8, 2), Margin = new Padding(0, 0, 4, 0)
        };
        btn.FlatAppearance.BorderColor = BorderCol;
        btn.Click += (_, _) => onClick();
        return btn;
    }

    private static void StyleSegment(Button btn, bool active)
    {
        btn.BackColor = active ? AccentCyan : InputBg;
        btn.ForeColor = active ? Color.White : TextMuted;
        btn.FlatAppearance.BorderColor = active ? AccentCyan : BorderCol;
    }

    private sealed class VirtualKeyboardCanvas : Control
    {
        private sealed record KeyDef(ushort Vk, string Label, float X, float Y, float W = 1f, float H = 1f, string? Sub = null);

        private static readonly KeyDef[] MainLayout = BuildMainLayout();
        private static readonly KeyDef[] ExtraLayout = BuildExtraLayout();

        private readonly List<ushort> selected = [];
        private ushort? hovered;
        private int tabMode;
        private float unit = 32f, originX, originY;

        public event Action<ushort>? KeyClicked;

        [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
        public int TabIndexMode
        {
            get => tabMode;
            set
            {
                if (tabMode == value) return;
                tabMode = value;
                hovered = null;
                Invalidate();
            }
        }

        public VirtualKeyboardCanvas()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            BackColor = CardBg;
            AccessibleName = "可视化虚拟键盘";
        }

        public void SetSelectedKeys(IEnumerable<ushort> keys)
        {
            selected.Clear();
            selected.AddRange(keys);
            Invalidate();
        }

        private KeyDef[] ActiveLayout => tabMode == 0 ? MainLayout : ExtraLayout;
        private float VirtualCols => tabMode == 0 ? 18.4f : 14.5f;
        private float VirtualRows => tabMode == 0 ? 6.35f : 5.75f;

        private RectangleF KeyRect(KeyDef k)
        {
            const float gap = 0.08f;
            return new RectangleF(
                originX + (k.X + gap / 2f) * unit,
                originY + (k.Y + gap / 2f) * unit,
                (k.W - gap) * unit,
                (k.H - gap) * unit);
        }

        private ushort? HitTest(Point pt)
        {
            foreach (var k in ActiveLayout)
            {
                if (KeyRect(k).Contains(pt))
                    return k.Vk;
            }
            return null;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            var next = HitTest(e.Location);
            if (next != hovered)
            {
                hovered = next;
                Cursor = next.HasValue ? Cursors.Hand : Cursors.Default;
                Invalidate();
            }
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            if (hovered.HasValue)
            {
                hovered = null;
                Cursor = Cursors.Default;
                Invalidate();
            }
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button == MouseButtons.Left && HitTest(e.Location) is ushort vk)
                KeyClicked?.Invoke(vk);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.Clear(CardBg);

            float padX = 6f, padY = 8f;
            float availW = Math.Max(1f, Width - padX * 2);
            float availH = Math.Max(1f, Height - padY * 2);
            unit = Math.Min(availW / VirtualCols, availH / VirtualRows);
            originX = (Width - VirtualCols * unit) / 2f;
            originY = (Height - VirtualRows * unit) / 2f;

            using var labelFont = new Font("Microsoft YaHei UI", Math.Max(11f, unit * 0.35f), FontStyle.Bold, GraphicsUnit.Pixel);
            using var smallFont = new Font("Microsoft YaHei UI", Math.Max(10f, unit * 0.28f), FontStyle.Bold, GraphicsUnit.Pixel);
            using var compactFont = new Font("Microsoft YaHei UI", Math.Max(9f, unit * 0.23f), FontStyle.Bold, GraphicsUnit.Pixel);
            using var subFont = new Font("Segoe UI", Math.Max(9f, unit * 0.24f), FontStyle.Regular, GraphicsUnit.Pixel);
            using var badgeFont = new Font("Segoe UI", Math.Max(9f, unit * 0.23f), FontStyle.Bold, GraphicsUnit.Pixel);
            var sf = new StringFormat
            {
                Alignment = StringAlignment.Center,
                LineAlignment = StringAlignment.Center,
                FormatFlags = StringFormatFlags.NoWrap
            };

            foreach (var k in ActiveLayout)
            {
                var rect = KeyRect(k);
                int selIdx = selected.IndexOf(k.Vk);
                bool isSel = selIdx >= 0;
                bool isHover = hovered == k.Vk;

                Color fillCol = isSel ? AccentCyan : isHover ? Color.FromArgb(42, 56, 82) : Color.FromArgb(19, 25, 38);
                Color borderCol = isSel ? Color.FromArgb(125, 211, 252) : isHover ? AccentCyan : Color.FromArgb(54, 68, 96);
                Color textCol = isSel ? Color.White : isHover ? Color.White : Color.FromArgb(241, 245, 249);

                float radius = Math.Max(5f, unit * 0.14f);
                // Subtle keycap depth shadow
                var shadowRect = new RectangleF(rect.X, rect.Y + Math.Max(1.5f, unit * 0.045f), rect.Width, rect.Height);
                using (var shadowPath = RoundedRect(shadowRect, radius))
                using (var shadowBrush = new SolidBrush(Color.FromArgb(95, 6, 10, 18)))
                    g.FillPath(shadowBrush, shadowPath);

                using var path = RoundedRect(rect, radius);
                using var fill = new SolidBrush(fillCol);
                g.FillPath(fill, path);
                using var pen = new Pen(borderCol, isSel ? Math.Max(2f, unit * 0.045f) : Math.Max(1.2f, unit * 0.025f));
                g.DrawPath(pen, path);

                var font = k.Label.Length >= 4 && k.W <= 1.05f ? compactFont : k.Label.Length >= 4 ? smallFont : labelFont;
                if (k.Sub is not null && rect.Height >= 28)
                {
                    var topRect = new RectangleF(rect.X, rect.Y + rect.Height * 0.06f, rect.Width, rect.Height * 0.40f);
                    var botRect = new RectangleF(rect.X, rect.Y + rect.Height * 0.42f, rect.Width, rect.Height * 0.54f);
                    using var subBrush = new SolidBrush(isSel ? Color.FromArgb(224, 242, 254) : TextMuted);
                    using var mainBrush = new SolidBrush(textCol);
                    g.DrawString(k.Sub, subFont, subBrush, topRect, sf);
                    g.DrawString(k.Label, font, mainBrush, botRect, sf);
                }
                else
                {
                    using var mainBrush = new SolidBrush(textCol);
                    g.DrawString(k.Label, font, mainBrush, rect, sf);
                }

                if (isSel && selected.Count > 1)
                {
                    float d = Math.Max(13f, unit * 0.30f);
                    var badge = new RectangleF(rect.Right - d - 2f, rect.Top + 2f, d, d);
                    using var badgeBg = new SolidBrush(Color.FromArgb(15, 23, 42));
                    using var badgeFg = new SolidBrush(Color.FromArgb(125, 211, 252));
                    g.FillEllipse(badgeBg, badge);
                    g.DrawString((selIdx + 1).ToString(), badgeFont, badgeFg, badge, sf);
                }
            }
        }

        private static KeyDef[] BuildMainLayout()
        {
            var list = new List<KeyDef>();
            // Row 0: Function keys + System keys
            list.Add(new(0x1B, "Esc", 0f, 0f));
            for (int i = 0; i < 4; i++) list.Add(new((ushort)(0x70 + i), $"F{i + 1}", 2f + i, 0f));
            for (int i = 0; i < 4; i++) list.Add(new((ushort)(0x74 + i), $"F{i + 5}", 6.5f + i, 0f));
            for (int i = 0; i < 4; i++) list.Add(new((ushort)(0x78 + i), $"F{i + 9}", 11f + i, 0f));
            list.Add(new(0x2C, "PrtSc", 15.4f, 0f));
            list.Add(new(0x91, "ScrLk", 16.4f, 0f));
            list.Add(new(0x13, "Pause", 17.4f, 0f));

            // Row 1: Number row
            float y = 1.3f;
            list.Add(new(0xC0, "`", 0f, y, Sub: "~"));
            string[] shiftNums = ["!", "@", "#", "$", "%", "^", "&", "*", "(", ")"];
            for (int i = 1; i <= 9; i++) list.Add(new((ushort)(0x30 + i), i.ToString(), i, y, Sub: shiftNums[i - 1]));
            list.Add(new(0x30, "0", 10f, y, Sub: shiftNums[9]));
            list.Add(new(0xBD, "-", 11f, y, Sub: "_"));
            list.Add(new(0xBB, "=", 12f, y, Sub: "+"));
            list.Add(new(0x08, "退格", 13f, y, 2f));
            list.Add(new(0x2D, "Ins", 15.4f, y));
            list.Add(new(0x24, "Home", 16.4f, y));
            list.Add(new(0x21, "PgUp", 17.4f, y));

            // Row 2: QWERTY
            y = 2.3f;
            list.Add(new(0x09, "Tab", 0f, y, 1.5f));
            string r2 = "QWERTYUIOP";
            for (int i = 0; i < r2.Length; i++) list.Add(new((ushort)r2[i], r2[i].ToString(), 1.5f + i, y));
            list.Add(new(0xDB, "[", 11.5f, y, Sub: "{"));
            list.Add(new(0xDD, "]", 12.5f, y, Sub: "}"));
            list.Add(new(0xDC, "\\", 13.5f, y, 1.5f, Sub: "|"));
            list.Add(new(0x2E, "Del", 15.4f, y));
            list.Add(new(0x23, "End", 16.4f, y));
            list.Add(new(0x22, "PgDn", 17.4f, y));

            // Row 3: ASDF
            y = 3.3f;
            list.Add(new(0x14, "Caps", 0f, y, 1.75f));
            string r3 = "ASDFGHJKL";
            for (int i = 0; i < r3.Length; i++) list.Add(new((ushort)r3[i], r3[i].ToString(), 1.75f + i, y));
            list.Add(new(0xBA, ";", 10.75f, y, Sub: ":"));
            list.Add(new(0xDE, "'", 11.75f, y, Sub: "\""));
            list.Add(new(0x0D, "Enter", 12.75f, y, 2.25f));

            // Row 4: ZXCV + Up arrow
            y = 4.3f;
            list.Add(new(0xA0, "左 Shift", 0f, y, 2.25f));
            string r4 = "ZXCVBNM";
            for (int i = 0; i < r4.Length; i++) list.Add(new((ushort)r4[i], r4[i].ToString(), 2.25f + i, y));
            list.Add(new(0xBC, ",", 9.25f, y, Sub: "<"));
            list.Add(new(0xBE, ".", 10.25f, y, Sub: ">"));
            list.Add(new(0xBF, "/", 11.25f, y, Sub: "?"));
            list.Add(new(0xA1, "右 Shift", 12.25f, y, 2.75f));
            list.Add(new(0x26, "↑", 16.4f, y));

            // Row 5: Bottom modifiers + Arrows
            y = 5.3f;
            list.Add(new(0xA2, "左Ctrl", 0f, y, 1.25f));
            list.Add(new(0x5B, "左Win", 1.25f, y, 1.25f));
            list.Add(new(0xA4, "左Alt", 2.5f, y, 1.25f));
            list.Add(new(0x20, "空格 Space", 3.75f, y, 6.25f));
            list.Add(new(0xA5, "右Alt", 10f, y, 1.25f));
            list.Add(new(0x5C, "右Win", 11.25f, y, 1.25f));
            list.Add(new(0x5D, "Menu", 12.5f, y, 1.25f));
            list.Add(new(0xA3, "右Ctrl", 13.75f, y, 1.25f));
            list.Add(new(0x25, "←", 15.4f, y));
            list.Add(new(0x28, "↓", 16.4f, y));
            list.Add(new(0x27, "→", 17.4f, y));

            return [.. list];
        }

        private static KeyDef[] BuildExtraLayout()
        {
            var list = new List<KeyDef>
            {
                // Numpad (left, cols 0..4)
                new(0x90, "Num", 0f, 0.2f), new(0x6F, "/", 1f, 0.2f), new(0x6A, "*", 2f, 0.2f), new(0x6D, "-", 3f, 0.2f),
                new(0x67, "7", 0f, 1.2f), new(0x68, "8", 1f, 1.2f), new(0x69, "9", 2f, 1.2f), new(0x6B, "+", 3f, 1.2f, 1f, 2f),
                new(0x64, "4", 0f, 2.2f), new(0x65, "5", 1f, 2.2f), new(0x66, "6", 2f, 2.2f),
                new(0x61, "1", 0f, 3.2f), new(0x62, "2", 1f, 3.2f), new(0x63, "3", 2f, 3.2f), new(0x0D, "Enter", 3f, 3.2f, 1f, 2f),
                new(0x60, "0", 0f, 4.2f, 2f, 1f), new(0x6E, ".", 2f, 4.2f),

                // Media & Audio (cols 4.8..14.3)
                new(0xAD, "静音", 4.8f, 0.2f, 2.2f),
                new(0xAE, "音量 -", 7.1f, 0.2f, 2.2f),
                new(0xAF, "音量 +", 9.4f, 0.2f, 2.2f),
                new(0xB3, "播放/暂停", 11.7f, 0.2f, 2.6f),

                new(0xB1, "上一曲", 4.8f, 1.2f, 2.2f),
                new(0xB0, "下一曲", 7.1f, 1.2f, 2.2f),
                new(0xB2, "媒体停止", 9.4f, 1.2f, 2.2f),

                // Browser controls
                new(0xA6, "浏览器后退", 4.8f, 2.4f, 2.3f),
                new(0xA7, "浏览器前进", 7.2f, 2.4f, 2.3f),
                new(0xA8, "刷新页面", 9.6f, 2.4f, 2.3f),
                new(0xAC, "浏览器主页", 12.0f, 2.4f, 2.3f),

                // Extended Function Keys F13-F24
                new(0x7C, "F13", 4.8f, 3.6f, 1.5f), new(0x7D, "F14", 6.4f, 3.6f, 1.5f),
                new(0x7E, "F15", 8.0f, 3.6f, 1.5f), new(0x7F, "F16", 9.6f, 3.6f, 1.5f),
                new(0x80, "F17", 11.2f, 3.6f, 1.5f), new(0x81, "F18", 12.8f, 3.6f, 1.5f),
                new(0x82, "F19", 4.8f, 4.6f, 1.5f), new(0x83, "F20", 6.4f, 4.6f, 1.5f),
                new(0x84, "F21", 8.0f, 4.6f, 1.5f), new(0x85, "F22", 9.6f, 4.6f, 1.5f),
                new(0x86, "F23", 11.2f, 4.6f, 1.5f), new(0x87, "F24", 12.8f, 4.6f, 1.5f)
            };
            return [.. list];
        }
    }

    private sealed class VirtualMouseCanvas : Control
    {
        private const float VirtualW = 240f, VirtualH = 264f;
        private readonly (BindingAction Action, RectangleF Bounds, string Label)[] zones =
        [
            (BindingAction.WheelUp, new(88, 22, 64, 38), "滚轮 ▲"),
            (BindingAction.MiddleClick, new(88, 66, 64, 36), "中键"),
            (BindingAction.WheelDown, new(88, 108, 64, 38), "滚轮 ▼"),
            (BindingAction.LeftClick, new(16, 22, 66, 124), "左键"),
            (BindingAction.RightClick, new(158, 22, 66, 124), "右键")
        ];

        private BindingAction selectedAction = BindingAction.Keyboard;
        private BindingAction? hoveredAction;
        private float scale = 1f, offsetX, offsetY;

        public event Action<BindingAction>? ActionClicked;

        [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
        public BindingAction SelectedAction
        {
            get => selectedAction;
            set
            {
                if (selectedAction == value) return;
                selectedAction = value;
                Invalidate();
            }
        }

        public VirtualMouseCanvas()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            BackColor = CardBg;
            AccessibleName = "可视化鼠标示意图";
        }

        private PointF ToVirtual(Point pt) => new((pt.X - offsetX) / scale, (pt.Y - offsetY) / scale);

        private BindingAction? HitTest(Point pt)
        {
            var v = ToVirtual(pt);
            foreach (var (action, bounds, _) in zones)
            {
                if (bounds.Contains(v))
                    return action;
            }
            return null;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            var next = HitTest(e.Location);
            if (next != hoveredAction)
            {
                hoveredAction = next;
                Cursor = next.HasValue ? Cursors.Hand : Cursors.Default;
                Invalidate();
            }
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            if (hoveredAction.HasValue)
            {
                hoveredAction = null;
                Cursor = Cursors.Default;
                Invalidate();
            }
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button == MouseButtons.Left && HitTest(e.Location) is { } action)
                ActionClicked?.Invoke(action);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.Clear(CardBg);

            scale = Math.Min(Math.Max(1f, Width - 8f) / VirtualW, Math.Max(1f, Height - 8f) / VirtualH);
            offsetX = (Width - VirtualW * scale) / 2f;
            offsetY = (Height - VirtualH * scale) / 2f;

            var saved = g.Save();
            g.TranslateTransform(offsetX, offsetY);
            g.ScaleTransform(scale, scale);

            // Mouse ergonomic palm silhouette (pure vector)
            var bodyRect = new RectangleF(10, 12, 220, 240);
            using (var shadowPath = RoundedRect(new RectangleF(10, 17, 220, 240), 78))
            using (var shadowBrush = new SolidBrush(Color.FromArgb(80, 0, 0, 0)))
                g.FillPath(shadowBrush, shadowPath);

            using (var bodyPath = RoundedRect(bodyRect, 78))
            using (var bodyGrad = new LinearGradientBrush(bodyRect, Color.FromArgb(40, 50, 72), Color.FromArgb(20, 26, 39), 90f))
            using (var bodyPen = new Pen(Color.FromArgb(72, 88, 116), 2.2f))
            {
                g.FillPath(bodyGrad, bodyPath);
                g.DrawPath(bodyPen, bodyPath);
            }

            // Subtle ergonomic palm seam line
            using (var seamPen = new Pen(Color.FromArgb(52, 66, 92), 1.4f))
                g.DrawArc(seamPen, 34, 136, 172, 42, 15, 150);

            using (var palmFont = new Font("Microsoft YaHei UI", 13f, FontStyle.Regular, GraphicsUnit.Pixel))
            using (var palmBrush = new SolidBrush(TextMuted))
            {
                var sfPalm = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
                g.DrawString("鼠标矢量示意图", palmFont, palmBrush, new RectangleF(32, 178, 176, 44), sfPalm);
            }

            // Draw interactive mouse button & wheel zones
            using var font = new Font("Microsoft YaHei UI", 16f, FontStyle.Bold, GraphicsUnit.Pixel);
            using var wheelFont = new Font("Microsoft YaHei UI", 13.5f, FontStyle.Bold, GraphicsUnit.Pixel);
            var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };

            foreach (var (action, bounds, label) in zones)
            {
                bool isSel = selectedAction == action;
                bool isHover = hoveredAction == action;
                bool isWheel = action is BindingAction.WheelUp or BindingAction.MiddleClick or BindingAction.WheelDown;

                Color fill = isSel ? AccentCyan : isHover ? Color.FromArgb(44, 60, 88) : Color.FromArgb(19, 25, 38);
                Color border = isSel ? Color.FromArgb(125, 211, 252) : isHover ? AccentCyan : Color.FromArgb(58, 72, 102);
                Color fg = isSel ? Color.White : isHover ? Color.White : Color.FromArgb(241, 245, 249);

                using var path = RoundedRect(bounds, isWheel ? 9f : 24f);
                using var brush = new SolidBrush(fill);
                using var pen = new Pen(border, isSel ? 2.4f : 1.5f);
                g.FillPath(brush, path);
                g.DrawPath(pen, path);
                using var fgBrush = new SolidBrush(fg);
                g.DrawString(label, isWheel ? wheelFont : font, fgBrush, bounds, sf);
            }

            g.Restore(saved);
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
