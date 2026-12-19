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
        /// False when the result is a stream or raw bytes (<c>Task&lt;Stream&gt;</c>, <c>Task&lt;byte[]&gt;</c>): such
        /// operations are allowed as single calls only and must not be put into a batch.
        /// </summary>
        public bool IsBatchable { get; init; } = true;

        public required IReadOnlyList<ApiOperationParameter> Parameters { get; init; }
    }
}
