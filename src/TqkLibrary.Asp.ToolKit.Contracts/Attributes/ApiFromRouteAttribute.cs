using TqkLibrary.Asp.ToolKit.Contracts.Enums;

namespace TqkLibrary.Asp.ToolKit.Contracts.Attributes
{
    public sealed class ApiFromRouteAttribute : ApiBindingAttribute
    {
        public ApiFromRouteAttribute(string? name = null) : base(ApiParameterSource.Route, name) { }
    }
}
