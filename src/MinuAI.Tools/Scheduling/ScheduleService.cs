namespace MinuAI.Tools.Scheduling;

/// <summary>
/// A local timer that runs due schedules. Nothing leaves the machine; the
/// runner is supplied by the app (it uses the same Router as chat).
/// </summary>
public sealed class ScheduleService : IDisposable
{
    private readonly ScheduleStore _store;
    private readonly object _gate = new();
    private CancellationTokenSource? _cts;
    private Task? _loop;
    private bool _running;

    public ScheduleService(ScheduleStore store) => _store = store;

    public Func<Schedule, CancellationToken, Task<(bool Ok, string Report)>>? Runner { get; set; }
    public Action<Schedule, bool, string>? Completed { get; set; }

    public bool Running
    {
        get { lock (_gate) return _running; }
    }

    public void Start()
    {
        lock (_gate)
        {
            if (_running) return;
            _running = true;
            _cts = new CancellationTokenSource();
            _loop = Task.Run(() => LoopAsync(_cts.Token));
        }
    }

    public async Task StopAsync()
    {
        CancellationTokenSource? cts;
        Task? loop;
        lock (_gate)
        {
            _running = false;
            cts = _cts;
            loop = _loop;
            _cts = null;
            _loop = null;
        }
        cts?.Cancel();
        if (loop is not null)
        {
            try { await loop; } catch { }
        }
        cts?.Dispose();
    }

    private async Task LoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                await TickAsync(ct);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch
            {
                // A failing schedule must not stop the timer.
            }
            try { await Task.Delay(TimeSpan.FromSeconds(20), ct); }
            catch (OperationCanceledException) { break; }
        }
    }

    public async Task TickAsync(CancellationToken ct)
    {
        if (Runner is null) return;
        foreach (var schedule in _store.TakeDue(DateTimeOffset.UtcNow))
        {
            if (ct.IsCancellationRequested) return;
            var (ok, report) = await Runner(schedule, ct);
            _store.MarkRun(schedule.Id, ok, report);
            Completed?.Invoke(schedule, ok, report);
        }
    }

    public async Task<(bool Ok, string Report)> RunNowAsync(string id, CancellationToken ct)
    {
        var schedule = _store.Get(id) ?? throw new InvalidOperationException("schedule_not_found");
        if (Runner is null) return (false, "no_runner");
        var (ok, report) = await Runner(schedule, ct);
        _store.MarkRun(id, ok, report);
        Completed?.Invoke(schedule, ok, report);
        return (ok, report);
    }

    public void Dispose() => StopAsync().GetAwaiter().GetResult();
}
