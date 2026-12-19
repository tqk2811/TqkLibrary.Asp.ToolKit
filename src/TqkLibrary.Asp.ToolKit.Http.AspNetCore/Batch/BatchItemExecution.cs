using TqkLibrary.Asp.ToolKit.Http.AspNetCore.Batch.Models;

namespace TqkLibrary.Asp.ToolKit.Http.AspNetCore.Batch
{
    /// <summary>State of one item while its batch runs: an error part made by the batch, or a running item.</summary>
    internal sealed class BatchItemExecution
    {
        volatile BatchBufferedPart? _part;
        volatile bool _written;

        public BatchItemExecution(string id, string requestId)
        {
            Id = id;
            RequestId = requestId;
        }

        public string Id { get; }

        public string RequestId { get; }

        /// <summary>Part to write (error or buffered response); null while running or when the item streamed its part.</summary>
        public BatchBufferedPart? Part
        {
            get => _part;
            set => _part = value;
        }

        public BatchItemGate? Gate { get; set; }

        /// <summary>Request body of a running item.</summary>
        public BatchItemRequestBody? Body { get; set; }

        /// <summary>The running item; null for a part made by the batch.</summary>
        public Task? Run { get; set; }

        /// <summary>Its part is on the wire (written by the writer, or streamed by the released item).</summary>
        public bool Written
        {
            get => _written;
            set => _written = value;
        }

        /// <summary>Released from its gate by the writer (set by the writer only).</summary>
        public bool Released { get; set; }

        /// <summary>Held at its gate and still waiting to be released.</summary>
        public bool IsWaitingAtGate => !Written && !Released && Gate is { IsHeld: true } && Run is { IsCompleted: false };
    }
}
