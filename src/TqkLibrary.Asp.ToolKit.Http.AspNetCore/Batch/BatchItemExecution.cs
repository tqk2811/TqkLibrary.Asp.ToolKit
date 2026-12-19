using TqkLibrary.Asp.ToolKit.Http.AspNetCore.Batch.Models;

namespace TqkLibrary.Asp.ToolKit.Http.AspNetCore.Batch
{
    /// <summary>State of one item while its batch runs: an error part made by the batch, or a running item.</summary>
    internal sealed class BatchItemExecution
    {
        public BatchItemExecution(string id, string requestId)
        {
            Id = id;
            RequestId = requestId;
        }

        public string Id { get; }

        public string RequestId { get; }

        /// <summary>Part to write (error or buffered response); null while running or when the item streamed its part.</summary>
        public BatchBufferedPart? Part { get; set; }

        public BatchItemGate? Gate { get; set; }

        /// <summary>The running item; null for a part made by the batch.</summary>
        public Task? Run { get; set; }

        public bool Written { get; set; }

        /// <summary>Completed, or held at its gate.</summary>
        public Task Settled => Run is null ? Task.CompletedTask : Task.WhenAny(Run, Gate!.Reached);

        public bool IsSettled => Run is null || Run.IsCompleted || Gate!.IsHeld;
    }
}
