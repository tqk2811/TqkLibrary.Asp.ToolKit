using TqkLibrary.Asp.ToolKit.Http.Extensions;
using TqkLibrary.Asp.ToolKit.Http.Attributes;
using TqkLibrary.Asp.ToolKit.Http.Generator.Tests.Contracts;

namespace TqkLibrary.Asp.ToolKit.Http.Generator.Tests.Clients
{
    /// <summary>The generator implements <see cref="IItemContract"/> and adds the typed <c>Batch()</c>.</summary>
    [GenerateApiClient(typeof(IItemContract))]
    public sealed partial class ItemClient : BaseApi
    {
        public ItemClient(HttpClient httpClient) : base(httpClient) { }

        /// <summary>Written by hand: the generator leaves it alone (the typed batch still gets <c>Echo</c>).</summary>
        public Task<string> EchoAsync(string text)
            => CreateRequest().WithUrlGet("api/items/echo/" + Uri.EscapeDataString(text.ToUpperInvariant())).ExecuteApiAsync<string>();
    }
}
