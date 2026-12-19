using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using System.Collections.Immutable;

namespace TqkLibrary.Asp.ToolKit.Http.AspNetCore.Analyzers.Tests.Infrastructure
{
    /// <summary>Runs <see cref="ContractControllerAnalyzer"/> on a source text referencing the real MVC / Contracts assemblies.</summary>
    public sealed class AnalyzerRunner
    {
        static readonly ImmutableArray<MetadataReference> References = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
            .Split(Path.PathSeparator)
            .Where(x => x.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
            .Select(x => (MetadataReference)MetadataReference.CreateFromFile(x))
            .ToImmutableArray();

        public AnalyzerRunner(string source)
        {
            CSharpCompilation compilation = CSharpCompilation.Create(
                "AnalyzerInput",
                [CSharpSyntaxTree.ParseText(source, new CSharpParseOptions(LanguageVersion.CSharp12), path: "Input.cs")],
                References,
                new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));
            CompilationDiagnostics = compilation.GetDiagnostics().Where(x => x.Severity >= DiagnosticSeverity.Warning).ToImmutableArray();
            AnalyzerDiagnostics = compilation
                .WithAnalyzers([new ContractControllerAnalyzer()])
                .GetAnalyzerDiagnosticsAsync().GetAwaiter().GetResult();
        }

        /// <summary>Diagnostics reported by the analyzer (TQKASP0xx).</summary>
        public ImmutableArray<Diagnostic> AnalyzerDiagnostics { get; }

        /// <summary>Warnings and errors of the input itself (must be empty: a test source that does not compile proves nothing).</summary>
        public ImmutableArray<Diagnostic> CompilationDiagnostics { get; }

        public string Describe() => string.Join(Environment.NewLine, AnalyzerDiagnostics.Concat(CompilationDiagnostics).Select(x => x.ToString()));
    }
}
