namespace TqkLibrary.Asp.ToolKit.Http.Attributes
{
    /// <summary>
    /// Asks the source generator shipped in this package to implement <see cref="ContractType"/> on the marked class.
    /// The class must be a non-nested, non-generic <c>partial</c> class deriving from <see cref="BaseApi"/> (directly or
    /// not) and declares its own constructors:
    /// <code>
    /// [GenerateApiClient(typeof(IUserApi))]
    /// public partial class UserApiClient : BaseApi
    /// {
    ///     public UserApiClient(HttpClient httpClient) : base(httpClient) { }
    /// }
    /// </code>
    /// The generator adds <c>: IUserApi</c> with one public method per contract method (a method the class already
    /// declares with the same signature is left alone), and a <c>Requests</c> property of type
    /// <c>UserApiClientRequests</c> whose factories build the same calls as <see cref="Requests.ApiRequest{T}"/> /
    /// <see cref="Requests.ApiVoidRequest"/> / <see cref="Requests.ApiStreamRequest"/>, to send alone or add to a batch.
    /// Several attributes on one class implement several contracts.
    /// </summary>
    [AttributeUsage(AttributeTargets.Class, Inherited = false, AllowMultiple = true)]
    public sealed class GenerateApiClientAttribute : Attribute
    {
        public GenerateApiClientAttribute(Type contractType)
        {
            ContractType = contractType ?? throw new ArgumentNullException(nameof(contractType));
        }

        /// <summary>The contract interface (with <c>ApiGet</c>/<c>ApiPost</c>... from <c>TqkLibrary.Asp.ToolKit.Contracts</c>).</summary>
        public Type ContractType { get; }
    }
}
