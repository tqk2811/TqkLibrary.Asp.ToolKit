using Microsoft.AspNetCore.Http;

namespace TqkLibrary.Asp.ToolKit.Http.AspNetCore.Options
{
    /// <summary>Options of <c>UseTqkBatch</c>.</summary>
    public sealed class TqkBatchOptions
    {
        /// <summary>Path of the batch endpoint. Default <c>/api/$batch</c> (the client default <c>api/$batch</c> under the app base).</summary>
        public PathString Path { get; set; } = "/" + TqkLibrary.Asp.ToolKit.Http.Batch.Wire.BatchWireConstants.DefaultBatchPath;

        /// <summary>
        /// Most items in one batch; default 20. Items are read one by one (nothing is buffered), so the batch has
        /// already started answering when an extra item arrives: every item past the limit gets 413
        /// <c>BATCH_TOO_LARGE</c> instead of being run.
        /// </summary>
        public int MaxItems { get; set; } = 20;

        /// <summary>
        /// Most body bytes of one item (uploads included); reading past it fails the item with 413
        /// <c>BATCH_TOO_LARGE</c>. Default 30 MiB (Kestrel's default request limit). Null: no item limit. The whole
        /// batch request is still bound by the server request limit, see <see cref="MaxRequestBodySize"/>.
        /// Part heads are limited to 64 KiB by the wire reader.
        /// </summary>
        public long? MaxPartBodySize { get; set; } = 30L * 1024 * 1024;

        /// <summary>
        /// When set, the batch request's <c>IHttpMaxRequestBodySizeFeature</c> limit is changed to it (null in the
        /// option keeps the server limit). Use it to allow batches larger than the server default.
        /// </summary>
        public long? MaxRequestBodySize { get; set; }

        /// <summary>
        /// Headers of the batch request copied to every item (a part header of the same name wins). Default:
        /// <c>Authorization</c>, <c>Cookie</c>, <c>Accept-Language</c>, <c>Accept</c>, <c>User-Agent</c>.
        /// <para>
        /// <c>Authorization</c> and <c>Cookie</c> are ALWAYS inherited, even when removed from this set: a batch has
        /// one identity, the batch caller's. A part that carries its own <c>Authorization</c> or <c>Cookie</c> fails
        /// with 400 <c>VALIDATION_FAILED</c>; send a separate batch per user. The other entries are free to change.
        /// Part headers never replace <c>Host</c> or hop-by-hop headers (<c>Connection</c>, <c>Transfer-Encoding</c>,
        /// <c>Expect</c>, <c>Upgrade</c>, <c>Keep-Alive</c>, <c>TE</c>, <c>Trailer</c>, <c>Proxy-*</c>).
        /// </para>
        /// </summary>
        public ISet<string> InheritedHeaders { get; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "Authorization", "Cookie", "Accept-Language", "Accept", "User-Agent",
        };

        /// <summary>
        /// Item paths (without leading <c>/</c>, relative to the app base) must start with one of these; empty allows
        /// every path. Default <c>api/</c>. Other items get 403 <c>BATCH_PATH_NOT_ALLOWED</c>.
        /// </summary>
        public IList<string> AllowedPathPrefixes { get; } = new List<string> { "api/" };

        /// <summary>
        /// Default when the request has no <c>X-Batch-Continue-On-Error</c> header. True (default): every item runs.
        /// False: after the first item with status 400 or more, the rest get 424 <c>BATCH_ITEM_SKIPPED</c>.
        /// </summary>
        public bool ContinueOnError { get; set; } = true;

        /// <summary>
        /// Most items running at the same time; default 8. Items are independent and run concurrently, each with its
        /// own <c>HttpContext</c> and DI scope; an item held at its stream gate does not count.
        /// </summary>
        public int MaxConcurrency { get; set; } = 8;

        /// <summary>
        /// Most items in flight at once (running, held at their stream gate, or streaming), so also the most stream
        /// (download) items held at once: a hard bound. Default 8. The next item starts only while fewer are in
        /// flight; meanwhile the batch streams a held item to make room. With a value below
        /// <see cref="MaxConcurrency"/> it also lowers how many items run at once.
        /// </summary>
        public int MaxPendingStreams { get; set; } = 8;

        /// <summary>
        /// Longest time a held stream item waits while the batch makes NO progress; default 30 s
        /// (<see cref="Timeout.InfiniteTimeSpan"/>: no limit). It is not the time the item is held: every part written
        /// and every released item that ended gives each held item the full time again, and the time is paused while
        /// another item streams its part. Past it the item fails with a 504 <c>INTERNAL_ERROR</c> part (nothing of it
        /// was written yet).
        /// </summary>
        public TimeSpan PendingStreamTimeout { get; set; } = TimeSpan.FromSeconds(30);

        /// <summary>
        /// Request body bytes buffered per part; default 64 KiB. A part body that fits is buffered (in a buffer sized
        /// by its <c>Content-Length</c>, or grown as it is read) and its item starts right away; a longer one is an
        /// upload: the item reads the rest from the connection, so the next part is read only once the upload body
        /// was consumed (uploads run one after another on the wire). An upload that starts its response before it
        /// read its whole body is streamed at once instead of being held.
        /// </summary>
        public int MaxBufferedRequestSize { get; set; } = 64 * 1024;

        /// <summary>
        /// Response body bytes buffered per JSON item; default 1 MiB. A larger JSON body is sent like a stream item
        /// (held, then streamed), not cut.
        /// </summary>
        public long MaxBufferedResponseSize { get; set; } = 1024 * 1024;
    }
}
