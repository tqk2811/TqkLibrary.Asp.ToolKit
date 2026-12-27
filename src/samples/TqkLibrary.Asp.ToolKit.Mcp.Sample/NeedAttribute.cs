namespace TqkLibrary.Asp.ToolKit.Mcp.Sample
{
    /// <summary>An attribute of the app; the package only passes it on.</summary>
    [AttributeUsage(AttributeTargets.Method)]
    public sealed class NeedAttribute(string permission) : Attribute
    {
        public string Permission { get; } = permission;
    }
}
