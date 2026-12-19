namespace TqkLibrary.Asp.ToolKit.Http.Generator.Models
{
    /// <summary>Output of one <c>[GenerateApiClient]</c> class: the source (null when an error blocks it) and its diagnostics.</summary>
    internal sealed record GenerationResult(string HintName, string? Source, EquatableArray<DiagnosticInfo> Diagnostics);
}
