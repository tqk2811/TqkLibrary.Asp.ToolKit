using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using System;
using System.Collections.Generic;
using System.Linq;
using TqkLibrary.Asp.ToolKit.Http.Generator.Enums;
using TqkLibrary.Asp.ToolKit.Http.Generator.Models;

namespace TqkLibrary.Asp.ToolKit.Http.Generator.Helpers
{
    /// <summary>
    /// Re-implementation of <c>TqkLibrary.Asp.ToolKit.Contracts.Helpers.ApiContractReader</c> on Roslyn symbols: the
    /// rules (and their order) must stay the same; a broken rule becomes a diagnostic instead of an exception.
    /// Unlike the runtime reader, the methods of inherited interfaces are read too (each with its own prefix), since
    /// the generated class has to implement them.
    /// </summary>
    internal sealed class ContractReader
    {
        const string AttributesNamespace = "TqkLibrary.Asp.ToolKit.Contracts.Attributes";

        static readonly SymbolDisplayFormat TypeFormat = SymbolDisplayFormat.FullyQualifiedFormat
            .AddMiscellaneousOptions(SymbolDisplayMiscellaneousOptions.IncludeNullableReferenceTypeModifier);

        static readonly Dictionary<string, string> HttpMethods = new(StringComparer.Ordinal)
        {
            ["ApiGetAttribute"] = "GET",
            ["ApiPostAttribute"] = "POST",
            ["ApiPutAttribute"] = "PUT",
            ["ApiPatchAttribute"] = "PATCH",
            ["ApiDeleteAttribute"] = "DELETE",
        };

        static readonly Dictionary<string, ParameterSource> BindingSources = new(StringComparer.Ordinal)
        {
            ["ApiFromRouteAttribute"] = ParameterSource.Route,
            ["ApiFromQueryAttribute"] = ParameterSource.Query,
            ["ApiFromBodyAttribute"] = ParameterSource.Body,
            ["ApiFromHeaderAttribute"] = ParameterSource.Header,
        };

        readonly INamedTypeSymbol _clientClass;
        readonly Location? _fallbackLocation;
        readonly List<DiagnosticInfo> _diagnostics;

        public ContractReader(INamedTypeSymbol clientClass, Location? fallbackLocation, List<DiagnosticInfo> diagnostics)
        {
            _clientClass = clientClass;
            _fallbackLocation = fallbackLocation;
            _diagnostics = diagnostics;
        }

        public static string TypeName(ITypeSymbol type) => type.ToDisplayString(TypeFormat);

        /// <summary>Operations of <paramref name="contract"/> and of the interfaces it inherits.</summary>
        public List<OperationModel> Read(INamedTypeSymbol contract)
        {
            List<OperationModel> operations = new();
            foreach (INamedTypeSymbol type in new[] { contract }.Concat(contract.AllInterfaces))
            {
                string? prefix = type.GetAttributes()
                    .Where(x => IsContractAttribute(x.AttributeClass, "ApiRouteAttribute"))
                    .Select(x => x.ConstructorArguments.Length > 0 ? x.ConstructorArguments[0].Value as string : null)
                    .FirstOrDefault();
                foreach (ISymbol member in type.GetMembers())
                {
                    if (member is IMethodSymbol { MethodKind: MethodKind.Ordinary, IsAbstract: true, IsStatic: false, IsGenericMethod: false } method)
                    {
                        OperationModel? operation = ReadOperation(type, prefix, method);
                        if (operation is not null) operations.Add(operation);
                    }
                    else if (member is IMethodSymbol { MethodKind: MethodKind.PropertyGet or MethodKind.PropertySet or MethodKind.EventAdd or MethodKind.EventRemove or MethodKind.EventRaise })
                    {
                        // reported once on the property/event itself
                    }
                    else if (member is IMethodSymbol or IPropertySymbol or IEventSymbol)
                    {
                        Report(GeneratorDiagnostics.UnsupportedMember, member, $"{type.Name}.{member.Name}");
                    }
                }
            }
            return operations;
        }

        OperationModel? ReadOperation(INamedTypeSymbol contract, string? prefix, IMethodSymbol method)
        {
            string where = $"{contract.Name}.{method.Name}";
            List<AttributeData> httpAttributes = method.GetAttributes()
                .Where(x => InheritsContractAttribute(x.AttributeClass, "ApiHttpMethodAttribute"))
                .ToList();
            if (httpAttributes.Count != 1)
            {
                Report(GeneratorDiagnostics.NoHttpMethod, method, where);
                return null;
            }
            AttributeData httpAttribute = httpAttributes[0];
            if (!HttpMethods.TryGetValue(httpAttribute.AttributeClass!.Name, out string? httpMethod) || !IsContractAttribute(httpAttribute.AttributeClass, httpAttribute.AttributeClass.Name))
            {
                Report(GeneratorDiagnostics.UnknownHttpMethod, method, where, httpAttribute.AttributeClass.Name);
                return null;
            }
            string? methodTemplate = httpAttribute.ConstructorArguments.Length > 0 ? httpAttribute.ConstructorArguments[0].Value as string : null;

            ResultKind kind;
            ITypeSymbol? resultType = null;
            ITypeSymbol returnType = method.ReturnType;
            if (BindingRules.FullName(returnType) == "System.Threading.Tasks.Task") kind = ResultKind.Void;
            else if (returnType is INamedTypeSymbol { IsGenericType: true } namedReturn
                && BindingRules.FullName(namedReturn.OriginalDefinition) == "System.Threading.Tasks.Task`1")
            {
                resultType = namedReturn.TypeArguments[0];
                kind = BindingRules.IsStream(resultType) ? ResultKind.Stream : ResultKind.Json;
            }
            else
            {
                Report(GeneratorDiagnostics.BadReturnType, method, where);
                return null;
            }

            string template = RouteTemplate.Combine(prefix, methodTemplate);
            List<RouteSegment> route;
            try
            {
                route = RouteTemplate.Parse(template);
            }
            catch (FormatException ex)
            {
                Report(GeneratorDiagnostics.BadRouteTemplate, method, where, template, ex.Message);
                return null;
            }
            List<string> routeNames = route.Where(x => x.Name is not null).Select(x => x.Name!).ToList();

            bool failed = false;
            List<(ParameterModel Model, IParameterSymbol Symbol)> parameters = new();
            foreach (IParameterSymbol parameter in method.Parameters)
            {
                if (parameter.RefKind != RefKind.None)
                {
                    Report(GeneratorDiagnostics.RefParameter, parameter, where, parameter.Name);
                    failed = true;
                    continue;
                }
                AttributeData? binding = parameter.GetAttributes().FirstOrDefault(x => InheritsContractAttribute(x.AttributeClass, "ApiBindingAttribute"));
                ParameterSource source;
                string? bindingName = null;
                if (binding is not null && BindingSources.TryGetValue(binding.AttributeClass!.Name, out ParameterSource explicitSource))
                {
                    source = explicitSource;
                    bindingName = binding.ConstructorArguments.Length > 0 ? binding.ConstructorArguments[0].Value as string : null;
                }
                else
                {
                    source = BindingRules.ResolveDefault(parameter.Name, parameter.Type, httpMethod, routeNames);
                }
                parameters.Add((new ParameterModel(
                    Identifier(parameter.Name),
                    TypeName(parameter.Type),
                    bindingName ?? parameter.Name,
                    source,
                    BindingRules.IsCancellationToken(parameter.Type),
                    BindingRules.IsStream(parameter.Type),
                    parameter.IsParams,
                    DefaultValue(parameter)), parameter));
            }
            if (failed) return null;

            List<ParameterModel> bodies = parameters.Where(x => x.Model.Source == ParameterSource.Body).Select(x => x.Model).ToList();
            if (bodies.Count > 1) { Report(GeneratorDiagnostics.TwoBodies, method, where); return null; }
            if (bodies.Count == 1 && httpMethod == "GET") { Report(GeneratorDiagnostics.BodyOnGet, method, where); return null; }
            foreach (ParameterModel routeParameter in parameters.Select(x => x.Model).Where(x => x.Source == ParameterSource.Route))
            {
                if (!routeNames.Contains(routeParameter.WireName, StringComparer.OrdinalIgnoreCase))
                {
                    Report(GeneratorDiagnostics.UnknownRouteParameter, method, where, routeParameter.WireName, template);
                    return null;
                }
            }
            foreach (string routeName in routeNames)
            {
                if (!parameters.Any(x => x.Model.Source == ParameterSource.Route && string.Equals(x.Model.WireName, routeName, StringComparison.OrdinalIgnoreCase)))
                {
                    Report(GeneratorDiagnostics.UnboundRouteParameter, method, where, routeName, template);
                    return null;
                }
            }

            // Limits of the generated client (the runtime reader accepts these).
            if (kind == ResultKind.Stream && !BindingRules.IsExactStream(resultType!))
            {
                Report(GeneratorDiagnostics.StreamSubtype, method, where);
                return null;
            }
            foreach ((ParameterModel model, IParameterSymbol symbol) in parameters)
            {
                if (model.Source is ParameterSource.Query or ParameterSource.Header or ParameterSource.Route
                    && !model.IsCancellationToken
                    && !BindingRules.IsSimpleOrSimpleCollection(symbol.Type))
                {
                    Report(GeneratorDiagnostics.ComplexValue, symbol, where, symbol.Name, model.Source.ToString().ToLowerInvariant(), symbol.Type.ToDisplayString());
                    failed = true;
                }
            }
            if (failed) return null;

            return new OperationModel(
                Identifier(method.Name),
                Identifier(RequestName(method.Name)),
                method.Name + "(" + string.Join(",", parameters.Select(x => x.Symbol.Type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat))) + ")",
                TypeName(contract),
                TypeName(returnType),
                kind,
                resultType is null ? null : TypeName(resultType),
                httpMethod,
                template,
                new EquatableArray<RouteSegment>(route),
                new EquatableArray<ParameterModel>(parameters.Select(x => x.Model)),
                IsImplementedByUser(method));
        }

        /// <summary>
        /// The client class (or a base class) already has a public instance method with the same name and parameter
        /// types, or implements the contract method explicitly (<c>Task&lt;T&gt; IContract.GetAsync(...)</c>).
        /// </summary>
        bool IsImplementedByUser(IMethodSymbol method)
        {
            // Explicit implementation: the interface list comes from the generated part, which is not compiled yet,
            // so Roslyn may not have bound it to the interface: match the name, the interface and the parameter types.
            foreach (IMethodSymbol candidate in _clientClass.GetMembers().OfType<IMethodSymbol>())
            {
                if (candidate.MethodKind != MethodKind.ExplicitInterfaceImplementation && !candidate.ExplicitInterfaceImplementations.Any()) continue;
                bool bound = candidate.ExplicitInterfaceImplementations.Any(x => SymbolEqualityComparer.Default.Equals(x.OriginalDefinition, method.OriginalDefinition));
                bool named = candidate.Name == method.ContainingType.ToDisplayString() + "." + method.Name
                    || candidate.Name.EndsWith("." + method.ContainingType.Name + "." + method.Name, StringComparison.Ordinal)
                    || candidate.Name == method.ContainingType.Name + "." + method.Name;
                if ((bound || named) && SameParameters(candidate, method)) return true;
            }
            for (INamedTypeSymbol? type = _clientClass; type is not null; type = type.BaseType)
            {
                foreach (IMethodSymbol candidate in type.GetMembers(method.Name).OfType<IMethodSymbol>())
                {
                    if (candidate.IsStatic) continue;
                    if (!ReferenceEquals(type, _clientClass) && candidate.DeclaredAccessibility != Accessibility.Public) continue;
                    if (SameParameters(candidate, method)) return true;
                }
            }
            return false;
        }

        static bool SameParameters(IMethodSymbol a, IMethodSymbol b)
        {
            if (a.Parameters.Length != b.Parameters.Length) return false;
            for (int i = 0; i < a.Parameters.Length; i++)
                if (!SymbolEqualityComparer.Default.Equals(a.Parameters[i].Type, b.Parameters[i].Type)) return false;
            return true;
        }

        static string RequestName(string methodName)
            => methodName.Length > 5 && methodName.EndsWith("Async", StringComparison.Ordinal)
                ? methodName.Substring(0, methodName.Length - 5)
                : methodName;

        public static string Identifier(string name)
            => SyntaxFacts.GetKeywordKind(name) != SyntaxKind.None || SyntaxFacts.GetContextualKeywordKind(name) == SyntaxKind.AwaitKeyword
                ? "@" + name
                : name;

        static string? DefaultValue(IParameterSymbol parameter)
        {
            if (!parameter.HasExplicitDefaultValue) return null;
            object? value = parameter.ExplicitDefaultValue;
            if (value is null) return "default";
            if (value is string s) return SymbolDisplay.FormatLiteral(s, true);
            if (value is char c) return SymbolDisplay.FormatLiteral(c, true);
            if (value is bool b) return b ? "true" : "false";
            // FormatPrimitive gives "NaN", "Infinity"... which are not C# literals, and a decimal needs its suffix.
            if (value is double d)
            {
                if (double.IsNaN(d)) return "double.NaN";
                if (double.IsPositiveInfinity(d)) return "double.PositiveInfinity";
                if (double.IsNegativeInfinity(d)) return "double.NegativeInfinity";
                return $"({TypeName(parameter.Type)})({d.ToString("R", System.Globalization.CultureInfo.InvariantCulture)}d)";
            }
            if (value is float f)
            {
                if (float.IsNaN(f)) return "float.NaN";
                if (float.IsPositiveInfinity(f)) return "float.PositiveInfinity";
                if (float.IsNegativeInfinity(f)) return "float.NegativeInfinity";
                return $"({TypeName(parameter.Type)})({f.ToString("R", System.Globalization.CultureInfo.InvariantCulture)}f)";
            }
            if (value is decimal m) return $"({TypeName(parameter.Type)})({m.ToString(System.Globalization.CultureInfo.InvariantCulture)}m)";
            return $"({TypeName(parameter.Type)})({SymbolDisplay.FormatPrimitive(value, quoteStrings: false, useHexadecimalNumbers: false)})";
        }

        static bool IsContractAttribute(INamedTypeSymbol? type, string name)
            => type is not null && type.Name == name && type.ContainingNamespace?.ToDisplayString() == AttributesNamespace;

        static bool InheritsContractAttribute(INamedTypeSymbol? type, string baseName)
        {
            for (INamedTypeSymbol? t = type; t is not null; t = t.BaseType)
                if (IsContractAttribute(t, baseName)) return true;
            return false;
        }

        void Report(DiagnosticDescriptor descriptor, ISymbol symbol, params string[] arguments)
        {
            Location? location = symbol.Locations.FirstOrDefault(x => x.IsInSource) ?? _fallbackLocation;
            _diagnostics.Add(DiagnosticInfo.Create(descriptor, location, arguments));
        }
    }
}
