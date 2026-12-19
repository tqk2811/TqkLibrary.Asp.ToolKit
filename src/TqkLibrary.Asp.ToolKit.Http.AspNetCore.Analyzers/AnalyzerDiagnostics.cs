using Microsoft.CodeAnalysis;

namespace TqkLibrary.Asp.ToolKit.Http.AspNetCore.Analyzers
{
    /// <summary>
    /// Build-time mirror of the startup checks of <c>ApiContractApplicationModelProvider</c>: a controller may repeat
    /// what its contract interface says but may not contradict it.
    /// </summary>
    internal static class AnalyzerDiagnostics
    {
        const string Category = "TqkLibrary.Asp.ToolKit.Http.AspNetCore";

        static DiagnosticDescriptor Error(string id, string title, string message)
            => new(id, title, message, Category, DiagnosticSeverity.Error, isEnabledByDefault: true);

        public static readonly DiagnosticDescriptor ControllerRoute = Error("TQKASP001",
            "Controller route differs from the contract route prefix",
            "'{0}' implements '{1}': the controller route is '{2}' but the contract route prefix is '{3}'; remove the [Route] or make it equal");

        public static readonly DiagnosticDescriptor ActionRoute = Error("TQKASP002",
            "Action route differs from the contract route",
            "'{0}' implements '{1}': the action route is '{2}' but the contract route is '{3}'; remove the route attribute or make it equal");

        public static readonly DiagnosticDescriptor HttpMethod = Error("TQKASP003",
            "Action HTTP method differs from the contract method",
            "'{0}' implements '{1}': the action HTTP method is '{2}' but the contract method is '{3}'");

        public static readonly DiagnosticDescriptor BindingSource = Error("TQKASP004",
            "Parameter binding source differs from the contract",
            "'{0}' implements '{1}': parameter '{2}' is bound from {3} but the contract binds it from {4}");

        public static readonly DiagnosticDescriptor BindingName = Error("TQKASP005",
            "Parameter binding name differs from the contract",
            "'{0}' implements '{1}': parameter '{2}' is bound by name '{3}' but the contract name is '{4}'");

        public static readonly DiagnosticDescriptor SuccessStatus = Error("TQKASP006",
            "Declared success status differs from the contract",
            "'{0}' implements '{1}': the action declares success status {2} but the contract status is {3}");
    }
}
