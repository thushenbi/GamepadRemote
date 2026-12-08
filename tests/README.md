# 测试与设备检查

| 文件 | 用途 |
| --- | --- |
| [`Program.cs`](Program.cs) | 运行自动化测试和只读设备探测，提供桌面测试入口。 |
| [`ForegroundUiSmoke.cs`](ForegroundUiSmoke.cs) | 检查 Windows 前台窗口是否收到预期的键盘输入。 |
| [`PresetUiSmoke.cs`](PresetUiSmoke.cs) | 检查预设管理、设置界面和配置保存，并支持生成界面截图。 |
| [`Smoke.ps1`](Smoke.ps1) | 启动发布版，检查托盘、单实例、映射暂停、恢复和退出。 |
| [`Tests.csproj`](Tests.csproj) | 定义测试项目及其对桌面程序的引用。 |

从仓库根目录运行 `.\build.ps1 -Task Test` 可执行自动化检查。设备探测和发布版检查的命令见[构建与测试](../README.md#构建与测试)，已记录的结果见[测试报告](../TEST-RESULTS.md)。
