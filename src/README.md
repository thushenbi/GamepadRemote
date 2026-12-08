# 程序源码

[`App/`](App/) 是 Windows 桌面程序，负责托盘、设置窗口和 Windows 输入接口。[`Core/`](Core/) 处理手柄输入、映射规则、震动和配置。

## Windows 桌面程序

| 文件 | 用途 |
| --- | --- |
| [`KindleController.csproj`](App/KindleController.csproj) | 定义 Windows 程序、GameInput 依赖和内嵌资源，生成 `GamepadRemote.exe`。 |
| [`Program.cs`](App/Program.cs) | 启动程序，检查单实例并设置配置目录。 |
| [`TrayContext.cs`](App/TrayContext.cs) | 管理托盘菜单、预设切换和应用状态。 |
| [`SettingsForm.cs`](App/SettingsForm.cs) | 提供映射、震动和预设编辑界面。 |
| [`ControllerCanvasControl.cs`](App/ControllerCanvasControl.cs) | 绘制手柄示意图并处理按键、摇杆和马达的选择。 |
| [`ShortcutCapture.cs`](App/ShortcutCapture.cs) | 录入键盘组合键和鼠标动作。 |
| [`Polling.cs`](App/Polling.cs) | 在后台运行手柄处理循环，向界面提供状态。 |
| [`WindowsIo.cs`](App/WindowsIo.cs) | 通过 Windows 接口读取手柄、发送键鼠输入和控制震动。 |
| [`GameInputGamepads.cs`](App/GameInputGamepads.cs) | 接入 GameInput，识别手柄和扳机马达。 |
| [`WindowDetector.cs`](App/WindowDetector.cs) | 跟踪当前前台窗口。 |
| [`Native.cs`](App/Native.cs) | 声明 Windows 原生接口及数据结构。 |
| [`LocalLog.cs`](App/LocalLog.cs) | 写入和轮换本地运行日志。 |
| [`AppIcon.cs`](App/AppIcon.cs) | 加载程序图标。 |
| [`Assets/`](App/Assets/) | 存放程序图标及 Tabler Icons 的许可证。 |

## 核心逻辑

| 文件 | 用途 |
| --- | --- |
| [`Core.csproj`](Core/Core.csproj) | 定义核心逻辑库。 |
| [`ControllerLoop.cs`](Core/ControllerLoop.cs) | 根据设备状态和前台窗口协调映射、震动与松键。 |
| [`Mapping.cs`](Core/Mapping.cs) | 将按键、扳机和摇杆输入转换为键鼠动作及震动请求。 |
| [`MappingPreset.cs`](Core/MappingPreset.cs) | 定义映射、震动设置和内置预设。 |
| [`Preferences.cs`](Core/Preferences.cs) | 定义、读取和保存用户设置。 |
