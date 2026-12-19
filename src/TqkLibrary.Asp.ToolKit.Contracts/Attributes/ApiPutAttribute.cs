namespace TqkLibrary.Asp.ToolKit.Contracts.Attributes
{
    public sealed class ApiPutAttribute : ApiHttpMethodAttribute
    {
        public ApiPutAttribute(string? template = null) : base("PUT", template) { }
    }
}
