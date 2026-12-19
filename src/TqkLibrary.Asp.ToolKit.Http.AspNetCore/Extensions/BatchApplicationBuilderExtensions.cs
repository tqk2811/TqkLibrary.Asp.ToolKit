using Microsoft.AspNetCore.Builder;
using TqkLibrary.Asp.ToolKit.Http.AspNetCore.Batch;
using TqkLibrary.Asp.ToolKit.Http.AspNetCore.Options;

namespace TqkLibrary.Asp.ToolKit.Http.AspNetCore.Extensions
{
    public static class BatchApplicationBuilderExtensions
    {
        /// <summary>
        /// Adds the batch endpoint (<see cref="BatchMiddleware"/>) at <paramref name="path"/>. Place it after
        /// <c>UseTqkRequestId</c> and BEFORE the exception wrapper, routing, authentication and authorization: each
        /// item runs through everything added after this call. Call <c>UseRouting</c> (and auth) explicitly after it,
        /// otherwise <c>WebApplication</c> adds them at the start of the pipeline, before the batch.
        /// </summary>
        public static IApplicationBuilder UseTqkBatch(this IApplicationBuilder app, string path = "/api/$batch", Action<TqkBatchOptions>? configure = null)
        {
            ArgumentNullException.ThrowIfNull(app);
            ArgumentException.ThrowIfNullOrEmpty(path);
            TqkBatchOptions options = new() { Path = "/" + path.TrimStart('/') };
            configure?.Invoke(options);
            return app.UseMiddleware<BatchMiddleware>(options);
        }
    }
}
