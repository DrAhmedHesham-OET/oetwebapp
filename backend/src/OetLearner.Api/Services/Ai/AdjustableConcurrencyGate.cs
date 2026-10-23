namespace OetLearner.Api.Services.Ai;

/// <summary>
/// A FIFO concurrency gate whose limit is read from <c>limit</c> on every acquire and release, so an admin change to the
/// limit (an admin tunable) applies live without a restart. Raising the limit takes effect as slots are released;
/// lowering it never aborts work already in flight, it only stops new work starting until in-flight drops below the new limit.
/// </summary>
public sealed class AdjustableConcurrencyGate(Func<int> limit)
{
    private readonly object _sync = new();
    private readonly LinkedList<TaskCompletionSource> _waiters = new();
    private int _inFlight;

    private int Limit => Math.Max(1, limit());

    /// <summary>Waits for a slot. Returns false only when <paramref name="timeout"/> elapsed; throws when <paramref name="ct"/> is cancelled.</summary>
    public async Task<bool> WaitAsync(TimeSpan? timeout, CancellationToken ct)
    {
        TaskCompletionSource tcs;
        LinkedListNode<TaskCompletionSource> node;
        lock (_sync)
        {
            if (_waiters.Count == 0 && _inFlight < Limit)
            {
                _inFlight++;
                return true;
            }

            tcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            node = _waiters.AddLast(tcs);
        }

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        if (timeout is { } wait) cts.CancelAfter(wait);
        using var registration = cts.Token.Register(() => tcs.TrySetCanceled());
        try
        {
            await tcs.Task.ConfigureAwait(false);
            return true;
        }
        catch (OperationCanceledException)
        {
            lock (_sync)
            {
                if (node.List is not null) _waiters.Remove(node);
            }

            if (ct.IsCancellationRequested) throw;
            return false;
        }
    }

    public Task WaitAsync(CancellationToken ct) => WaitAsync(null, ct);

    public void Release()
    {
        lock (_sync)
        {
            if (_inFlight > 0) _inFlight--;
            while (_waiters.First is { } next && _inFlight < Limit)
            {
                _waiters.RemoveFirst();
                // A waiter that was cancelled in the meantime refuses the slot; try the next one.
                if (next.Value.TrySetResult()) _inFlight++;
            }
        }
    }
}
