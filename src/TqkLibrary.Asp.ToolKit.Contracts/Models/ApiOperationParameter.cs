using System.Reflection;
using TqkLibrary.Asp.ToolKit.Contracts.Enums;

namespace TqkLibrary.Asp.ToolKit.Contracts.Models
{
    /// <summary>One parameter of an <see cref="ApiOperation"/> with its resolved binding.</summary>
    public sealed class ApiOperationParameter
    {
        public required ParameterInfo Parameter { get; init; }

        /// <summary>Name on the wire (route value, query key or header name); the parameter name for the body.</summary>
        public required string Name { get; init; }

        public required ApiParameterSource Source { get; init; }

        /// <summary>True when the source came from an attribute rather than the default rules.</summary>
        public bool IsExplicit { get; init; }
    }
}
