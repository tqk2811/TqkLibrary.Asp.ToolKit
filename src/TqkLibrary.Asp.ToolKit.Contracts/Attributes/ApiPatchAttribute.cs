namespace TqkLibrary.Asp.ToolKit.Contracts.Attributes
{
    public sealed class ApiPatchAttribute : ApiHttpMethodAttribute
    {
        public ApiPatchAttribute(string? template = null) : base("PATCH", template) { }
    }
}
