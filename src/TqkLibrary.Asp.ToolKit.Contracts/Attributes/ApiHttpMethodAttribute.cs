namespace TqkLibrary.Asp.ToolKit.Contracts.Attributes
{
    /// <summary>
    /// Marks a contract method as an HTTP operation. <see cref="Template"/> is appended to the interface
    /// <see cref="ApiRouteAttribute"/>; a template starting with <c>/</c> ignores the prefix.
    /// </summary>
    [AttributeUsage(AttributeTargets.Method, Inherited = false, AllowMultiple = false)]
    public abstract class ApiHttpMethodAttribute : Attribute
    {
        protected ApiHttpMethodAttribute(string method, string? template)
        {
            Method = method;
            Template = template;
        }

        /// <summary>Upper-case HTTP method, e.g. <c>GET</c>.</summary>
        public string Method { get; }

        /// <summary>Route template of the operation, null for the interface prefix only.</summary>
        public string? Template { get; }
    }
}
