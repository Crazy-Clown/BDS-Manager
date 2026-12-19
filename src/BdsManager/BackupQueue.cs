namespace BdsManager;

/// <summary>
/// Lets only so many backups run at the same time, for all instances together. One that comes while that many are running
/// waits its turn, and starts by itself when another has ended. Backups write to the same drive, so several at once are
/// each slower and no sooner done together.
/// </summary>
/// <param name="limit">How many may run at once now. It can change while backups wait: see <see cref="Recheck"/>.</param>
internal sealed class BackupQueue(Func<int> limit)
{
    /// <summary>The most that can be chosen.</summary>
    public const int Most = 3;

    private sealed class Waiter(bool first)
    {
        public bool First { get; } = first;
        public TaskCompletionSource Go { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    private readonly object _gate = new();
    private readonly LinkedList<Waiter> _waiting = new();
    private int _running;

    private int Limit => Math.Clamp(limit(), 1, Most);

    public int Running { get { lock (_gate) return _running; } }
    public int Waiting { get { lock (_gate) return _waiting.Count; } }

    /// <summary>
    /// Ends when the backup may start. Each one that has entered must <see cref="Leave"/> when it has ended. Cancelling
    /// while it waits takes it out of the line and throws; it has not entered then.
    /// </summary>
    /// <param name="first">One that somebody asked for: it goes before those that wait because of a schedule, after others of its kind.</param>
    /// <param name="waits">Called if it has to wait, before it does.</param>
    public Task EnterAsync(bool first, CancellationToken cancel, Action? waits = null)
    {
        cancel.ThrowIfCancellationRequested();
        Waiter waiter;
        lock (_gate)
        {
            if (_running < Limit && _waiting.Count == 0)
            {
                _running++;
                return Task.CompletedTask;
            }
            waiter = new Waiter(first);
            var behind = first ? FirstScheduled() : null;
            if (behind != null) _waiting.AddBefore(behind, waiter);
            else _waiting.AddLast(waiter);
        }
        waits?.Invoke();
        return WaitAsync(waiter, cancel);
    }

    private LinkedListNode<Waiter>? FirstScheduled()
    {
        for (var node = _waiting.First; node != null; node = node.Next)
            if (!node.Value.First) return node;
        return null;
    }

    private async Task WaitAsync(Waiter waiter, CancellationToken cancel)
    {
        using var registration = cancel.Register(() =>
        {
            bool removed;
            lock (_gate) removed = _waiting.Remove(waiter);
            if (removed) waiter.Go.TrySetCanceled(cancel); // one that was let in already goes on, and leaves when it sees the cancelling
        });
        await waiter.Go.Task;
    }

    /// <summary>A backup that had entered has ended, however it ended: the next one starts.</summary>
    public void Leave()
    {
        lock (_gate)
        {
            if (_running > 0) _running--;
            StartNext();
        }
    }

    /// <summary>More may run at once now: those that fit start.</summary>
    public void Recheck()
    {
        lock (_gate) StartNext();
    }

    private void StartNext()
    {
        while (_running < Limit && _waiting.First is { } node)
        {
            _waiting.RemoveFirst();
            _running++;
            node.Value.Go.TrySetResult();
        }
    }
}
