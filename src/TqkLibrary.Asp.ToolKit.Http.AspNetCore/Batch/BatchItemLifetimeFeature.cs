using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;

namespace TqkLibrary.Asp.ToolKit.Http.AspNetCore.Batch
{
    /// <summary>
    /// Per item <see cref="IHttpRequestLifetimeFeature"/>. <see cref="RequestAborted"/> fires when the batch request
    /// is aborted or the item aborts itself. <see cref="Abort"/> before any byte of the item reached the batch
    /// response only fails that item (it gets an error part); once its part is on the wire the whole batch
    /// connection is aborted, so a truncated part never looks complete.
    /// </summary>
    internal sealed class BatchItemLifetimeFeature : IHttpRequestLifetimeFeature, IDisposable
    {
        readonly IHttpRequestLifetimeFeature _outer;
        readonly CancellationTokenSource _aborted;
        readonly Func<bool> _isOnWire;

        public BatchItemLifetimeFeature(IHttpRequestLifetimeFeature outer, Func<bool> isOnWire)
        {
            _outer = outer;
            _isOnWire = isOnWire;
            _aborted = CancellationTokenSource.CreateLinkedTokenSource(outer.RequestAborted);
            RequestAborted = _aborted.Token;
        }

        public CancellationToken RequestAborted { get; set; }

        /// <summary>True when the item called <see cref="Abort"/>.</summary>
        public bool IsAborted { get; private set; }

        public void Abort()
        {
            IsAborted = true;
            if (_isOnWire()) _outer.Abort();
            try { _aborted.Cancel(); }
            catch (ObjectDisposedException) { }
        }

        public void Dispose() => _aborted.Dispose();
    }
}
