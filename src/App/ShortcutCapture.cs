using KindleController.Core;
using Shortcut = KindleController.Core.Shortcut;

namespace KindleController;

internal sealed class ShortcutCapture : Form, IMessageFilter
{
    private enum CaptureMode { Off, Replace, Append }

    private sealed record KeyOption(ushort Code, string Label)
    {
        public override string ToString() => Label;
    }

    private readonly List<ushort> keys = [];
    private readonly HashSet<ushort> down = [];
    private readonly ListBox keyList = new() { Width = 370, Height = 90, AccessibleName = "已配置的按键" };
    private readonly Label status = new() { AutoSize = true, MaximumSize = new Size(430, 0) };
    private readonly Button ok = new() { Text = "确定", AutoSize = true, DialogResult = DialogResult.OK };
    private CaptureMode mode;

    private ShortcutCapture(Shortcut? initial)
    {
        Text = "编辑键盘按键";
        Icon = AppIcon.Default;
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        AutoScaleMode = AutoScaleMode.Dpi;
        MinimizeBox = false;
        MaximizeBox = false;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;

        if (initial is { } shortcut)
            keys.AddRange(shortcut.OutputKeys());

        var choices = new ComboBox
        {
            Width = 168, DropDownStyle = ComboBoxStyle.DropDown,
            AutoCompleteMode = AutoCompleteMode.SuggestAppend, AutoCompleteSource = AutoCompleteSource.ListItems,
            AccessibleName = "选择键盘按键"
        };
        var options = Enum.GetValues<Keys>().Select(key => (int)key)
            .Where(key => key is >= 0x08 and <= 0xFE and not (0x10 or 0x11 or 0x12))
            .Distinct().Select(key => new KeyOption((ushort)key, KeyName((ushort)key)))
            .OrderBy(option => option.Label).ToArray();
        choices.Items.AddRange(options);
        choices.Enter += (_, _) => StopCapture();

        var add = new Button { Text = "＋ 添加", AutoSize = true };
        var replace = new Button { Text = "替换所选", AutoSize = true };
        var remove = new Button { Text = "移除所选", AutoSize = true };
        void ChooseKey(bool replacing)
        {
            StopCapture();
            var option = options.FirstOrDefault(item =>
                string.Equals(item.Label, choices.Text, StringComparison.CurrentCultureIgnoreCase));
            int index = keyList.SelectedIndex;
            if (option is null || (replacing && index < 0))
            {
                status.Text = "请从列表选择一个键。";
                return;
            }
            if (keys.Contains(option.Code) && (!replacing || keys[index] != option.Code))
            {
                status.Text = "这个键已在组合中。";
                return;
            }
            if (replacing)
                keys[index] = option.Code;
            else
                keys.Add(option.Code);
            RefreshKeys(replacing ? index : keys.Count - 1);
        }
        add.Click += (_, _) => ChooseKey(false);
        replace.Click += (_, _) => ChooseKey(true);
        remove.Click += (_, _) =>
        {
            StopCapture();
            int index = keyList.SelectedIndex;
            if (index >= 0)
            {
                keys.RemoveAt(index);
                RefreshKeys(Math.Min(index, keys.Count - 1));
            }
        };
        keyList.SelectedIndexChanged += (_, _) =>
            replace.Enabled = remove.Enabled = keyList.SelectedIndex >= 0;

        var record = new Button { Text = "直接录入…", AutoSize = true };
        var append = new Button { Text = "＋ 按键录入…", AutoSize = true };
        record.Click += (_, _) => StartCapture(CaptureMode.Replace);
        append.Click += (_, _) => StartCapture(CaptureMode.Append);
        var cancel = new Button { Text = "取消", AutoSize = true, DialogResult = DialogResult.Cancel };
        var content = new FlowLayoutPanel
        {
            FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoSize = true,
            Padding = new Padding(14), Dock = DockStyle.Fill
        };
        content.Controls.AddRange([Row(record, append), status, keyList, Row(choices, add, replace, remove), Row(ok, cancel)]);
        Controls.Add(content);
        CancelButton = cancel;
        RefreshKeys();
        replace.Enabled = remove.Enabled = keyList.SelectedIndex >= 0;
        Shown += (_, _) =>
        {
            if (initial is null)
                StartCapture(CaptureMode.Replace);
        };
        Deactivate += (_, _) => StopCapture();
    }

    private static FlowLayoutPanel Row(params Control[] controls)
    {
        var row = new FlowLayoutPanel { AutoSize = true, WrapContents = false };
        row.Controls.AddRange(controls);
        return row;
    }

    public static Shortcut? Read(Form owner, Shortcut? initial = null)
    {
        using var dialog = new ShortcutCapture(initial);
        Application.AddMessageFilter(dialog);
        try
        {
            if (dialog.ShowDialog(owner) != DialogResult.OK || dialog.keys.Count == 0)
                return null;
            return dialog.keys.Count == 1
                ? new Shortcut(dialog.keys[0])
                : new Shortcut(0, Keys: [.. dialog.keys]);
        }
        finally
        {
            Application.RemoveMessageFilter(dialog);
        }
    }

    private void StartCapture(CaptureMode captureMode)
    {
        down.Clear();
        mode = captureMode;
        status.Text = mode == CaptureMode.Append ? "按下并松开要添加的键。" : "按下一个键，或同时按下组合键。";
    }

    private void StopCapture()
    {
        mode = CaptureMode.Off;
        down.Clear();
        ShowPreview();
    }

    private void RefreshKeys(int selected = -1)
    {
        keyList.Items.Clear();
        keyList.Items.AddRange(keys.Select(KeyName).ToArray());
        keyList.SelectedIndex = selected;
        ok.Enabled = keys.Count != 0;
        ShowPreview();
    }

    private void ShowPreview() => status.Text = keys.Count == 0
        ? "请录入或从列表选择按键。"
        : string.Join(" + ", keys.Select(KeyName));

    public bool PreFilterMessage(ref Message message)
    {
        if (mode == CaptureMode.Off || message.Msg is not (0x100 or 0x101 or 0x104 or 0x105) ||
            FromChildHandle(message.HWnd) is not { } recipient || (recipient != this && !Contains(recipient)))
            return false;

        ushort key = CapturedKey((ushort)message.WParam, (int)message.LParam);
        if (!new Shortcut(key).IsValid)
            return true;

        if (message.Msg is 0x100 or 0x104)
        {
            if (!down.Add(key))
                return true;
            if (mode == CaptureMode.Append && down.Count == 1)
            {
                if (!keys.Contains(key))
                    keys.Add(key);
                RefreshKeys(keys.IndexOf(key));
            }
            else if (mode == CaptureMode.Replace)
            {
                if (down.Count == 1)
                    keys.Clear();
                if (!keys.Contains(key))
                    keys.Add(key);
                RefreshKeys(keys.IndexOf(key));
            }
        }
        else if (down.Remove(key) && down.Count == 0)
        {
            StopCapture();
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

    private static string KeyName(ushort key) => key switch
    {
        >= 0x30 and <= 0x39 => ((char)key).ToString(),
        >= 0x60 and <= 0x69 => $"小键盘 {key - 0x60}",
        0x25 => "方向左键", 0x26 => "方向上键", 0x27 => "方向右键", 0x28 => "方向下键",
        0x10 => "Shift", 0x11 => "Ctrl", 0x12 => "Alt",
        0xA0 => "左 Shift", 0xA1 => "右 Shift",
        0xA2 => "左 Ctrl", 0xA3 => "右 Ctrl",
        0xA4 => "左 Alt", 0xA5 => "右 Alt",
        0x5B => "左 Win", 0x5C => "右 Win",
        0x0D => "Enter", 0x1B => "Esc", 0x20 => "空格（Space）",
        _ => ((Keys)key).ToString()
    };
}
