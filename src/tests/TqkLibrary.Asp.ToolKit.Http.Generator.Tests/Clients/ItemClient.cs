using TqkLibrary.Asp.ToolKit.Http.Attributes;
using TqkLibrary.Asp.ToolKit.Http.Generator.Tests.Contracts;

namespace TqkLibrary.Asp.ToolKit.Http.Generator.Tests.Clients
{
    /// <summary>The generator implements <see cref="IItemContract"/> and adds <c>Requests</c>.</summary>
    [GenerateApiClient(typeof(IItemContract))]
    public sealed partial class ItemClient : BaseApi
    {
        public ItemClient(HttpClient httpClient) : base(httpClient) { }

        /// <summary>Written by hand: the generator leaves it alone and only generates <c>Requests.Echo</c>.</summary>
        public Task<string> EchoAsync(string text) => Requests.Echo(text.ToUpperInvariant()).ExecuteAsync();
    }
}
