using System.Collections.Concurrent;
using System.Reflection;
using TqkLibrary.Asp.ToolKit.Contracts.Attributes;
using TqkLibrary.Asp.ToolKit.Contracts.Enums;
using TqkLibrary.Asp.ToolKit.Contracts.Exceptions;
using TqkLibrary.Asp.ToolKit.Contracts.Models;

namespace TqkLibrary.Asp.ToolKit.Contracts.Helpers
{
    /// <summary>
    /// Reads and validates the operations of a contract interface (results are cached per interface).
    /// Rules: every method has exactly one <see cref="ApiHttpMethodAttribute"/> and returns <see cref="Task"/> or
    /// <see cref="Task{TResult}"/>; at most one body parameter, none on GET; every route parameter of the template
    /// maps to a method parameter and every route-bound parameter appears in the template.
    /// </summary>
    public sealed class ApiContractReader
    {
        readonly ConcurrentDictionary<Type, IReadOnlyList<ApiOperation>> _cache = new();

        /// <summary>Shared instance.</summary>
        public static ApiContractReader Default { get; } = new();

        /// <exception cref="ApiContractException">The interface breaks a contract rule.</exception>
        public IReadOnlyList<ApiOperation> GetOperations(Type contractType)
        {
            ArgumentNullException.ThrowIfNull(contractType);
            return _cache.GetOrAdd(contractType, Read);
        }

        /// <exception cref="ApiContractException">The method breaks a contract rule.</exception>
        public ApiOperation GetOperation(MethodInfo method)
        {
            ArgumentNullException.ThrowIfNull(method);
            Type contractType = method.DeclaringType ?? throw new ApiContractException($"Method '{method.Name}' has no declaring type.");
            return GetOperations(contractType).FirstOrDefault(x => x.Method == method)
                ?? throw new ApiContractException($"Method '{contractType.Name}.{method.Name}' is not a contract operation.");
        }

        static IReadOnlyList<ApiOperation> Read(Type contractType)
        {
            if (!contractType.IsInterface)
                throw new ApiContractException($"Contract type '{contractType.FullName}' must be an interface.");
            string? prefix = contractType.GetCustomAttribute<ApiRouteAttribute>()?.Template;
            return contractType.GetMethods().Select(x => ReadOperation(contractType, prefix, x)).ToList();
        }

        static ApiOperation ReadOperation(Type contractType, string? prefix, MethodInfo method)
        {
            string where = $"{contractType.Name}.{method.Name}";
            ApiHttpMethodAttribute httpMethod = method.GetCustomAttribute<ApiHttpMethodAttribute>()
                ?? throw new ApiContractException($"'{where}' has no ApiGet/ApiPost/ApiPut/ApiPatch/ApiDelete attribute.");

            Type? resultType;
            if (method.ReturnType == typeof(Task)) resultType = null;
            else if (method.ReturnType.IsGenericType && method.ReturnType.GetGenericTypeDefinition() == typeof(Task<>))
                resultType = method.ReturnType.GetGenericArguments()[0];
            else throw new ApiContractException($"'{where}' must return Task or Task<T>.");

            string template = ApiRouteTemplate.Combine(prefix, httpMethod.Template);
            IReadOnlyList<string> routeNames = ApiRouteTemplate.GetParameterNames(template);

            List<ApiOperationParameter> parameters = new();
            foreach (ParameterInfo parameter in method.GetParameters())
            {
                string parameterName = parameter.Name ?? throw new ApiContractException($"'{where}' has an unnamed parameter.");
                ApiBindingAttribute? binding = parameter.GetCustomAttribute<ApiBindingAttribute>();
                ApiParameterSource source = binding?.Source
                    ?? ApiBindingRules.ResolveDefault(parameterName, parameter.ParameterType, httpMethod.Method, routeNames);
                parameters.Add(new ApiOperationParameter
                {
                    Parameter = parameter,
                    Name = binding?.Name ?? parameterName,
                    Source = source,
                    IsExplicit = binding is not null,
                });
            }

            List<ApiOperationParameter> bodies = parameters.Where(x => x.Source == ApiParameterSource.Body).ToList();
            if (bodies.Count > 1)
                throw new ApiContractException($"'{where}' has more than one body parameter.");
            if (bodies.Count == 1 && httpMethod.Method == "GET")
                throw new ApiContractException($"'{where}' is GET and cannot have a body parameter.");
            foreach (ApiOperationParameter route in parameters.Where(x => x.Source == ApiParameterSource.Route))
            {
                if (!routeNames.Contains(route.Name, StringComparer.OrdinalIgnoreCase))
                    throw new ApiContractException($"'{where}' parameter '{route.Name}' is bound to the route but the template '{template}' has no such parameter.");
            }
            foreach (string routeName in routeNames)
            {
                if (!parameters.Any(x => x.Source == ApiParameterSource.Route && string.Equals(x.Name, routeName, StringComparison.OrdinalIgnoreCase)))
                    throw new ApiContractException($"'{where}' route parameter '{routeName}' of template '{template}' has no matching method parameter.");
            }

            return new ApiOperation
            {
                ContractType = contractType,
                Method = method,
                HttpMethod = httpMethod.Method,
                RouteTemplate = template,
                SuccessStatusCode = method.GetCustomAttribute<ApiStatusCodeAttribute>()?.StatusCode ?? 200,
                ResultType = resultType,
                IsStreamResult = resultType is not null && typeof(Stream).IsAssignableFrom(resultType),
                HasStreamBody = bodies.Count == 1 && typeof(Stream).IsAssignableFrom(bodies[0].Parameter.ParameterType),
                Parameters = parameters,
            };
        }
    }
}
