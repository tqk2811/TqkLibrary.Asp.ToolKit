using Microsoft.AspNetCore.Http.Features;

namespace TqkLibrary.Asp.ToolKit.Http.AspNetCore.Batch
{
    /// <summary>
    /// Per item <see cref="IHttpBodyControlFeature"/>: starts with the batch request's value, and an item changing
    /// it does not change it for the batch or the other (concurrent) items.
    /// </summary>
    public sealed class BatchItemBodyControlFeature : IHttpBodyControlFeature
    {
        public bool AllowSynchronousIO { get; set; }
    }
}
