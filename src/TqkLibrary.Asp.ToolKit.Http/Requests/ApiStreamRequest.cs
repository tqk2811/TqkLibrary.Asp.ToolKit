using TqkLibrary.Asp.ToolKit.ViewModels;

namespace TqkLibrary.Asp.ToolKit.Http.Requests
{
    /// <summary>Prepared call of a contract method returning <c>Task&lt;Stream&gt;</c> (download).</summary>
    public sealed class ApiStreamRequest : ApiRequestBase
    {
        public ApiStreamRequest(RequestBuilder builder) : base(builder) { }

        /// <summary>
        /// Sends the request and returns the response body as soon as the headers arrived; the stream owns the response:
        /// dispose it.
        /// </summary>
        /// <exception cref="Exceptions.ApiException{T}">The server returned an error status; <c>Body</c> is the <see cref="ApiErrorResponse"/>.</exception>
        public Task<Stream> ExecuteAsync(CancellationToken cancellationToken = default)
            => Builder.ExecuteAsync<Stream, ApiErrorResponse>(cancellationToken);
    }
}
