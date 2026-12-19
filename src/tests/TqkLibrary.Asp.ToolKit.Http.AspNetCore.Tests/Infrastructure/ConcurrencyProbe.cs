using System.Collections.Concurrent;

namespace TqkLibrary.Asp.ToolKit.Http.AspNetCore.Tests.Infrastructure
{
    /// <summary>Records how many items ran at the same time, the order they started, and a two-party rendezvous.</summary>
    public sealed class ConcurrencyProbe
    {
        readonly object _sync = new();
        readonly TaskCompletionSource _bothArrived = new(TaskCreationOptions.RunContinuationsAsynchronously);
        readonly ConcurrentDictionary<string, TaskCompletionSource> _signals = new();
        int _running;
        int _arrived;

        public int MaxRunning { get; private set; }

        public List<string> Started { get; } = new();

        public IDisposable Enter(string name)
        {
            lock (_sync)
            {
                Started.Add(name);
                _running++;
                MaxRunning = Math.Max(MaxRunning, _running);
            }
            return new Exit(this);
        }

        /// <summary>True when a second caller arrived within the timeout (only possible when both run concurrently).</summary>
        public async Task<bool> RendezvousAsync()
        {
            if (Interlocked.Increment(ref _arrived) >= 2) _bothArrived.TrySetResult();
            return await Task.WhenAny(_bothArrived.Task, Task.Delay(TimeSpan.FromSeconds(5))) == _bothArrived.Task;
        }

        /// <summary>Lets <see cref="WaitSignalAsync"/> callers of <paramref name="name"/> go on.</summary>
        public void SetSignal(string name) => Signal(name).TrySetResult();

        /// <summary>True when <see cref="SetSignal"/> was called for <paramref name="name"/> within 5 s.</summary>
        public async Task<bool> WaitSignalAsync(string name)
        {
            Task signal = Signal(name).Task;
            return await Task.WhenAny(signal, Task.Delay(TimeSpan.FromSeconds(5))) == signal;
        }

        TaskCompletionSource Signal(string name) => _signals.GetOrAdd(name, _ => new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously));

        sealed class Exit : IDisposable
        {
            readonly ConcurrencyProbe _probe;

            public Exit(ConcurrencyProbe probe) => _probe = probe;

            public void Dispose()
            {
                lock (_probe._sync) _probe._running--;
            }
        }
    }
}
