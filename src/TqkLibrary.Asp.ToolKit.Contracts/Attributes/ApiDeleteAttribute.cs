namespace TqkLibrary.Asp.ToolKit.Contracts.Attributes
{
    public sealed class ApiDeleteAttribute : ApiHttpMethodAttribute
    {
        public ApiDeleteAttribute(string? template = null) : base("DELETE", template) { }
    }
}
