using TqkLibrary.Asp.ToolKit.Contracts.Enums;

namespace TqkLibrary.Asp.ToolKit.Contracts.Attributes
{
    /// <summary>Explicit binding source of a contract method parameter.</summary>
    [AttributeUsage(AttributeTargets.Parameter, Inherited = false, AllowMultiple = false)]
    public abstract class ApiBindingAttribute : Attribute
    {
        protected ApiBindingAttribute(ApiParameterSource source, string? name)
        {
            Source = source;
            Name = name;
        }

        public ApiParameterSource Source { get; }

        /// <summary>Name on the wire (route value, query key or header name); null uses the parameter name.</summary>
        public string? Name { get; }
    }
}
