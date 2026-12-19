using TqkLibrary.Asp.ToolKit.Contracts.Enums;

namespace TqkLibrary.Asp.ToolKit.Contracts.Attributes
{
    public sealed class ApiFromQueryAttribute : ApiBindingAttribute
    {
        public ApiFromQueryAttribute(string? name = null) : base(ApiParameterSource.Query, name) { }
    }
}
