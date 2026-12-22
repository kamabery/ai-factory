using System.Collections.Concurrent;

namespace Factory.Server;

/// <summary>
/// The dashboard's writes, one at a time (contract, "Dashboard API", "Order"): session writes read, change and write
/// session.json. A merge runs its gate for minutes, so it holds only its own job: that job's other writes are refused.
/// </summary>
public sealed class WriteGate
{
    private readonly SemaphoreSlim _one = new(1, 1);
    private readonly ConcurrentDictionary<string, bool> _merging = new(StringComparer.OrdinalIgnoreCase);

    public IReadOnlyList<string> Merging => [.. _merging.Keys.Order(StringComparer.Ordinal)];

    public bool IsMerging(string job) => _merging.ContainsKey(job);

    public async Task<IDisposable> EnterAsync(CancellationToken stop)
    {
        await _one.WaitAsync(stop);
        return new Held(() => _one.Release());
    }

    public IDisposable Enter()
    {
        _one.Wait();
        return new Held(() => _one.Release());
    }

    /// <summary>The gate if it is free now, else null: the watchdog skips its turn rather than wait.</summary>
    public IDisposable? TryEnter() => _one.Wait(0) ? new Held(() => _one.Release()) : null;

    /// <summary>Marks the job as merging once no other write is running; null when it already is.</summary>
    public IDisposable? Merge(string job)
    {
        using (Enter()) return _merging.TryAdd(job, true) ? new Held(() => _merging.TryRemove(job, out _)) : null;
    }

    private sealed class Held(Action release) : IDisposable
    {
        private Action? _release = release;

        public void Dispose() => Interlocked.Exchange(ref _release, null)?.Invoke();
    }
}
