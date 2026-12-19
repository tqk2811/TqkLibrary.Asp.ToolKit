using TqkLibrary.Asp.ToolKit.Http.Exceptions;
using TqkLibrary.Asp.ToolKit.Http.Extensions;
using TqkLibrary.Asp.ToolKit.ViewModels;

namespace TqkLibrary.Asp.ToolKit.Http.Requests
{
    /// <summary>Prepared call of a contract method returning <c>Task&lt;T&gt;</c> (JSON <c>ApiResponse&lt;T&gt;</c>).</summary>
    public sealed class ApiRequest<T> : ApiRequestBase
    {
        public ApiRequest(RequestBuilder builder) : base(builder) { }

        /// <summary>Sends the request and returns <c>data</c> of the envelope.</summary>
        /// <exception cref="ApiException{T}">The server returned an error status; <c>ApiError</c> carries the server error.</exception>
        /// <exception cref="ApiException">2xx but the body or <c>data</c> is missing (a value type gets its default instead).</exception>
        public async Task<T> ExecuteAsync(CancellationToken cancellationToken = default)
        {
            ApiResponse<T> response = await Builder.ExecuteApiResponseAsync<T>(cancellationToken).ConfigureAwait(false);
            if (response.Data is null)
            {
                if (default(T) is not null) return default!;
                throw new ApiException($"Successful response but 'data' is missing for {typeof(T).Name}.");
            }
            return response.Data;
        }
    }
}
