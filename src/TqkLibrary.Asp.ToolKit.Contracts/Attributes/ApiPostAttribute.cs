namespace TqkLibrary.Asp.ToolKit.Contracts.Attributes
{
    public sealed class ApiPostAttribute : ApiHttpMethodAttribute
    {
        public ApiPostAttribute(string? template = null) : base("POST", template) { }
    }
}
