using TqkLibrary.Asp.ToolKit.Http.Generator.Enums;

namespace TqkLibrary.Asp.ToolKit.Http.Generator.Models
{
    /// <summary>An HTTP operation read from a contract method, as text for the emitter.</summary>
    /// <param name="Signature">Name + parameter types, to drop duplicates coming from several interfaces.</param>
    /// <param name="ReturnTypeName">Fully qualified <c>Task</c>/<c>Task&lt;T&gt;</c>.</param>
    /// <param name="ResultTypeName"><c>T</c> of <c>Task&lt;T&gt;</c>, null for <c>Task</c>.</param>
    /// <param name="IsImplementedByUser">The client class already declares (or inherits) the method: only the request factory is generated.</param>
    internal sealed record OperationModel(
        string MethodName,
        string RequestName,
        string Signature,
        string ContractName,
        string ReturnTypeName,
        ResultKind Kind,
        string? ResultTypeName,
        string HttpMethod,
        string RouteTemplate,
        EquatableArray<RouteSegment> Route,
        EquatableArray<ParameterModel> Parameters,
        bool IsImplementedByUser)
    {
        /// <summary>The typed batch has no method for it (its name is taken by a <c>BatchBuilder</c> member).</summary>
        public bool SkipBatchMethod { get; init; }
    }
}
