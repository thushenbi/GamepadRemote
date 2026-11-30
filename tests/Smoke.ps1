$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes
Add-Type @"
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
public static class KindleSmoke {
    private delegate bool EnumCallback(IntPtr hwnd, IntPtr data);
    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumCallback callback, IntPtr data);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(IntPtr hwnd, StringBuilder title, int count);
    [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr hwnd, uint message, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")] private static extern bool PostThreadMessage(uint thread, uint message, IntPtr wParam, IntPtr lParam);
    [DllImport("shell32.dll")] private static extern int Shell_NotifyIconGetRect(ref IconIdentity identity, out Rect rect);
    [StructLayout(LayoutKind.Sequential)] private struct Rect { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] private struct IconIdentity {
        public int Size; public IntPtr Hwnd; public uint Id; public Guid Guid;
    }
    public static IntPtr[] Windows(int owner) {
        List<IntPtr> windows = new List<IntPtr>();
        EnumWindows((hwnd, _) => {
            uint pid;
            GetWindowThreadProcessId(hwnd, out pid);
            if (pid == owner) windows.Add(hwnd);
            return true;
        }, IntPtr.Zero);
        return windows.ToArray();
    }
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr hwnd, StringBuilder name, int count);
    public static string ClassName(IntPtr hwnd) {
        StringBuilder text = new StringBuilder(256);
        GetClassName(hwnd, text, text.Capacity);
        return text.ToString();
    }
    public static string Title(IntPtr hwnd) {
        StringBuilder text = new StringBuilder(256);
        GetWindowText(hwnd, text, text.Capacity);
        return text.ToString();
    }
    public static bool IsTrayIcon(IntPtr hwnd) {
        IconIdentity identity = new IconIdentity { Size = Marshal.SizeOf(typeof(IconIdentity)), Hwnd = hwnd, Id = 1 };
        Rect rect;
        return Shell_NotifyIconGetRect(ref identity, out rect) >= 0;
    }
    public static void QuitMessageLoop(IntPtr hwnd) {
        uint pid;
        uint thread = GetWindowThreadProcessId(hwnd, out pid);
        if (thread != 0) PostThreadMessage(thread, 0x0012, IntPtr.Zero, IntPtr.Zero);
    }
}
"@

function Wait-For([scriptblock]$Condition, [string]$Failure) {
    $deadline = [DateTime]::UtcNow.AddSeconds(8)
    do {
        $result = & $Condition
        if ($result) { return $result }
        Start-Sleep -Milliseconds 100
    } while ([DateTime]::UtcNow -lt $deadline)
    throw $Failure
}

$exe = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '..\dist\KindleController.exe')).Path
if (Get-Process -Name KindleController -ErrorAction SilentlyContinue) {
    throw '请先退出已运行的 KindleController。'
}
$start = New-Object Diagnostics.ProcessStartInfo($exe)
$start.UseShellExecute = $false
$start.CreateNoWindow = $true
$first = [Diagnostics.Process]::Start($start)
$tray = [IntPtr]::Zero
try {
    $tray = Wait-For {
        [KindleSmoke]::Windows($first.Id) | Where-Object { [KindleSmoke]::ClassName($_) -like 'WindowsForms10.Window.0.*' } | Select-Object -First 1
    } '发布程序未注册托盘图标。'
    if ([KindleSmoke]::IsTrayIcon($tray)) { '通过  发布 EXE 启动并注册系统托盘图标' }
    else { '已启动  当前 Shell 无法查询托盘图标位置' }

    $second = Start-Process -FilePath $exe -PassThru -WindowStyle Hidden
    if (!$second.WaitForExit(5000)) { throw '第二实例未退出。' }
    if ($second.ExitCode -ne 0 -or $first.HasExited) { throw '重复启动结果异常。' }
    '通过  第二实例正常退出，第一实例继续运行'

    # WinForms forwards WM_LBUTTONDBLCLK in its tray callback (WM_USER + 1024).
    if (![KindleSmoke]::PostMessage($tray, 0x800, [IntPtr]1, [IntPtr]0x203)) { throw '无法触发托盘双击。' }
    $form = Wait-For {
        [KindleSmoke]::Windows($first.Id) | Where-Object {
            [KindleSmoke]::IsWindowVisible($_) -and [KindleSmoke]::Title($_) -eq 'KindleController 设置'
        } | Select-Object -First 1
    } '未打开设置窗口。'
    function Find-Control([string]$name) {
        $root = [Windows.Automation.AutomationElement]::FromHandle($form)
        $condition = New-Object Windows.Automation.PropertyCondition(
            [Windows.Automation.AutomationElement]::NameProperty, $name)
        $root.FindFirst([Windows.Automation.TreeScope]::Descendants, $condition)
    }
    function Invoke-Control($control) {
        $control.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()
    }
    $pause = Find-Control '暂停映射'
    $enable = Find-Control '启用映射'
    if ($null -eq $pause -or $null -eq $enable) { throw '未找到映射设置按钮。' }
    foreach ($name in '试左侧', '试右侧') {
        if ($null -eq (Find-Control $name)) { throw "未找到设置控件：$name" }
    }
    '通过  发布版显示左右试震按钮'
    if ($pause.Current.IsEnabled) {
        Invoke-Control $pause
        $null = Wait-For { (Find-Control '启用映射').Current.IsEnabled } '暂停映射后仍无法启用。'
        Invoke-Control (Find-Control '启用映射')
    } else {
        Invoke-Control $enable
        $null = Wait-For { (Find-Control '暂停映射').Current.IsEnabled } '恢复映射后仍无法暂停。'
        Invoke-Control (Find-Control '暂停映射')
    }
    '通过  设置页暂停与恢复'

    [void][KindleSmoke]::PostMessage($form, 0x0010, [IntPtr]::Zero, [IntPtr]::Zero)
    $null = Wait-For { ![KindleSmoke]::IsWindowVisible($form) } '关闭窗口后未隐藏。'
    if ($first.HasExited) { throw '关闭设置窗口意外退出程序。' }
    '通过  关闭设置窗口后程序仍在托盘运行'

    [void][KindleSmoke]::PostMessage($tray, 0x800, [IntPtr]1, [IntPtr]0x203)
    $null = Wait-For { [KindleSmoke]::IsWindowVisible($form) } '无法重新打开设置。'
    $exit = Find-Control '退出程序'
    if ($null -eq $exit) { throw '未找到退出按钮。' }
    Invoke-Control $exit
    if (!$first.WaitForExit(5000) -or $first.ExitCode -ne 0) { throw '程序未正常退出。' }
    '通过  从设置页退出后进程正常结束'
}
catch {
    [KindleSmoke]::Windows($first.Id) | ForEach-Object {
        Write-Host "$($_) $([KindleSmoke]::Title($_)) $([KindleSmoke]::ClassName($_)) 可见=$([KindleSmoke]::IsWindowVisible($_))"
    }
    throw
}
finally {
    if (!$first.HasExited) {
        if ($tray -ne [IntPtr]::Zero) { [KindleSmoke]::QuitMessageLoop($tray) }
        if (!$first.WaitForExit(2000)) { Stop-Process -Id $first.Id }
    }
}
