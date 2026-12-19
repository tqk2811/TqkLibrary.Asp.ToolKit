using TqkLibrary.Asp.ToolKit.Contracts.Enums;

namespace TqkLibrary.Asp.ToolKit.Contracts.Helpers
{
    /// <summary>
    /// Default binding rules for contract parameters without a binding attribute:
    /// <list type="number">
    /// <item><see cref="CancellationToken"/> is <see cref="ApiParameterSource.Ignored"/>.</item>
    /// <item>A name present in the route template (case-insensitive) is <see cref="ApiParameterSource.Route"/>.</item>
    /// <item>A complex type on POST/PUT/PATCH is <see cref="ApiParameterSource.Body"/>.</item>
    /// <item>Anything else is <see cref="ApiParameterSource.Query"/>.</item>
    /// </list>
    /// The source generator (netstandard2.0, Roslyn symbols instead of <see cref="Type"/>) re-implements these rules:
    /// change both together.
    /// </summary>
    public static class ApiBindingRules
    {
        static readonly HashSet<Type> SimpleTypes =
        [
            typeof(string), typeof(char), typeof(decimal), typeof(DateTime), typeof(DateTimeOffset), typeof(TimeSpan),
            typeof(Guid), typeof(Uri), typeof(DateOnly), typeof(TimeOnly),
        ];

        /// <summary>True for HTTP methods whose default binding of a complex type is the body.</summary>
        public static bool AllowsDefaultBody(string httpMethod)
            => httpMethod is "POST" or "PUT" or "PATCH";

        /// <summary>Primitive, enum, string and the usual scalar types (nullable included).</summary>
        public static bool IsSimpleType(Type type)
        {
            ArgumentNullException.ThrowIfNull(type);
            type = Nullable.GetUnderlyingType(type) ?? type;
            return type.IsPrimitive || type.IsEnum || SimpleTypes.Contains(type);
        }

        /// <summary>A simple type, or an array / <see cref="IEnumerable{T}"/> of simple types (repeated query keys).</summary>
        public static bool IsSimpleOrSimpleCollection(Type type)
        {
            if (IsSimpleType(type)) return true;
            if (type.IsArray) return IsSimpleType(type.GetElementType()!);
            Type? enumerable = type.IsGenericType && type.GetGenericTypeDefinition() == typeof(IEnumerable<>)
                ? type
                : type.GetInterfaces().FirstOrDefault(x => x.IsGenericType && x.GetGenericTypeDefinition() == typeof(IEnumerable<>));
            return enumerable is not null && IsSimpleType(enumerable.GetGenericArguments()[0]);
        }

        /// <summary>Binding source of a parameter without a binding attribute.</summary>
        public static ApiParameterSource ResolveDefault(string parameterName, Type parameterType, string httpMethod, IReadOnlyCollection<string> routeParameterNames)
        {
            ArgumentNullException.ThrowIfNull(parameterName);
            ArgumentNullException.ThrowIfNull(parameterType);
            ArgumentNullException.ThrowIfNull(routeParameterNames);
            if (parameterType == typeof(CancellationToken)) return ApiParameterSource.Ignored;
            if (routeParameterNames.Any(x => string.Equals(x, parameterName, StringComparison.OrdinalIgnoreCase)))
                return ApiParameterSource.Route;
            if (AllowsDefaultBody(httpMethod) && !IsSimpleOrSimpleCollection(parameterType))
                return ApiParameterSource.Body;
            return ApiParameterSource.Query;
        }
    }
}
