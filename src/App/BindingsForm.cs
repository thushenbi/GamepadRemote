using System.Collections.Immutable;
using KindleController.Core;
using Binding = KindleController.Core.Binding;
using Shortcut = KindleController.Core.Shortcut;

namespace KindleController;

internal sealed class BindingsForm : Form
{
    private static readonly (Buttons Button, string Label)[] Rows =
    [
        (Buttons.LT, "LT（左扳机）"), (Buttons.RT, "RT（右扳机）"),
        (Buttons.A, "A"), (Buttons.B, "B"), (Buttons.X, "X"), (Buttons.Y, "Y"),
        (Buttons.Up, "十字键上"), (Buttons.Down, "十字键下"),
        (Buttons.Left, "十字键左"), (Buttons.Right, "十字键右"),
        (Buttons.LB, "LB（左肩键）"), (Buttons.RB, "RB（右肩键）"),
        (Buttons.Menu, "Menu（菜单键）"), (Buttons.View, "View（返回键）"),
        (Buttons.L3, "L3（左摇杆按下）"), (Buttons.R3, "R3（右摇杆按下）")
    ];

    public ImmutableDictionary<Buttons, Binding> Bindings { get; private set; }
    public LeftStickMode LeftStick => (LeftStickMode)leftStick.SelectedIndex;

    private readonly ComboBox leftStick;

    public BindingsForm(MappingPreset preset)
    {
        Bindings = preset.Bindings;
        var defaults = MappingPreset.Defaults.FirstOrDefault(value => value.Id == preset.Id)?.Bindings;
        Text = $"{preset.Name} · 编辑按键";
        Icon = AppIcon.Default;
        StartPosition = FormStartPosition.CenterParent;
        AutoScaleMode = AutoScaleMode.Dpi;
        MinimizeBox = false;
        MinimumSize = new Size(520, 370);
        ClientSize = new Size(540, 440);

        leftStick = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList, Width = 220, AccessibleName = "左摇杆方向"
        };
        leftStick.Items.AddRange(["未绑定", "移动鼠标", "键盘方向键（↑ ↓ ← →）"]);
        leftStick.SelectedIndex = (int)preset.EffectiveLeftStick;
        var stickRow = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(4) };
        stickRow.Controls.AddRange([new Label { Text = "左摇杆方向", AutoSize = true, Anchor = AnchorStyles.Left }, leftStick]);

        var list = new ListView
        {
            Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, MultiSelect = false,
            HideSelection = false, AccessibleName = "手柄按键映射"
        };
        list.Columns.Add("手柄按键", 170);
        list.Columns.Add("映射", 235);
        foreach (var (button, label) in Rows)
            list.Items.Add(new ListViewItem([label, Display(button)]) { Tag = button });

        void SetBinding(ListViewItem item, Binding? binding)
        {
            var button = (Buttons)item.Tag!;
            Bindings = binding is Binding value ? Bindings.SetItem(button, value) : Bindings.Remove(button);
            item.SubItems[1].Text = Display(button);
        }
        string Display(Buttons button) => Bindings.TryGetValue(button, out var binding)
            ? binding.Action switch
            {
                BindingAction.PreviousPage => "上一页（方向左键）",
                BindingAction.NextPage => "下一页（方向右键）",
                BindingAction.LeftClick => "鼠标左键单击",
                BindingAction.Keyboard => ShortcutCapture.Display(binding.Shortcut),
                _ => throw new ArgumentOutOfRangeException(nameof(binding))
            }
            : "未绑定";

        void Record()
        {
            if (list.SelectedItems.Count == 1 && ShortcutCapture.Read(this) is { } shortcut)
                SetBinding(list.SelectedItems[0], new(BindingAction.Keyboard, shortcut));
        }
        var record = new Button { Text = "录入按键…", AutoSize = true };
        var clear = new Button { Text = "清空绑定", AutoSize = true };
        var reset = new Button { Text = "恢复默认绑定", AutoSize = true, Visible = defaults is not null };
        var ok = new Button { Text = "确定", AutoSize = true, DialogResult = DialogResult.OK };
        var cancel = new Button { Text = "取消", AutoSize = true, DialogResult = DialogResult.Cancel };
        var actions = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, Padding = new Padding(4) };
        actions.Controls.AddRange([record, clear, reset, ok, cancel]);
        var note = new Label
        {
            Text = "LB、RB、Menu 单独绑定时在松开后触发，三键同按优先退出。",
            Dock = DockStyle.Bottom, AutoSize = true, Padding = new Padding(8, 6, 8, 6)
        };
        Controls.Add(list);
        Controls.Add(stickRow);
        Controls.Add(note);
        Controls.Add(actions);
        CancelButton = cancel;

        void UpdateButtons() => record.Enabled = clear.Enabled = reset.Enabled = list.SelectedItems.Count == 1;
        UpdateButtons();
        list.SelectedIndexChanged += (_, _) => UpdateButtons();
        list.DoubleClick += (_, _) => Record();
        record.Click += (_, _) => Record();
        clear.Click += (_, _) => SetBinding(list.SelectedItems[0], null);
        reset.Click += (_, _) =>
        {
            var item = list.SelectedItems[0];
            SetBinding(item, defaults!.TryGetValue((Buttons)item.Tag!, out var binding) ? binding : null);
        };
    }
}

internal sealed class ShortcutCapture : Form, IMessageFilter
{
    private readonly Label captured = new() { Text = "等待按键", AutoSize = true };
    private readonly Button ok = new() { Text = "确定", AutoSize = true, DialogResult = DialogResult.OK };
    private Shortcut? shortcut;
    private ushort pendingModifier;

    private ShortcutCapture()
    {
        Text = "录入键盘按键";
        Icon = AppIcon.Default;
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        AutoScaleMode = AutoScaleMode.Dpi;
        MinimizeBox = MaximizeBox = false;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        var content = new FlowLayoutPanel
        {
            FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoSize = true,
            Padding = new Padding(14), Dock = DockStyle.Fill
        };
        var cancel = new Button { Text = "取消", AutoSize = true, DialogResult = DialogResult.Cancel };
        var buttons = new FlowLayoutPanel { AutoSize = true };
        ok.Enabled = false;
        buttons.Controls.AddRange([ok, cancel]);
        content.Controls.AddRange([new Label { Text = "按下要绑定的键或组合键（例如 Ctrl+Z）。", AutoSize = true },
            captured, buttons]);
        Controls.Add(content);
    }

    public static Shortcut? Read(Form owner)
    {
        using var dialog = new ShortcutCapture();
        Application.AddMessageFilter(dialog);
        try
        {
            return dialog.ShowDialog(owner) == DialogResult.OK ? dialog.shortcut : null;
        }
        finally
        {
            Application.RemoveMessageFilter(dialog);
        }
    }

    public bool PreFilterMessage(ref Message message)
    {
        if (message.Msg is not (0x100 or 0x101 or 0x104 or 0x105) ||
            FromChildHandle(message.HWnd) is not { } recipient || (recipient != this && !Contains(recipient)))
            return false;

        ushort key = (ushort)message.WParam;
        bool down = message.Msg is 0x100 or 0x104;
        var current = Modifiers.None;
        if ((ModifierKeys & Keys.Control) != 0)
            current |= Modifiers.Control;
        if ((ModifierKeys & Keys.Alt) != 0)
            current |= Modifiers.Alt;
        if ((ModifierKeys & Keys.Shift) != 0)
            current |= Modifiers.Shift;
        var modifier = key switch
        {
            0x10 or 0xA0 or 0xA1 => Modifiers.Shift,
            0x11 or 0xA2 or 0xA3 => Modifiers.Control,
            0x12 or 0xA4 or 0xA5 => Modifiers.Alt,
            _ => Modifiers.None
        };

        if (down)
        {
            if (modifier == Modifiers.None)
                SetShortcut(new Shortcut(key, current));
            pendingModifier = modifier != Modifiers.None && current == modifier ? key : (ushort)0;
        }
        else if (key == pendingModifier)
        {
            pendingModifier = 0;
            SetShortcut(new Shortcut(key));
        }
        return true;
    }

    private void SetShortcut(Shortcut value)
    {
        shortcut = value.IsValid ? value : null;
        captured.Text = value.IsValid ? Display(value) : "该按键无法绑定";
        ok.Enabled = value.IsValid;
    }

    internal static string Display(Shortcut shortcut)
    {
        string key = shortcut.Key switch
        {
            >= 0x30 and <= 0x39 => ((char)shortcut.Key).ToString(),
            >= 0x60 and <= 0x69 => $"小键盘 {shortcut.Key - 0x60}",
            0x25 => "方向左键", 0x26 => "方向上键", 0x27 => "方向右键", 0x28 => "方向下键",
            0x10 => "Shift", 0x11 => "Ctrl", 0x12 => "Alt",
            _ => ((Keys)shortcut.Key).ToString()
        };
        return ((shortcut.Modifiers & Modifiers.Control) != 0 ? "Ctrl+" : "") +
            ((shortcut.Modifiers & Modifiers.Alt) != 0 ? "Alt+" : "") +
            ((shortcut.Modifiers & Modifiers.Shift) != 0 ? "Shift+" : "") + key;
    }
}
