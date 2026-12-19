using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using TqkLibrary.Asp.ToolKit.Http.Generator.Helpers;
using TqkLibrary.Asp.ToolKit.Http.Generator.Models;

namespace TqkLibrary.Asp.ToolKit.Http.Generator
{
    /// <summary>
    /// Implements the contract interfaces named by <c>[GenerateApiClient(typeof(IXxx))]</c> on a partial
    /// <c>BaseApi</c> class and generates its <c>XxxRequests</c> factory class.
    /// </summary>
    [Generator(LanguageNames.CSharp)]
    public sealed class ApiClientGenerator : IIncrementalGenerator
    {
        internal const string AttributeName = "TqkLibrary.Asp.ToolKit.Http.Attributes.GenerateApiClientAttribute";
        const string BaseApiName = "TqkLibrary.Asp.ToolKit.Http.BaseApi";

        public void Initialize(IncrementalGeneratorInitializationContext context)
        {
            IncrementalValuesProvider<GenerationResult> results = context.SyntaxProvider.ForAttributeWithMetadataName(
                AttributeName,
                static (node, _) => node is ClassDeclarationSyntax,
                static (ctx, ct) => Transform(ctx, ct));

            context.RegisterSourceOutput(results, static (spc, result) =>
            {
                foreach (DiagnosticInfo diagnostic in result.Diagnostics) spc.ReportDiagnostic(diagnostic.ToDiagnostic());
                if (result.Source is not null) spc.AddSource(result.HintName, result.Source);
            });
        }

        static GenerationResult Transform(GeneratorAttributeSyntaxContext context, CancellationToken cancellationToken)
        {
            INamedTypeSymbol clientClass = (INamedTypeSymbol)context.TargetSymbol;
            ClassDeclarationSyntax declaration = (ClassDeclarationSyntax)context.TargetNode;
            Location classLocation = declaration.Identifier.GetLocation();
            string hintName = HintName(clientClass);
            List<DiagnosticInfo> diagnostics = new();

            if (!declaration.Modifiers.Any(x => x.Text == "partial"))
                diagnostics.Add(DiagnosticInfo.Create(GeneratorDiagnostics.NotPartial, classLocation, clientClass.Name));
            if (clientClass.ContainingType is not null || clientClass.IsGenericType)
                diagnostics.Add(DiagnosticInfo.Create(GeneratorDiagnostics.NestedOrGeneric, classLocation, clientClass.Name));
            bool isBaseApi = false;
            for (INamedTypeSymbol? t = clientClass.BaseType; t is not null && !isBaseApi; t = t.BaseType)
                isBaseApi = BindingRules.FullName(t) == BaseApiName;
            if (!isBaseApi)
                diagnostics.Add(DiagnosticInfo.Create(GeneratorDiagnostics.NotBaseApi, classLocation, clientClass.Name));

            List<string> contracts = new();
            List<OperationModel> operations = new();
            HashSet<string> signatures = new();
            foreach (AttributeData attribute in context.Attributes)
            {
                cancellationToken.ThrowIfCancellationRequested();
                Location attributeLocation = attribute.ApplicationSyntaxReference?.GetSyntax(cancellationToken).GetLocation() ?? classLocation;
                if (attribute.ConstructorArguments.Length != 1 || attribute.ConstructorArguments[0].Value is not INamedTypeSymbol contract)
                    continue; // typeof missing or unresolved: the compiler already reports it
                if (contract.TypeKind != TypeKind.Interface || contract.IsUnboundGenericType)
                {
                    diagnostics.Add(DiagnosticInfo.Create(GeneratorDiagnostics.NotInterface, attributeLocation, contract.ToDisplayString()));
                    continue;
                }
                contracts.Add(ContractReader.TypeName(contract));
                ContractReader reader = new(clientClass, attributeLocation, diagnostics);
                foreach (OperationModel operation in reader.Read(contract))
                    if (signatures.Add(operation.Signature)) operations.Add(operation);
            }

            if (diagnostics.Count > 0 || contracts.Count == 0)
                return new GenerationResult(hintName, null, new EquatableArray<DiagnosticInfo>(diagnostics));

            string? ns = clientClass.ContainingNamespace.IsGlobalNamespace ? null : clientClass.ContainingNamespace.ToDisplayString();
            string accessibility = clientClass.DeclaredAccessibility == Accessibility.Public ? "public" : "internal";
            string source = new ClientEmitter(ns, clientClass.Name, accessibility, contracts.Distinct().ToList(), operations).Emit();
            return new GenerationResult(hintName, source, new EquatableArray<DiagnosticInfo>(diagnostics));
        }

        static string HintName(INamedTypeSymbol type)
        {
            StringBuilder sb = new();
            foreach (char c in type.ToDisplayString())
                sb.Append(char.IsLetterOrDigit(c) || c == '.' || c == '_' ? c : '_');
            return sb.Append(".ApiClient.g.cs").ToString();
        }
    }
}
