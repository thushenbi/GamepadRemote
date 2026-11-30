using System.Diagnostics;
using KindleController.Core;

namespace KindleController;

internal sealed class Polling(IControllerIo io, LocalLog log, Preferences initial) : IDisposable
{
    internal sealed record Snapshot(LoopStatus Status, bool Failed = false);
    private sealed record Options(Preferences Preferences, bool Suspended = false,
        bool EditingBindings = false, int Revision = 0);
    private readonly ControllerLoop loop = new(io);
    private readonly AutoResetEvent wake = new(false);
    private readonly object gate = new();
    private Thread? worker;
    private Options options = new(initial);
    private volatile bool stopping;
    private volatile Snapshot latest = new(default);

    public Snapshot Latest => latest;

    public void Start()
    {
        worker = new Thread(Run) { IsBackground = true, Name = "KindleController Polling" };
        worker.Start();
    }

    public void Apply(Preferences preferences)
    {
        lock (gate)
        {
            if (options.Preferences != preferences)
                options = options with { Preferences = preferences, Revision = options.Revision + 1 };
        }
        wake.Set();
    }

    public void SetSuspended(bool value)
    {
        lock (gate)
        {
            if (stopping)
                return;
            options = options with { Suspended = value, Revision = options.Revision + 1 };
            wake.Set();
        }
    }

    public void SetEditingBindings(bool value)
    {
        lock (gate)
        {
            if (stopping || options.EditingBindings == value)
                return;
            options = options with { EditingBindings = value, Revision = options.Revision + 1 };
            wake.Set();
        }
    }

    private void Run()
    {
        int revision = 0;
        var clock = Stopwatch.StartNew();
        try
        {
            while (!stopping)
            {
                LoopStatus status;
                bool suspended;
                lock (gate)
                {
                    if (stopping)
                        break;
                    if (revision != options.Revision)
                    {
                        loop.ClearMapping();
                        revision = options.Revision;
                    }
                    suspended = options.Suspended;
                    status = loop.Tick(options.Preferences, clock.Elapsed.TotalMilliseconds, suspended,
                        options.EditingBindings);
                }
                if (latest.Status != status)
                    latest = new(status);
                if (status.Exit)
                    break;
                wake.WaitOne(suspended ? 250 : status.Foreground && status.Slot.HasValue ? 10 : 50);
            }
        }
        catch (Exception ex)
        {
            log.Error("手柄处理异常，已停止映射", ex);
            latest = new(default, Failed: true);
        }
        finally
        {
            loop.Stop();
        }
    }

    public void Dispose()
    {
        stopping = true;
        wake.Set();
        worker?.Join();
        wake.Dispose();
    }
}
