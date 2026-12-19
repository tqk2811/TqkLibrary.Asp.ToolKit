using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Threading;
using TqkLibrary.Asp.ToolKit.Http.Generator.Enums;
using TqkLibrary.Asp.ToolKit.Http.Generator.Helpers;
using TqkLibrary.Asp.ToolKit.Http.Generator.Models;

namespace TqkLibrary.Asp.ToolKit.Http.AspNetCore.Analyzers
{
    /// <summary>
    /// Reports controllers whose own routing contradicts the contract interfaces they implement (same rules as the
    /// startup check of <c>ApiContractApplicationModelProvider</c>). Repeating the contract is allowed. Contract rule
    /// violations of the interface itself are the generator's / <c>ApiContractReader</c>'s job and are skipped here.
    /// </summary>
    [DiagnosticAnalyzer(LanguageNames.CSharp)]
    public sealed class ContractControllerAnalyzer : DiagnosticAnalyzer
    {
        const string ContractsNamespace = "TqkLibrary.Asp.ToolKit.Contracts.Attributes";
        const string MvcNamespace = "Microsoft.AspNetCore.Mvc";

        static readonly Dictionary<string, string> ContractHttpMethods = new(StringComparer.Ordinal)
        {
            ["ApiGetAttribute"] = "GET",
            ["ApiPostAttribute"] = "POST",
            ["ApiPutAttribute"] = "PUT",
            ["ApiPatchAttribute"] = "PATCH",
            ["ApiDeleteAttribute"] = "DELETE",
        };

        static readonly Dictionary<string, ParameterSource> ContractBindings = new(StringComparer.Ordinal)
        {
            ["ApiFromRouteAttribute"] = ParameterSource.Route,
            ["ApiFromQueryAttribute"] = ParameterSource.Query,
            ["ApiFromBodyAttribute"] = ParameterSource.Body,
            ["ApiFromHeaderAttribute"] = ParameterSource.Header,
        };

        static readonly Dictionary<string, string> MvcHttpMethods = new(StringComparer.Ordinal)
        {
            ["HttpGetAttribute"] = "GET",
            ["HttpPostAttribute"] = "POST",
            ["HttpPutAttribute"] = "PUT",
            ["HttpPatchAttribute"] = "PATCH",
            ["HttpDeleteAttribute"] = "DELETE",
            ["HttpHeadAttribute"] = "HEAD",
            ["HttpOptionsAttribute"] = "OPTIONS",
        };

        static readonly Dictionary<string, string> MvcBindings = new(StringComparer.Ordinal)
        {
            ["FromRouteAttribute"] = nameof(ParameterSource.Route),
            ["FromQueryAttribute"] = nameof(ParameterSource.Query),
            ["FromBodyAttribute"] = nameof(ParameterSource.Body),
            ["FromHeaderAttribute"] = nameof(ParameterSource.Header),
            ["FromFormAttribute"] = "Form",
            ["FromServicesAttribute"] = "Services",
        };

        public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } = ImmutableArray.Create(
            AnalyzerDiagnostics.ControllerRoute,
            AnalyzerDiagnostics.ActionRoute,
            AnalyzerDiagnostics.HttpMethod,
            AnalyzerDiagnostics.BindingSource,
            AnalyzerDiagnostics.BindingName,
            AnalyzerDiagnostics.SuccessStatus);

        public override void Initialize(AnalysisContext context)
        {
            context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
            context.EnableConcurrentExecution();
            context.RegisterSymbolAction(AnalyzeType, SymbolKind.NamedType);
        }

        static void AnalyzeType(SymbolAnalysisContext context)
        {
            if (context.Symbol is not INamedTypeSymbol type || !IsController(type)) return;
            List<INamedTypeSymbol> contracts = type.AllInterfaces.Where(IsContract).ToList();
            if (contracts.Count == 0) return;

            // MVC reads controller attributes with inherit: true.
            List<AttributeData> controllerRoutes = new();
            for (INamedTypeSymbol? t = type; t is not null; t = t.BaseType)
                controllerRoutes.AddRange(t.GetAttributes().Where(x => IsMvc(x.AttributeClass, "RouteAttribute")));
            string? controllerTemplate = controllerRoutes.Select(StringArgument).FirstOrDefault(x => x is not null);

            foreach (INamedTypeSymbol contract in contracts)
            {
                string? prefix = contract.GetAttributes()
                    .Where(x => IsContractAttribute(x.AttributeClass, "ApiRouteAttribute"))
                    .Select(StringArgument)
                    .FirstOrDefault();
                string expectedPrefix = (prefix ?? string.Empty).Trim('/');
                foreach (AttributeData route in controllerRoutes)
                {
                    string? template = StringArgument(route);
                    if (template is not null && !SameTemplate(template, expectedPrefix))
                        Report(context, AnalyzerDiagnostics.ControllerRoute, route, type, null,
                            type.Name, contract.Name, template, expectedPrefix.Length == 0 ? "(none)" : expectedPrefix);
                }

                foreach (IMethodSymbol method in contract.GetMembers().OfType<IMethodSymbol>())
                {
                    if (method is { MethodKind: MethodKind.Ordinary, IsAbstract: true, IsStatic: false, IsGenericMethod: false })
                        AnalyzeAction(context, type, contract, prefix, method, controllerTemplate);
                }
            }
        }

        static void AnalyzeAction(SymbolAnalysisContext context, INamedTypeSymbol type, INamedTypeSymbol contract, string? prefix, IMethodSymbol method, string? controllerTemplate)
        {
            CancellationToken ct = context.CancellationToken;
            List<AttributeData> http = method.GetAttributes().Where(x => InheritsContractAttribute(x.AttributeClass, "ApiHttpMethodAttribute")).ToList();
            if (http.Count != 1 || !ContractHttpMethods.TryGetValue(http[0].AttributeClass!.Name, out string? httpMethod)
                || !IsContractAttribute(http[0].AttributeClass, http[0].AttributeClass!.Name))
                return;
            string template = RouteTemplate.Combine(prefix, StringArgument(http[0]));
            List<string> routeNames;
            try
            {
                routeNames = RouteTemplate.Parse(template).Where(x => x.Name is not null).Select(x => x.Name!).ToList();
            }
            catch (FormatException)
            {
                return;
            }

            if (type.FindImplementationForInterfaceMember(method) is not IMethodSymbol action
                || action.MethodKind != MethodKind.Ordinary || action.IsStatic || action.DeclaredAccessibility != Accessibility.Public)
                return; // explicit implementation or not public: not an MVC action
            List<AttributeData> actionAttributes = InheritedAttributes(action);
            if (actionAttributes.Any(x => IsMvc(x.AttributeClass, "NonActionAttribute"))) return;

            string where = $"{type.Name}.{action.Name}";
            string member = $"{contract.Name}.{method.Name}";

            foreach (AttributeData attribute in actionAttributes)
            {
                INamedTypeSymbol? attributeClass = attribute.AttributeClass;
                if (attributeClass is null || attributeClass.ContainingNamespace?.ToDisplayString() != MvcNamespace) continue;
                string? ownTemplate = null;
                List<string> ownMethods = new();
                if (attributeClass.Name == "RouteAttribute")
                {
                    ownTemplate = StringArgument(attribute);
                }
                else if (MvcHttpMethods.TryGetValue(attributeClass.Name, out string? m))
                {
                    ownTemplate = StringArgument(attribute);
                    ownMethods.Add(m);
                }
                else if (attributeClass.Name == "AcceptVerbsAttribute")
                {
                    foreach (TypedConstant argument in attribute.ConstructorArguments)
                    {
                        if (argument.Kind == TypedConstantKind.Array) ownMethods.AddRange(argument.Values.Select(x => x.Value as string).OfType<string>());
                        else if (argument.Value is string verb) ownMethods.Add(verb);
                    }
                    ownTemplate = attribute.NamedArguments.Where(x => x.Key == "Route").Select(x => x.Value.Value as string).FirstOrDefault();
                }
                else continue;

                if (ownTemplate is not null)
                {
                    string own = RouteTemplate.Combine(controllerTemplate, ownTemplate);
                    if (!SameTemplate(own, template))
                        Report(context, AnalyzerDiagnostics.ActionRoute, attribute, type, action, where, member, own, template);
                }
                if (ownMethods.Any(x => !string.Equals(x, httpMethod, StringComparison.OrdinalIgnoreCase)))
                    Report(context, AnalyzerDiagnostics.HttpMethod, attribute, type, action, where, member, string.Join(",", ownMethods.Select(x => x.ToUpperInvariant())), httpMethod);
            }

            int status = method.GetAttributes()
                .Where(x => IsContractAttribute(x.AttributeClass, "ApiStatusCodeAttribute"))
                .Select(x => x.ConstructorArguments.Length > 0 && x.ConstructorArguments[0].Value is int code ? code : 200)
                .DefaultIfEmpty(200)
                .First();
            foreach (AttributeData attribute in actionAttributes.Where(x => IsMvc(x.AttributeClass?.OriginalDefinition, "ProducesResponseTypeAttribute")))
            {
                int? code = attribute.ConstructorArguments.Where(x => x.Value is int).Select(x => (int?)x.Value).FirstOrDefault();
                if (code is >= 200 and <= 299 && code != status)
                    Report(context, AnalyzerDiagnostics.SuccessStatus, attribute, type, action, where, member, code.Value.ToString(), status.ToString());
            }

            for (int i = 0; i < method.Parameters.Length && i < action.Parameters.Length; i++)
            {
                ct.ThrowIfCancellationRequested();
                IParameterSymbol contractParameter = method.Parameters[i];
                IParameterSymbol actionParameter = action.Parameters[i];
                AttributeData? binding = contractParameter.GetAttributes().FirstOrDefault(x => x.AttributeClass is not null
                    && ContractBindings.ContainsKey(x.AttributeClass.Name) && IsContractAttribute(x.AttributeClass, x.AttributeClass.Name));
                ParameterSource source;
                string name = contractParameter.Name;
                if (binding is not null)
                {
                    source = ContractBindings[binding.AttributeClass!.Name];
                    name = StringArgument(binding) ?? contractParameter.Name;
                }
                else
                {
                    source = BindingRules.ResolveDefault(contractParameter.Name, contractParameter.Type, httpMethod, routeNames);
                }
                if (source == ParameterSource.Ignored) continue;

                foreach (AttributeData attribute in actionParameter.GetAttributes())
                {
                    if (!IsMvcBinding(attribute.AttributeClass, out string? ownSource)) continue;
                    if (ownSource != source.ToString())
                    {
                        Report(context, AnalyzerDiagnostics.BindingSource, attribute, type, actionParameter, where, member, actionParameter.Name, ownSource!, source.ToString());
                        continue;
                    }
                    string? ownName = attribute.NamedArguments.Where(x => x.Key == "Name").Select(x => x.Value.Value as string).FirstOrDefault();
                    if (source != ParameterSource.Body && ownName is not null && !string.Equals(ownName, name, StringComparison.OrdinalIgnoreCase))
                        Report(context, AnalyzerDiagnostics.BindingName, attribute, type, actionParameter, where, member, actionParameter.Name, ownName, name);
                }
            }
        }

        /// <summary>Same discovery as MVC's <c>ControllerFeatureProvider</c>, minus the assembly part.</summary>
        static bool IsController(INamedTypeSymbol type)
        {
            if (type.TypeKind != TypeKind.Class || type.IsAbstract || type.IsStatic || type.IsGenericType
                || type.DeclaredAccessibility != Accessibility.Public)
                return false;
            for (ISymbol? container = type.ContainingType; container is not null; container = container.ContainingType)
                if (container.DeclaredAccessibility != Accessibility.Public) return false;
            if (type.GetAttributes().Any(x => IsMvc(x.AttributeClass, "NonControllerAttribute"))) return false;
            if (type.Name.EndsWith("Controller", StringComparison.OrdinalIgnoreCase)) return true;
            for (INamedTypeSymbol? t = type; t is not null; t = t.BaseType)
            {
                foreach (AttributeData attribute in t.GetAttributes())
                {
                    if (IsMvc(attribute.AttributeClass, "NonControllerAttribute")) return false;
                    if (IsMvc(attribute.AttributeClass, "ControllerAttribute")) return true;
                }
            }
            return false;
        }

        static bool IsContract(INamedTypeSymbol type)
            => type.GetAttributes().Any(x => IsContractAttribute(x.AttributeClass, "ApiRouteAttribute"))
            || type.GetMembers().OfType<IMethodSymbol>().Any(m => m.GetAttributes().Any(x => InheritsContractAttribute(x.AttributeClass, "ApiHttpMethodAttribute")));

        /// <summary>Attributes of the method and of the methods it overrides (MVC reads them with inherit: true).</summary>
        static List<AttributeData> InheritedAttributes(IMethodSymbol method)
        {
            List<AttributeData> attributes = new();
            for (IMethodSymbol? m = method; m is not null; m = m.OverriddenMethod)
                attributes.AddRange(m.GetAttributes());
            return attributes;
        }

        static bool IsMvcBinding(INamedTypeSymbol? type, out string? source)
        {
            source = null;
            if (type is null) return false;
            if (type.Name == "FromKeyedServicesAttribute" && type.ContainingNamespace?.ToDisplayString() == "Microsoft.Extensions.DependencyInjection")
            {
                source = "Services";
                return true;
            }
            return type.ContainingNamespace?.ToDisplayString() == MvcNamespace && MvcBindings.TryGetValue(type.Name, out source);
        }

        static bool SameTemplate(string a, string b) => string.Equals(a.Trim('/'), b.Trim('/'), StringComparison.OrdinalIgnoreCase);

        static string? StringArgument(AttributeData attribute)
            => attribute.ConstructorArguments.Length > 0 && attribute.ConstructorArguments[0].Kind == TypedConstantKind.Primitive
                ? attribute.ConstructorArguments[0].Value as string
                : null;

        static bool IsMvc(INamedTypeSymbol? type, string name)
            => type is not null && type.Name == name && type.ContainingNamespace?.ToDisplayString() == MvcNamespace;

        static bool IsContractAttribute(INamedTypeSymbol? type, string name)
            => type is not null && type.Name == name && type.ContainingNamespace?.ToDisplayString() == ContractsNamespace;

        static bool InheritsContractAttribute(INamedTypeSymbol? type, string baseName)
        {
            for (INamedTypeSymbol? t = type; t is not null; t = t.BaseType)
                if (IsContractAttribute(t, baseName)) return true;
            return false;
        }

        /// <summary>On the attribute when it is in source, else on the symbol, else on the controller.</summary>
        static void Report(SymbolAnalysisContext context, DiagnosticDescriptor descriptor, AttributeData attribute, INamedTypeSymbol type, ISymbol? symbol, params string[] arguments)
        {
            Location? location = attribute.ApplicationSyntaxReference?.GetSyntax(context.CancellationToken).GetLocation();
            if (location is null || !location.IsInSource || !context.Compilation.ContainsSyntaxTree(location.SourceTree!))
                location = symbol?.Locations.FirstOrDefault(x => x.IsInSource && context.Compilation.ContainsSyntaxTree(x.SourceTree!))
                    ?? type.Locations.FirstOrDefault(x => x.IsInSource)
                    ?? Location.None;
            context.ReportDiagnostic(Diagnostic.Create(descriptor, location, arguments));
        }
    }
}
