using Microsoft.AspNetCore.Http;
using TqkLibrary.Asp.ToolKit.Http.AspNetCore.Batch.Models;
using TqkLibrary.Asp.ToolKit.ViewModels.AspNetCore;

namespace TqkLibrary.Asp.ToolKit.Http.AspNetCore.Batch
{
    /// <summary>State of one batch request while its items run.</summary>
    internal sealed class BatchRun
    {
        volatile bool _stop;

        public BatchRun(HttpContext context, TqkApiEnvelopeOptions envelope, BatchResponseWriter writer, bool continueOnError, int maxConcurrency, BatchRequestSnapshot request)
        {
            Context = context;
            Envelope = envelope;
            Writer = writer;
            ContinueOnError = continueOnError;
            Concurrency = new SemaphoreSlim(maxConcurrency, maxConcurrency);
            Request = request;
        }

        /// <summary>Batch context; only the batch loop uses it, items read <see cref="Request"/>.</summary>
        public HttpContext Context { get; }

        public BatchRequestSnapshot Request { get; }

        public TqkApiEnvelopeOptions Envelope { get; }

        public BatchResponseWriter Writer { get; }

        public bool ContinueOnError { get; }

        /// <summary>Items in wire order; only the batch loop changes the list.</summary>
        public List<BatchItemExecution> Entries { get; } = new();

        public SemaphoreSlim Concurrency { get; }

        /// <summary>Set by the first failed item when the batch stops on error: items not started yet are skipped.</summary>
        public bool Stop
        {
            get => _stop;
            set => _stop = value;
        }
    }
}
