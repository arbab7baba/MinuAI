using System.Collections.Concurrent;

namespace MinuAI.Computer;

public sealed record ConfirmRequest(string ActionId, string Tool, string Description);

/// <summary>
/// One Computer Use run: holds the pending confirmations and the kill switch.
/// </summary>
public sealed class ComputerSession
{
    private readonly ConcurrentDictionary<string, TaskCompletionSource<bool>> _pending =
        new(StringComparer.Ordinal);
    private volatile bool _killed;

    public bool VisionEnabled { get; init; }

    public TimeSpan ConfirmTimeout { get; init; } = TimeSpan.FromMinutes(3);

    public bool Killed => _killed;

    public event Action<ConfirmRequest>? ConfirmationRequested;

    /// <summary>Stops the run and rejects every pending confirmation.</summary>
    public void Kill()
    {
        _killed = true;
        foreach (var pending in _pending.Values) pending.TrySetResult(false);
    }

    public async Task<bool> RequestAsync(string tool, string description, CancellationToken ct)
    {
        if (_killed) return false;

        var id = "act_" + Guid.NewGuid().ToString("n")[..10];
        var completion = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        _pending[id] = completion;
        ConfirmationRequested?.Invoke(new ConfirmRequest(id, tool, description));

        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(ConfirmTimeout);
            await using var registration = timeout.Token.Register(() => completion.TrySetResult(false));
            return await completion.Task;
        }
        finally
        {
            _pending.TryRemove(id, out _);
        }
    }

    public bool Resolve(string actionId, bool approve) =>
        _pending.TryGetValue(actionId, out var completion) && completion.TrySetResult(approve);
}
