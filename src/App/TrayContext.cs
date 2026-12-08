using System.Diagnostics;
using System.Text.Json;
using KindleController.Core;
using Microsoft.Win32;

namespace KindleController;

internal sealed class TrayContext : ApplicationContext
{
    private readonly string configPath;
    private readonly PreferencesFile file;
    private readonly LocalLog log;
    private readonly WindowDetector windows;
    private readonly WindowsIo io;
    private readonly Polling polling;
    private readonly ContextMenuStrip menu = new();
    private readonly NotifyIcon icon;
    private readonly System.Windows.Forms.Timer refresh = new() { Interval = 100 };
    private readonly ToolStripMenuItem enable, pause;
    private readonly ToolStripMenuItem presets = new("切换预设");
    private readonly List<(Guid Id, ToolStripMenuItem Item)> presetItems = [];
    private Preferences settings;
    private SettingsForm? form;
    private bool savedEnabled, corruptConfig, conflictChecked, conflictPresent, exiting, disposed;
    private long nextStatusCheck;
    private string? notice;

    public TrayContext(string directory, LocalLog log)
    {
        this.log = log;
        configPath = Path.Combine(directory, "settings.json");
        file = new(configPath);
        try
        {
            settings = file.Load();
        }
        catch (JsonException ex)
        {
            log.Error("设置文件损坏，已加载默认值", ex);
            settings = new();
            corruptConfig = true;
            notice = "设置文件损坏，当前使用默认值。保存时会备份原文件。";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            log.Error("无法读取设置，已加载默认值", ex);
            settings = new();
            notice = "无法读取设置文件，当前使用默认值。";
        }

        savedEnabled = settings.Enabled;
        windows = new(log);
        io = new(windows, log);
        polling = new(io, log, settings);
        menu.Items.Add("打开设置", null, (_, _) => OpenSettings());
        RefreshPresetMenu();
        menu.Items.Add(presets);
        enable = new("启用映射", null, (_, _) => SetEnabled(true));
        pause = new("暂停映射", null, (_, _) => SetEnabled(false));
        menu.Items.AddRange([enable, pause, new ToolStripSeparator(),
            new ToolStripMenuItem("退出程序", null, (_, _) => ExitThread())]);

        icon = new NotifyIcon
        {
            Icon = AppIcon.Default,
            Text = "KindleController",
            ContextMenuStrip = menu,
            Visible = true
        };
        icon.DoubleClick += (_, _) => OpenSettings();
        SystemEvents.PowerModeChanged += PowerChanged;
        SystemEvents.SessionEnding += SessionEnding;
        refresh.Tick += (_, _) => UpdateStatus();
        polling.Start();
        refresh.Start();
        if (notice is not null)
            Warn(notice);
        UpdateStatus();
    }

    private void PowerChanged(object sender, PowerModeChangedEventArgs e)
    {
        if (e.Mode == PowerModes.Suspend)
            polling.SetSuspended(true);
        else if (e.Mode == PowerModes.Resume)
            polling.SetSuspended(false);
    }

    private void SessionEnding(object sender, SessionEndingEventArgs e) => polling.SetSuspended(true);

    private void OpenSettings()
    {
        if (form is null || form.IsDisposed)
            form = new SettingsForm(settings, Save, SelectPreset, SetEnabled, polling.SetEditingBindings,
                polling.SetPreviewAvailable, polling.Preview, ExitThread);
        UpdateStatus();
        form.Show();
        form.Activate();
    }

    private void SetEnabled(bool value)
    {
        settings = settings with { Enabled = value };
        polling.Apply(settings);
        UpdateStatus();
    }

    private void RefreshPresetMenu()
    {
        foreach (var (_, item) in presetItems)
            item.Dispose();
        presetItems.Clear();
        foreach (var preset in settings.Presets)
        {
            var item = new ToolStripMenuItem(preset.Name.Replace("&", "&&"), null, (_, _) => SelectPreset(preset.Id));
            presetItems.Add((preset.Id, item));
            presets.DropDownItems.Add(item);
        }
        presets.Enabled = presetItems.Count > 0;
    }

    private void SelectPreset(Guid id)
    {
        if (id != settings.ActivePreset)
            SaveSettings(settings with { ActivePreset = id }, savedEnabled);
    }

    private bool Save(Preferences values) =>
        SaveSettings(values with
        {
            Enabled = settings.Enabled,
            ActivePreset = values.Presets.Any(preset => preset.Id == settings.ActivePreset)
                ? settings.ActivePreset : null
        }, settings.Enabled);

    private bool SaveSettings(Preferences updated, bool persistEnabled)
    {
        try
        {
            if (corruptConfig && File.Exists(configPath))
            {
                File.Copy(configPath, $"{configPath}.invalid-{DateTime.UtcNow:yyyyMMdd-HHmmss-fffffff}");
                corruptConfig = false;
            }
            file.Save(updated with { Enabled = persistEnabled });
            savedEnabled = persistEnabled;
            bool presetsChanged = settings.Presets != updated.Presets;
            settings = updated;
            polling.Apply(updated);
            if (presetsChanged)
                RefreshPresetMenu();
            notice = null;
            nextStatusCheck = 0;
            UpdateStatus();
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            log.Error("无法保存设置", ex);
            MessageBox.Show(form, "无法保存设置。请检查用户配置目录的访问权限。",
                "KindleController", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return false;
        }
    }

    private void UpdateStatus()
    {
        if (exiting)
            return;
        var snapshot = polling.Latest;
        if (snapshot.Status.Exit)
        {
            ExitThread();
            return;
        }

        long now = Environment.TickCount64;
        if (now >= nextStatusCheck)
        {
            nextStatusCheck = now + 2000;
            bool running = IsRunning("reWASD") || IsRunning("reWASDUI") ||
                IsRunning("reWASDTray") || IsRunning("reWASDService") || IsRunning("antimicrox") || IsRunning("antimicrox-portable");
            if (running && (!conflictChecked || !conflictPresent))
                Warn("检测到 reWASD 或 AntiMicroX 已启动。若它也在映射手柄，可能重复翻页或影响震动。");
            conflictChecked = true;
            conflictPresent = running;
        }

        var status = snapshot.Status;
        var active = settings.CurrentPreset;
        bool canMap = settings.Enabled && active is not null && !snapshot.Failed;
        enable.Enabled = active is not null && !settings.Enabled && !snapshot.Failed;
        pause.Enabled = canMap;
        foreach (var (id, item) in presetItems)
            item.Checked = id == settings.ActivePreset;
        string presetName = active?.Name ?? "未选择预设";
        string state = snapshot.Failed ? "映射异常" : status.Counting ? "正在计时，继续按住以退出" :
            active is null ? "等待选择预设" : canMap ? "全局映射已启用" : "映射已暂停";
        string tip = $"KindleController · {presetName} · {state}";
        if (tip.Length > 63)
            tip = $"KindleController · {state}";
        if (icon.Text != tip)
        {
            icon.Text = tip;
            icon.Icon = status.Counting ? SystemIcons.Information :
                canMap ? AppIcon.Default : SystemIcons.Warning;
        }

        bool needsTriggers = settings.CurrentPreset?.NeedsTriggerController(settings.GlobalVibrationMotors)
            ?? VibrationResolver.UsesTriggerMotors(settings.GlobalVibrationMotors);
        bool settingsOpen = form is { Visible: true };
        int targetInterval = settingsOpen ? 40 : 100;
        if (refresh.Interval != targetInterval)
            refresh.Interval = targetInterval;
        form?.ShowStatus(
            needsTriggers && status.TriggerConnected ? "已连接（支持扳机马达）" :
                needsTriggers && status.Slot.HasValue ? "已连接（仅握把马达可用）" :
                status.Slot.HasValue ? $"已连接（编号 {status.Slot}）" : "未连接",
            settings.ActivePreset,
            presetName,
            snapshot.Failed ? "异常停止，请重启程序" : status.Counting ? "正在计时，继续按住以退出" :
                active is null ? "等待选择预设" : canMap ? "已启用" : "已暂停",
            enable.Enabled, pause.Enabled, snapshot.Failed ? "手柄处理异常，请查看本地日志。" :
                notice ?? (conflictPresent ? "检测到其他手柄映射软件已启动，可能发生冲突。" : ""), snapshot);
    }

    private static bool IsRunning(string name)
    {
        var processes = Process.GetProcessesByName(name);
        foreach (var process in processes)
            process.Dispose();
        return processes.Length > 0;
    }

    private void Warn(string message)
    {
        icon.BalloonTipTitle = "KindleController";
        icon.BalloonTipText = message;
        icon.BalloonTipIcon = ToolTipIcon.Warning;
        icon.ShowBalloonTip(4000);
    }

    protected override void ExitThreadCore()
    {
        exiting = true;
        refresh.Stop();
        base.ExitThreadCore();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing && !disposed)
        {
            disposed = true;
            refresh.Dispose();
            SystemEvents.PowerModeChanged -= PowerChanged;
            SystemEvents.SessionEnding -= SessionEnding;
            polling.Dispose();
            io.Dispose();
            windows.Dispose();
            icon.Visible = false;
            icon.Dispose();
            menu.Dispose();
            form?.Dispose();
        }
        base.Dispose(disposing);
    }
}
