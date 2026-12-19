using System.Reflection;

namespace TqkLibrary.Asp.ToolKit.Contracts.Models
{
    /// <summary>An HTTP operation read from a contract interface method.</summary>
    public sealed class ApiOperation
    {
        public required Type ContractType { get; init; }

        public required MethodInfo Method { get; init; }

        /// <summary>Upper-case HTTP method.</summary>
        public required string HttpMethod { get; init; }

        /// <summary>Full route template (interface prefix + method template), without leading <c>/</c>.</summary>
        public required string RouteTemplate { get; init; }

        /// <summary>Success status code; 200 unless <c>ApiStatusCode</c> says otherwise.</summary>
        public int SuccessStatusCode { get; init; } = 200;

        /// <summary><c>T</c> of <c>Task&lt;T&gt;</c>; null for <c>Task</c>.</summary>
        public Type? ResultType { get; init; }

        /// <summary>
        /// True when the result is a stream (<c>Task&lt;Stream&gt;</c>): a download. In a batch it is a stream item
        /// (moved to the end, read forward-only).
        /// </summary>
        public bool IsStreamResult { get; init; }

        /// <summary>
        /// True when the body parameter is a <see cref="Stream"/>: an upload. In a batch it is a stream item.
        /// </summary>
        public bool HasStreamBody { get; init; }

        public required IReadOnlyList<ApiOperationParameter> Parameters { get; init; }
    }
}
