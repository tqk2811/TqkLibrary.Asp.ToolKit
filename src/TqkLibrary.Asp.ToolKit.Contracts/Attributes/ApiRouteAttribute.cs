namespace TqkLibrary.Asp.ToolKit.Contracts.Attributes
{
    /// <summary>Route prefix of every operation of a contract interface, e.g. <c>api/users</c>.</summary>
    [AttributeUsage(AttributeTargets.Interface, Inherited = false, AllowMultiple = false)]
    public sealed class ApiRouteAttribute : Attribute
    {
        public ApiRouteAttribute(string template)
        {
            Template = template ?? throw new ArgumentNullException(nameof(template));
        }

        public string Template { get; }
    }
}
