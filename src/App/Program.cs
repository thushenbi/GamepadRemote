using KindleController.Core;

namespace KindleController;

internal static class Program
{
    internal const string AppName = "Gamepad Remote";

    [STAThread]
    private static int Main()
    {
        using var instance = new SingleInstance(@"Local\KindleController.Input.77B93C7F");
        if (!instance.Acquired)
            return 0;

        ApplicationConfiguration.Initialize();
        var directory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "KindleController");
        var log = new LocalLog(directory);
        try
        {
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException);
            using var context = new TrayContext(directory, log);
            Application.Run(context);
            return 0;
        }
        catch (Exception ex)
        {
            log.Error($"{AppName} 异常退出", ex);
            MessageBox.Show($"{AppName} 已停止。详情请查看本地日志。",
                AppName, MessageBoxButtons.OK, MessageBoxIcon.Error);
            return 1;
        }
    }
}
