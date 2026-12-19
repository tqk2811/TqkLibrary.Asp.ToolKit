namespace TqkLibrary.Asp.ToolKit.Contracts.Attributes
{
    public sealed class ApiGetAttribute : ApiHttpMethodAttribute
    {
        public ApiGetAttribute(string? template = null) : base("GET", template) { }
    }
}
