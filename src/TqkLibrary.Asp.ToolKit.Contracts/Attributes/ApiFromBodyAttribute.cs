using TqkLibrary.Asp.ToolKit.Contracts.Enums;

namespace TqkLibrary.Asp.ToolKit.Contracts.Attributes
{
    /// <summary>The parameter is the JSON request body (at most one per operation).</summary>
    public sealed class ApiFromBodyAttribute : ApiBindingAttribute
    {
        public ApiFromBodyAttribute() : base(ApiParameterSource.Body, null) { }
    }
}
