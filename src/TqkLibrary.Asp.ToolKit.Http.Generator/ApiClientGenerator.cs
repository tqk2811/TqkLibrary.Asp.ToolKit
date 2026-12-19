using System;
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

        // Members of the generated batch's base classes (BatchBuilder, object): a batch method cannot use these names.
        static readonly HashSet<string> BatchBuilderMembers = new(StringComparer.Ordinal)
        {
            "Add", "SendAsync", "Count", "ContinueOnError", "MaxBufferedPartSize", "MaxDrainBytes", "Api",
            "Equals", "GetHashCode", "ToString", "GetType", "MemberwiseClone", "Finalize",
        };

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
            // [GenerateApiClient] on several partial declarations: this runs once per declaration, but one class gets
            // one source. The first declaration (in syntax order) that carries the attribute generates for all of them.
            List<AttributeData> attributes = clientClass.GetAttributes()
                .Where(x => x.AttributeClass?.ToDisplayString() == AttributeName && x.ApplicationSyntaxReference is not null)
                .ToList();
            SyntaxReference? owner = attributes
                .Select(x => x.ApplicationSyntaxReference!)
                .OrderBy(x => x.SyntaxTree.FilePath, StringComparer.Ordinal).ThenBy(x => x.Span.Start)
                .FirstOrDefault();
            if (owner is not null && (owner.SyntaxTree != declaration.SyntaxTree || !declaration.Span.Contains(owner.Span)))
                return new GenerationResult(HintName(clientClass), null, new EquatableArray<DiagnosticInfo>(new List<DiagnosticInfo>()));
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
            Dictionary<string, OperationModel> signatures = new();
            Dictionary<string, OperationModel> requestNames = new();
            foreach (AttributeData attribute in attributes)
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
                {
                    if (signatures.TryGetValue(operation.Signature, out OperationModel? same))
                    {
                        // The same method from two interfaces is implemented once, so both must describe the same call.
                        if (same.HttpMethod != operation.HttpMethod || same.RouteTemplate != operation.RouteTemplate)
                            diagnostics.Add(DiagnosticInfo.Create(GeneratorDiagnostics.ConflictingDuplicate, attributeLocation, operation.MethodName,
                                $"{same.HttpMethod} {same.RouteTemplate}", $"{operation.HttpMethod} {operation.RouteTemplate}"));
                        continue;
                    }
                    signatures.Add(operation.Signature, operation);
                    string requestKey = operation.RequestName + "(" + string.Join(",", operation.Parameters.Where(x => !x.IsCancellationToken).Select(x => x.TypeName)) + ")";
                    if (requestNames.TryGetValue(requestKey, out OperationModel? clash))
                    {
                        diagnostics.Add(DiagnosticInfo.Create(GeneratorDiagnostics.RequestNameClash, attributeLocation, clash.MethodName, operation.MethodName, operation.RequestName.TrimStart('@')));
                        continue;
                    }
                    requestNames.Add(requestKey, operation);
                    if (BatchBuilderMembers.Contains(operation.RequestName))
                    {
                        diagnostics.Add(DiagnosticInfo.Create(GeneratorDiagnostics.BatchMethodNameTaken, attributeLocation, operation.MethodName, operation.RequestName));
                        operations.Add(operation with { SkipBatchMethod = true });
                    }
                    else operations.Add(operation);
                }
            }
            bool batchTaken = clientClass.GetMembers("Batch").Any(x => !x.IsImplicitlyDeclared);
            if (batchTaken)
                diagnostics.Add(DiagnosticInfo.Create(GeneratorDiagnostics.BatchMemberTaken, classLocation, clientClass.Name));

            if (diagnostics.Any(x => GeneratorDiagnostics.All.First(d => d.Id == x.Id).DefaultSeverity == DiagnosticSeverity.Error) || contracts.Count == 0)
                return new GenerationResult(hintName, null, new EquatableArray<DiagnosticInfo>(diagnostics));

            string? ns = clientClass.ContainingNamespace.IsGlobalNamespace ? null : clientClass.ContainingNamespace.ToDisplayString();
            string accessibility = clientClass.DeclaredAccessibility == Accessibility.Public ? "public" : "internal";
            string source = new ClientEmitter(ns, clientClass.Name, accessibility, contracts.Distinct().ToList(), operations, emitBatchAccessor: !batchTaken).Emit();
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
