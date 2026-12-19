namespace TqkLibrary.Asp.ToolKit.Http.Generator.Models
{
    /// <summary>Literal text (<see cref="Name"/> null) or a route parameter of a template.</summary>
    internal sealed record RouteSegment(string? Literal, string? Name, bool IsOptional, bool IsCatchAll)
    {
        public static RouteSegment Text(string literal) => new(literal, null, false, false);

        public static RouteSegment Parameter(string name, bool isOptional, bool isCatchAll) => new(null, name, isOptional, isCatchAll);
    }
}
