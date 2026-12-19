using Microsoft.AspNetCore.Http;
using TqkLibrary.Asp.ToolKit.Http.AspNetCore.Batch.Models;
using TqkLibrary.Asp.ToolKit.ViewModels.AspNetCore;

namespace TqkLibrary.Asp.ToolKit.Http.AspNetCore.Batch
{
    /// <summary>State of one batch request while its items run.</summary>
    internal sealed class BatchRun
    {
        readonly List<BatchItemExecution> _entries = new();
        volatile bool _stop;
        volatile bool _readingDone;
        volatile bool _loopWaiting;
        bool _broken;
        bool _committed;

        public BatchRun(HttpContext context, TqkApiEnvelopeOptions envelope, BatchResponseWriter writer, bool continueOnError,
            int maxConcurrency, TimeSpan pendingStreamTimeout, BatchRequestSnapshot request)
        {
            Context = context;
            Aborted = context.RequestAborted;
            Envelope = envelope;
            Writer = writer;
            ContinueOnError = continueOnError;
            Concurrency = new SemaphoreSlim(maxConcurrency, maxConcurrency);
            Clock = new BatchGateClock(pendingStreamTimeout);
            Request = request;
        }

        /// <summary>Batch context; only the batch loop uses it, items read <see cref="Request"/>.</summary>
        public HttpContext Context { get; }

        public CancellationToken Aborted { get; }

        /// <summary>Request id of the batch call.</summary>
        public string BatchId { get; init; } = string.Empty;

        public BatchRequestSnapshot Request { get; }

        public TqkApiEnvelopeOptions Envelope { get; }

        public BatchResponseWriter Writer { get; }

        public bool ContinueOnError { get; }

        public SemaphoreSlim Concurrency { get; }

        public BatchGateClock Clock { get; }

        /// <summary>Wakes the writer (the pump) when an item changed state.</summary>
        public BatchSignal PumpSignal { get; } = new();

        /// <summary>Wakes the read loop when an item changed state.</summary>
        public BatchSignal LoopSignal { get; } = new();

        /// <summary>The writer: the only code that writes parts, or releases held items to stream theirs.</summary>
        public Task<bool>? Pump { get; set; }

        /// <summary>Set by the first failed item when the batch stops on error: items not started yet are skipped.</summary>
        public bool Stop
        {
            get => _stop;
            set => _stop = value;
        }

        /// <summary>Every part of the request was read; no item is added any more.</summary>
        public bool ReadingDone
        {
            get => _readingDone;
            set => _readingDone = value;
        }

        /// <summary>The read loop waits for a held item to be streamed before it may start the next item.</summary>
        public bool LoopWaiting
        {
            get => _loopWaiting;
            set => _loopWaiting = value;
        }

        public bool Broken
        {
            get { lock (_entries) return _broken; }
        }

        /// <summary>Items in wire order; only the batch loop adds to the list.</summary>
        public void Add(BatchItemExecution entry)
        {
            lock (_entries) _entries.Add(entry);
        }

        public BatchItemExecution[] Snapshot()
        {
            lock (_entries) return _entries.ToArray();
        }

        /// <summary>
        /// Items started and not answered yet (running, held or streaming). Only these can still reach their gate,
        /// so keeping this below <c>MaxPendingStreams</c> bounds the held items.
        /// </summary>
        public int InFlight()
        {
            int count = 0;
            foreach (BatchItemExecution entry in Snapshot())
            {
                if (entry.Run is { IsCompleted: false } && !entry.Written) count++;
            }
            return count;
        }

        /// <summary>The writer is about to write to the batch response; false when the batch body broke first.</summary>
        public bool TryCommit()
        {
            lock (_entries)
            {
                if (_broken) return false;
                _committed = true;
                return true;
            }
        }

        /// <summary>Stops the writer; true when nothing was written yet (a batch level error can still be sent).</summary>
        public bool Break()
        {
            lock (_entries)
            {
                _broken = true;
                return !_committed;
            }
        }

        public void NotifyChanged()
        {
            PumpSignal.Set();
            LoopSignal.Set();
        }
    }

    /// <summary>Auto-reset signal for one waiter: a <see cref="Set"/> before the wait is not lost.</summary>
    internal sealed class BatchSignal
    {
        readonly object _sync = new();
        TaskCompletionSource _signal = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public void Set()
        {
            lock (_sync) _signal.TrySetResult();
        }

        /// <summary>Call before checking the state, await after: completes on the next (or a missed) <see cref="Set"/>.</summary>
        public Task WaitAsync()
        {
            lock (_sync)
            {
                if (!_signal.Task.IsCompleted) return _signal.Task;
                _signal = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                return Task.CompletedTask;
            }
        }
    }
}
