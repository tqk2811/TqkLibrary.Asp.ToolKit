using TqkLibrary.Asp.ToolKit.Http.Generator.Enums;

namespace TqkLibrary.Asp.ToolKit.Http.Generator.Models
{
    /// <summary>A contract method parameter with its resolved binding, as text for the emitter.</summary>
    /// <param name="Identifier">C# identifier (keywords escaped with <c>@</c>).</param>
    /// <param name="TypeName">Fully qualified type, nullable annotations included.</param>
    /// <param name="WireName">Route value, query key or header name.</param>
    /// <param name="DefaultValue">C# default value expression, null when the parameter has none.</param>
    internal sealed record ParameterModel(
        string Identifier,
        string TypeName,
        string WireName,
        ParameterSource Source,
        bool IsCancellationToken,
        bool IsStream,
        bool IsParams,
        string? DefaultValue);
}
