using TqkLibrary.Asp.ToolKit.Contracts.Enums;

namespace TqkLibrary.Asp.ToolKit.Contracts.Attributes
{
    public sealed class ApiFromHeaderAttribute : ApiBindingAttribute
    {
        public ApiFromHeaderAttribute(string? name = null) : base(ApiParameterSource.Header, name) { }
    }
}
