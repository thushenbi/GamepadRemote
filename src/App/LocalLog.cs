namespace KindleController;

internal sealed class LocalLog(string directory)
{
    private readonly object gate = new();
    private long lastWrite = -5000;

    public void Limited(string message)
    {
        lock (gate)
        {
            long now = Environment.TickCount64;
            if (now - lastWrite < 5000)
                return;
            lastWrite = now;
            Write(message);
        }
    }

    public void Error(string message, Exception exception)
    {
        lock (gate)
        {
            // Exception messages from local files can contain personal paths or file contents.
            var method = new System.Diagnostics.StackTrace(exception).GetFrame(0)?.GetMethod();
            Write($"{message} ({exception.GetType().Name}, 0x{exception.HResult:X8}, {method?.DeclaringType?.Name}.{method?.Name})");
        }
    }

    private void Write(string message)
    {
        var path = Path.Combine(directory, "KindleController.log");
        try
        {
            Directory.CreateDirectory(directory);
            if (File.Exists(path) && new FileInfo(path).Length >= 64 * 1024)
                File.Move(path, path + ".1", overwrite: true);
            File.AppendAllText(path, $"{DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss zzz} {message}{Environment.NewLine}");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            System.Diagnostics.Trace.WriteLine($"{message}（无法写入本地日志，{ex.GetType().Name}）");
        }
    }
}
