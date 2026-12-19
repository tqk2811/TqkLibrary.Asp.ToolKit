using Microsoft.CodeAnalysis;
using System;
using System.Collections.Generic;
using System.Linq;
using TqkLibrary.Asp.ToolKit.Http.Generator.Enums;

namespace TqkLibrary.Asp.ToolKit.Http.Generator.Helpers
{
    /// <summary>
    /// Re-implementation of <c>TqkLibrary.Asp.ToolKit.Contracts.Helpers.ApiBindingRules</c> on Roslyn symbols: change
    /// both together.
    /// Also compiled into TqkLibrary.Asp.ToolKit.Http.AspNetCore.Analyzers (linked file).
    /// </summary>
    internal static class BindingRules
    {
        static readonly HashSet<string> SimpleTypeNames = new(StringComparer.Ordinal)
        {
            "System.DateTimeOffset", "System.TimeSpan", "System.Guid", "System.Uri", "System.DateOnly", "System.TimeOnly",
        };

        public static bool AllowsDefaultBody(string httpMethod) => httpMethod is "POST" or "PUT" or "PATCH";

        public static bool IsSimpleType(ITypeSymbol type)
        {
            if (type is INamedTypeSymbol named && named.OriginalDefinition.SpecialType == SpecialType.System_Nullable_T)
                type = named.TypeArguments[0];
            if (type.TypeKind == TypeKind.Enum) return true;
            switch (type.SpecialType)
            {
                case SpecialType.System_Boolean:
                case SpecialType.System_Char:
                case SpecialType.System_SByte:
                case SpecialType.System_Byte:
                case SpecialType.System_Int16:
                case SpecialType.System_UInt16:
                case SpecialType.System_Int32:
                case SpecialType.System_UInt32:
                case SpecialType.System_Int64:
                case SpecialType.System_UInt64:
                case SpecialType.System_Single:
                case SpecialType.System_Double:
                case SpecialType.System_IntPtr:
                case SpecialType.System_UIntPtr:
                case SpecialType.System_String:
                case SpecialType.System_Decimal:
                case SpecialType.System_DateTime:
                    return true;
            }
            return SimpleTypeNames.Contains(FullName(type));
        }

        public static bool IsSimpleOrSimpleCollection(ITypeSymbol type)
        {
            if (IsSimpleType(type)) return true;
            if (type is IArrayTypeSymbol array) return IsSimpleType(array.ElementType);
            INamedTypeSymbol? enumerable = type is INamedTypeSymbol named && IsGenericEnumerable(named)
                ? named
                : type.AllInterfaces.FirstOrDefault(IsGenericEnumerable);
            return enumerable is not null && IsSimpleType(enumerable.TypeArguments[0]);
        }

        public static bool IsCancellationToken(ITypeSymbol type) => FullName(type) == "System.Threading.CancellationToken";

        /// <summary>The type is <see cref="System.IO.Stream"/> or derives from it.</summary>
        public static bool IsStream(ITypeSymbol type)
        {
            for (ITypeSymbol? t = type; t is not null; t = t.BaseType)
                if (FullName(t) == "System.IO.Stream") return true;
            return false;
        }

        public static bool IsExactStream(ITypeSymbol type) => FullName(type) == "System.IO.Stream";

        public static ParameterSource ResolveDefault(string parameterName, ITypeSymbol parameterType, string httpMethod, IReadOnlyCollection<string> routeParameterNames)
        {
            if (IsCancellationToken(parameterType)) return ParameterSource.Ignored;
            if (routeParameterNames.Any(x => string.Equals(x, parameterName, StringComparison.OrdinalIgnoreCase)))
                return ParameterSource.Route;
            if (AllowsDefaultBody(httpMethod) && !IsSimpleOrSimpleCollection(parameterType))
                return ParameterSource.Body;
            return ParameterSource.Query;
        }

        /// <summary>Namespace + metadata name, without the <c>global::</c> prefix.</summary>
        public static string FullName(ITypeSymbol type)
        {
            if (type.ContainingNamespace is null || type.ContainingNamespace.IsGlobalNamespace) return type.MetadataName;
            return type.ContainingNamespace.ToDisplayString() + "." + type.MetadataName;
        }

        static bool IsGenericEnumerable(INamedTypeSymbol type)
            => type.OriginalDefinition.SpecialType == SpecialType.System_Collections_Generic_IEnumerable_T;
    }
}
