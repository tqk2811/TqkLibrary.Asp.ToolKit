namespace TqkLibrary.Asp.ToolKit.Contracts.Enums
{
    /// <summary>Where a contract parameter travels in the HTTP request.</summary>
    public enum ApiParameterSource
    {
        Route,
        Query,
        Body,
        Header,
        /// <summary>Not sent (e.g. <see cref="CancellationToken"/>).</summary>
        Ignored,
    }
}
