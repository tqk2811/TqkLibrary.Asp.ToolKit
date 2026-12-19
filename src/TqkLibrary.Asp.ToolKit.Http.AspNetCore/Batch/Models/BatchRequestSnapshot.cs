using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.Primitives;
using System.Security.Claims;

namespace TqkLibrary.Asp.ToolKit.Http.AspNetCore.Batch.Models
{
    /// <summary>What concurrent batch items read from the batch request, taken once before they start.</summary>
    internal sealed class BatchRequestSnapshot
    {
        public required IReadOnlyList<KeyValuePair<Type, object>> SharedFeatures { get; init; }

        public required IReadOnlyList<KeyValuePair<string, StringValues>> Headers { get; init; }

        public required StringValues Host { get; init; }

        public required string Protocol { get; init; }

        public required string Scheme { get; init; }

        public required PathString PathBase { get; init; }

        public required ClaimsPrincipal User { get; init; }

        public IHttpContextAccessor? Accessor { get; init; }

        public required bool AllowSynchronousIO { get; init; }

        /// <summary>Activity of the batch request, parent of the items' activities.</summary>
        public System.Diagnostics.Activity? Activity { get; init; }

        public required System.Globalization.CultureInfo Culture { get; init; }

        public required System.Globalization.CultureInfo UICulture { get; init; }

        /// <summary>Lifetime of the batch request (abort token and abort).</summary>
        public required IHttpRequestLifetimeFeature Lifetime { get; init; }
    }
}
