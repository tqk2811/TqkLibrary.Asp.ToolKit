namespace TqkLibrary.Asp.ToolKit.Http.Requests
{
    /// <summary>
    /// A request prepared by a generated contract client (<c>client.Requests.Xxx(...)</c>), not sent yet: send it alone
    /// with <c>ExecuteAsync</c> or add it to a batch with <c>batch.Add(request)</c>. Single use, like the
    /// <see cref="RequestBuilder"/> it wraps.
    /// </summary>
    public abstract class ApiRequestBase
    {
        private protected ApiRequestBase(RequestBuilder builder)
        {
            Builder = builder ?? throw new ArgumentNullException(nameof(builder));
        }

        /// <summary>The underlying builder, e.g. to add a header before sending.</summary>
        public RequestBuilder Builder { get; }
    }
}
