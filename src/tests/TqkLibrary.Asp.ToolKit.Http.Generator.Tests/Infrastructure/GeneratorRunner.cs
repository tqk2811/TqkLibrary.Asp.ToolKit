using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using System.Collections.Immutable;

namespace TqkLibrary.Asp.ToolKit.Http.Generator.Tests.Infrastructure
{
    /// <summary>Runs <see cref="ApiClientGenerator"/> on a source text referencing the real Http / Contracts assemblies.</summary>
    public sealed class GeneratorRunner
    {
        static readonly ImmutableArray<MetadataReference> References = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
            .Split(Path.PathSeparator)
            .Where(x => x.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
            .Select(x => (MetadataReference)MetadataReference.CreateFromFile(x))
            .ToImmutableArray();

        public const string FilePath = "Input.cs";

        public GeneratorRunner(string source)
        {
            CSharpParseOptions parseOptions = new(LanguageVersion.CSharp12);
            CSharpCompilation compilation = CSharpCompilation.Create(
                "GeneratorInput",
                [CSharpSyntaxTree.ParseText(source, parseOptions, path: FilePath)],
                References,
                new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));
            GeneratorDriver driver = CSharpGeneratorDriver.Create([new ApiClientGenerator().AsSourceGenerator()], parseOptions: parseOptions)
                .RunGeneratorsAndUpdateCompilation(compilation, out Compilation output, out ImmutableArray<Diagnostic> generatorDiagnostics);
            GeneratorDiagnostics = generatorDiagnostics;
            CompilationDiagnostics = output.GetDiagnostics().Where(x => x.Severity >= DiagnosticSeverity.Warning).ToImmutableArray();
            GeneratedSources = driver.GetRunResult().Results.SelectMany(x => x.GeneratedSources).Select(x => x.SourceText.ToString()).ToImmutableArray();
        }

        /// <summary>Diagnostics reported by the generator (TQKHTTP0xx).</summary>
        public ImmutableArray<Diagnostic> GeneratorDiagnostics { get; }

        /// <summary>Warnings and errors of the input compilation plus the generated code.</summary>
        public ImmutableArray<Diagnostic> CompilationDiagnostics { get; }

        public ImmutableArray<string> GeneratedSources { get; }

        public string Describe() => string.Join(Environment.NewLine, GeneratorDiagnostics.Concat(CompilationDiagnostics).Select(x => x.ToString()))
            + Environment.NewLine + string.Join(Environment.NewLine, GeneratedSources);
    }
}
