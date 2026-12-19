namespace TqkLibrary.Asp.ToolKit.Http.AspNetCore.Batch
{
    /// <summary>
    /// Where a batch item that streams its response (a download) waits until the batch releases it: the batch
    /// writes every buffered part first, then releases held items one at a time. A held item that is not released
    /// within the timeout fails (its head was never written, so the batch writes an error part for it).
    /// </summary>
    internal sealed class BatchItemGate
    {
        readonly TaskCompletionSource<bool> _reached = new(TaskCreationOptions.RunContinuationsAsynchronously);
        readonly TaskCompletionSource<bool> _release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        readonly TimeSpan _timeout;
        readonly object _sync = new();
        CancellationTokenSource? _timer;

        public BatchItemGate(TimeSpan timeout) => _timeout = timeout;

        /// <summary>Completes when the item reached the gate.</summary>
        public Task Reached => _reached.Task;

        public bool IsHeld => _reached.Task.IsCompleted;

        /// <summary>Status the item had when it reached the gate.</summary>
        public int StatusCode { get; private set; }

        public bool TimedOut { get; private set; }

        /// <exception cref="TimeoutException">Not released within the timeout.</exception>
        /// <exception cref="OperationCanceledException">The batch was aborted.</exception>
        public async Task WaitAsync(int statusCode, CancellationToken cancellationToken)
        {
            StatusCode = statusCode;
            if (_timeout != Timeout.InfiniteTimeSpan)
            {
                _timer = new CancellationTokenSource(_timeout);
                _timer.Token.Register(OnTimeout);
            }
            _reached.TrySetResult(true);
            using CancellationTokenRegistration registration = cancellationToken.Register(() => _release.TrySetCanceled(cancellationToken));
            await _release.Task.ConfigureAwait(false);
        }

        void OnTimeout()
        {
            lock (_sync)
            {
                if (_release.Task.IsCompleted) return;
                TimedOut = true;
                _release.TrySetException(new TimeoutException($"The batch item was held longer than {_timeout} before its stream could be sent."));
            }
        }

        public void Release()
        {
            lock (_sync) _release.TrySetResult(true);
            _timer?.Dispose();
        }

        public void Cancel()
        {
            lock (_sync) _release.TrySetCanceled();
            _timer?.Dispose();
        }
    }
}
