namespace TqkLibrary.Asp.ToolKit.Http.AspNetCore.Batch
{
    /// <summary>
    /// Where a batch item that streams its response (a download) waits until the batch releases it: the batch
    /// releases held items one at a time, each streaming its part directly. A held item that waits longer than the
    /// timeout of its <see cref="BatchGateClock"/> without the batch making progress fails (its head was never
    /// written, so the batch writes an error part for it).
    /// </summary>
    internal sealed class BatchItemGate
    {
        readonly TaskCompletionSource<bool> _reached = new(TaskCreationOptions.RunContinuationsAsynchronously);
        readonly TaskCompletionSource<bool> _release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        readonly BatchGateClock _clock;
        Timer? _timer;
        int _generation;

        public BatchItemGate(BatchGateClock clock) => _clock = clock;

        /// <summary>Completes when the item reached the gate.</summary>
        public Task Reached => _reached.Task;

        public bool IsHeld => _reached.Task.IsCompleted;

        /// <summary>Status the item had when it reached the gate.</summary>
        public int StatusCode { get; private set; }

        public bool TimedOut { get; private set; }

        /// <exception cref="TimeoutException">The batch made no progress for the timeout while the item waited.</exception>
        /// <exception cref="OperationCanceledException">The batch was aborted.</exception>
        public async Task WaitAsync(int statusCode, CancellationToken cancellationToken)
        {
            StatusCode = statusCode;
            _clock.Add(this);
            _reached.TrySetResult(true);
            using CancellationTokenRegistration registration = cancellationToken.Register(() => _release.TrySetCanceled(cancellationToken));
            try
            {
                await _release.Task.ConfigureAwait(false);
            }
            finally
            {
                _clock.Remove(this);
            }
        }

        // Called under the clock lock: (re)starts the full timeout.
        internal void StartTimerLocked()
        {
            StopTimerLocked();
            if (_clock.Timeout == Timeout.InfiniteTimeSpan || _release.Task.IsCompleted) return;
            int generation = _generation;
            _timer = new Timer(_ => OnTimeout(generation), null, _clock.Timeout, Timeout.InfiniteTimeSpan);
        }

        // Called under the clock lock; a timer already firing sees a new generation and does nothing.
        internal void StopTimerLocked()
        {
            _generation++;
            _timer?.Dispose();
            _timer = null;
        }

        void OnTimeout(int generation)
        {
            lock (_clock.Sync)
            {
                if (generation != _generation || _release.Task.IsCompleted) return;
                TimedOut = true;
                _release.TrySetException(new TimeoutException($"The batch made no progress for {_clock.Timeout} while the item waited to send its stream."));
            }
        }

        public void Release()
        {
            lock (_clock.Sync) _release.TrySetResult(true);
        }

        public void Cancel()
        {
            lock (_clock.Sync) _release.TrySetCanceled();
        }
    }

    /// <summary>
    /// Timeout clock of the held items of one batch. <c>PendingStreamTimeout</c> measures how long the batch made no
    /// progress while an item is held, not how long the item is held: writing a part restarts the timers of the
    /// held items, they are paused while a released item streams its part, and restarted when it ends.
    /// </summary>
    internal sealed class BatchGateClock
    {
        readonly HashSet<BatchItemGate> _held = new();
        bool _paused;

        public BatchGateClock(TimeSpan timeout) => Timeout = timeout;

        public TimeSpan Timeout { get; }

        public object Sync { get; } = new();

        internal void Add(BatchItemGate gate)
        {
            lock (Sync)
            {
                _held.Add(gate);
                if (!_paused) gate.StartTimerLocked();
            }
        }

        internal void Remove(BatchItemGate gate)
        {
            lock (Sync)
            {
                _held.Remove(gate);
                gate.StopTimerLocked();
            }
        }

        /// <summary>A released item starts streaming: held items do not time out meanwhile.</summary>
        public void Pause()
        {
            lock (Sync)
            {
                _paused = true;
                foreach (BatchItemGate gate in _held) gate.StopTimerLocked();
            }
        }

        /// <summary>The streaming item ended: held items get the full timeout again.</summary>
        public void Resume()
        {
            lock (Sync)
            {
                _paused = false;
                foreach (BatchItemGate gate in _held) gate.StartTimerLocked();
            }
        }

        /// <summary>A part was written: held items get the full timeout again.</summary>
        public void Progress()
        {
            lock (Sync)
            {
                if (_paused) return;
                foreach (BatchItemGate gate in _held) gate.StartTimerLocked();
            }
        }
    }
}
