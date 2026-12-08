using System.Diagnostics;
using KindleController.Core;

namespace KindleController;

internal sealed class Polling(IControllerIo io, LocalLog log, Preferences initial) : IDisposable
{
    internal sealed record Snapshot(LoopStatus Status, bool Failed = false,
        int? PreviewId = null, PreviewResult Preview = PreviewResult.None);
    private sealed record Options(Preferences Preferences, bool Suspended = false,
        bool EditingBindings = false, bool AllowPreview = false, int Revision = 0);
    private readonly ControllerLoop loop = new(io);
    private readonly AutoResetEvent wake = new(false);
    private readonly object gate = new();
    private Thread? worker;
    private Options options = new(initial);
    private (int Id, VibrationEffect Effect)? pendingPreview;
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
            {
                pendingPreview = null;
                options = options with { Preferences = preferences, Revision = options.Revision + 1 };
            }
        }
        wake.Set();
    }

    public void SetSuspended(bool value)
    {
        lock (gate)
        {
            if (stopping)
                return;
            pendingPreview = null;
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
            pendingPreview = null;
            options = options with { EditingBindings = value, Revision = options.Revision + 1 };
            wake.Set();
        }
    }

    public void SetPreviewAvailable(bool value)
    {
        lock (gate)
        {
            if (stopping || options.AllowPreview == value)
                return;
            pendingPreview = null;
            options = options with { AllowPreview = value, Revision = options.Revision + (value ? 0 : 1) };
            wake.Set();
        }
    }

    public bool Preview(int id, VibrationEffect effect)
    {
        lock (gate)
        {
            if (stopping || latest.Failed || !options.AllowPreview || options.Suspended || options.EditingBindings)
                return false;
            pendingPreview = (id, effect);
            wake.Set();
            return true;
        }
    }

    private void Run()
    {
        int revision = 0;
        int? previewId = null;
        PreviewResult preview = PreviewResult.None;
        var clock = Stopwatch.StartNew();
        try
        {
            while (!stopping)
            {
                LoopStatus status;
                bool suspended;
                int delay;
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
                    var request = pendingPreview;
                    pendingPreview = null;
                    status = loop.Tick(options.Preferences, clock.Elapsed.TotalMilliseconds, suspended,
                        options.EditingBindings, options.AllowPreview, request?.Effect);
                    if (request is { } trial)
                    {
                        previewId = trial.Id;
                        preview = status.Preview;
                    }
                    int normalDelay = suspended ? 250 :
                        (status.Foreground || options.AllowPreview) && (status.Slot.HasValue || status.TriggerConnected) ? 10 : 50;
                    delay = loop.PollDelay(clock.Elapsed.TotalMilliseconds, normalDelay);
                }
                if (latest.Status != status || latest.PreviewId != previewId)
                    latest = new(status, PreviewId: previewId, Preview: preview);
                if (status.Exit)
                    break;
                wake.WaitOne(delay);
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
