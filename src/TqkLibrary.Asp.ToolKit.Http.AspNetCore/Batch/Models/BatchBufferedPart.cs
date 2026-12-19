using Microsoft.AspNetCore.Http;

namespace TqkLibrary.Asp.ToolKit.Http.AspNetCore.Batch.Models
{
    /// <summary>A whole response part kept in memory until the batch writes it.</summary>
    internal sealed class BatchBufferedPart
    {
        public required int StatusCode { get; init; }

        public string? ReasonPhrase { get; init; }

        public required IHeaderDictionary Headers { get; init; }

        public ReadOnlyMemory<byte> Body { get; init; }
    }
}
