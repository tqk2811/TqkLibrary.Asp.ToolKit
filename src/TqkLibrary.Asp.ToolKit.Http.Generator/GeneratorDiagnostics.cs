using Microsoft.CodeAnalysis;
using System.Collections.Immutable;

namespace TqkLibrary.Asp.ToolKit.Http.Generator
{
    /// <summary>
    /// Diagnostics of the contract client generator. TQKHTTP001-009 mirror the <c>ApiContractException</c>s of
    /// <c>ApiContractReader</c>; TQKHTTP010+ are limits of the generated client or of the client class.
    /// </summary>
    internal static class GeneratorDiagnostics
    {
        const string Category = "TqkLibrary.Asp.ToolKit.Http.Generator";

        static DiagnosticDescriptor Error(string id, string title, string message)
            => new(id, title, message, Category, DiagnosticSeverity.Error, isEnabledByDefault: true);

        public static readonly DiagnosticDescriptor NotInterface = Error("TQKHTTP001",
            "Contract type must be an interface", "Contract type '{0}' must be an interface");

        public static readonly DiagnosticDescriptor NoHttpMethod = Error("TQKHTTP002",
            "Contract method needs exactly one HTTP method attribute", "'{0}' must have exactly one ApiGet/ApiPost/ApiPut/ApiPatch/ApiDelete attribute");

        public static readonly DiagnosticDescriptor BadReturnType = Error("TQKHTTP003",
            "Contract method must return Task or Task<T>", "'{0}' must return Task or Task<T>");

        public static readonly DiagnosticDescriptor TwoBodies = Error("TQKHTTP004",
            "More than one body parameter", "'{0}' has more than one body parameter");

        public static readonly DiagnosticDescriptor BodyOnGet = Error("TQKHTTP005",
            "GET cannot have a body", "'{0}' is GET and cannot have a body parameter");

        public static readonly DiagnosticDescriptor UnknownRouteParameter = Error("TQKHTTP006",
            "Route-bound parameter missing from the template", "'{0}' parameter '{1}' is bound to the route but the template '{2}' has no such parameter");

        public static readonly DiagnosticDescriptor UnboundRouteParameter = Error("TQKHTTP007",
            "Route parameter without method parameter", "'{0}' route parameter '{1}' of template '{2}' has no matching method parameter");

        public static readonly DiagnosticDescriptor BadRouteTemplate = Error("TQKHTTP008",
            "Invalid route template", "'{0}' has an invalid route template '{1}': {2}");

        public static readonly DiagnosticDescriptor UnsupportedMember = Error("TQKHTTP009",
            "Contract member is not an operation", "'{0}' is not supported in a contract interface: only abstract, non-generic instance methods are operations");

        public static readonly DiagnosticDescriptor StreamSubtype = Error("TQKHTTP010",
            "Generated client needs Task<Stream>", "'{0}' returns a stream subtype; the generated client can only return Task<Stream>");

        public static readonly DiagnosticDescriptor ComplexValue = Error("TQKHTTP011",
            "Complex query or header parameter", "'{0}' parameter '{1}' is bound to the {2} but its type '{3}' is not a simple type or a collection of simple types; the generated client cannot send it (use ApiFromBody, or simple parameters)");

        public static readonly DiagnosticDescriptor RefParameter = Error("TQKHTTP012",
            "ref/out/in parameter", "'{0}' parameter '{1}' is ref/out/in, which a contract method cannot send");

        public static readonly DiagnosticDescriptor NotPartial = Error("TQKHTTP013",
            "Client class must be partial", "Class '{0}' with [GenerateApiClient] must be declared partial");

        public static readonly DiagnosticDescriptor NotBaseApi = Error("TQKHTTP014",
            "Client class must derive from BaseApi", "Class '{0}' with [GenerateApiClient] must derive from TqkLibrary.Asp.ToolKit.Http.BaseApi");

        public static readonly DiagnosticDescriptor NestedOrGeneric = Error("TQKHTTP015",
            "Client class must be top-level and non-generic", "Class '{0}' with [GenerateApiClient] must be a top-level, non-generic class");

        public static readonly DiagnosticDescriptor UnknownHttpMethod = Error("TQKHTTP016",
            "Unknown HTTP method attribute", "'{0}' uses '{1}'; the generated client only knows ApiGet/ApiPost/ApiPut/ApiPatch/ApiDelete");

        public static readonly ImmutableArray<DiagnosticDescriptor> All = ImmutableArray.Create(
            NotInterface, NoHttpMethod, BadReturnType, TwoBodies, BodyOnGet, UnknownRouteParameter, UnboundRouteParameter,
            BadRouteTemplate, UnsupportedMember, StreamSubtype, ComplexValue, RefParameter, NotPartial, NotBaseApi,
            NestedOrGeneric, UnknownHttpMethod);
    }
}
