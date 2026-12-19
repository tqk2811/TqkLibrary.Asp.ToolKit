using TqkLibrary.Asp.ToolKit.Http.Extensions;

namespace TqkLibrary.Asp.ToolKit.Http.Requests
{
    /// <summary>Prepared call of a contract method returning <c>Task</c>.</summary>
    public sealed class ApiVoidRequest : ApiRequestBase
    {
        public ApiVoidRequest(RequestBuilder builder) : base(builder) { }

        /// <summary>Sends the request; a 2xx with an empty body is fine.</summary>
        /// <exception cref="Exceptions.ApiException{T}">The server returned an error status; <c>ApiError</c> carries the server error.</exception>
        public Task ExecuteAsync(CancellationToken cancellationToken = default)
            => Builder.ExecuteApiVoidAsync(cancellationToken);
    }
}
