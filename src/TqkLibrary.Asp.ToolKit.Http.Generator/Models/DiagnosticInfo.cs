using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;
using System;
using System.Linq;

namespace TqkLibrary.Asp.ToolKit.Http.Generator.Models
{
    /// <summary>A diagnostic without Roslyn objects that would defeat incremental caching.</summary>
    internal sealed record DiagnosticInfo(string Id, string? FilePath, TextSpan Span, LinePositionSpan LineSpan, EquatableArray<string> Arguments)
    {
        public static DiagnosticInfo Create(DiagnosticDescriptor descriptor, Location? location, params string[] arguments)
        {
            Location l = location ?? Location.None;
            return new DiagnosticInfo(
                descriptor.Id,
                l.IsInSource ? l.SourceTree?.FilePath : null,
                l.SourceSpan,
                l.IsInSource ? l.GetLineSpan().Span : default,
                new EquatableArray<string>(arguments));
        }

        public Diagnostic ToDiagnostic()
        {
            DiagnosticDescriptor descriptor = GeneratorDiagnostics.All.First(x => x.Id == Id);
            Location location = FilePath is null ? Location.None : Location.Create(FilePath, Span, LineSpan);
            return Diagnostic.Create(descriptor, location, Arguments.Cast<object>().ToArray());
        }
    }
}
