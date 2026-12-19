using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ActionConstraints;
using Microsoft.AspNetCore.Mvc.ApplicationModels;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Mvc.Routing;
using Microsoft.AspNetCore.Routing;
using System.ComponentModel;
using System.Reflection;
using TqkLibrary.Asp.ToolKit.Contracts.Attributes;
using TqkLibrary.Asp.ToolKit.Contracts.Enums;
using TqkLibrary.Asp.ToolKit.Contracts.Helpers;
using TqkLibrary.Asp.ToolKit.Contracts.Models;
using TqkLibrary.Asp.ToolKit.Http.AspNetCore.Binders;
using TqkLibrary.Asp.ToolKit.Http.AspNetCore.Filters;

namespace TqkLibrary.Asp.ToolKit.Http.AspNetCore.Conventions
{
    /// <summary>
    /// Copies route, HTTP method, parameter binding and success status from contract interfaces to the controller
    /// actions implementing them. A contract interface has <see cref="ApiRouteAttribute"/> or at least one method with
    /// an <see cref="ApiHttpMethodAttribute"/>. Controllers that implement no contract are left untouched.
    /// <para>
    /// It is an application model provider (not a convention) so it runs after MVC built the models and before
    /// <c>[ApiController]</c> checks that actions are attribute routed and infers binding sources.
    /// </para>
    /// </summary>
    public sealed class ApiContractApplicationModelProvider : IApplicationModelProvider
    {
        readonly ApiContractReader _reader;

        public ApiContractApplicationModelProvider() : this(ApiContractReader.Default) { }

        public ApiContractApplicationModelProvider(ApiContractReader reader)
        {
            _reader = reader ?? throw new ArgumentNullException(nameof(reader));
        }

        /// <summary>After <c>DefaultApplicationModelProvider</c> (-1000), before <c>ApiBehaviorApplicationModelProvider</c> (-900).</summary>
        public int Order => -950;

        public void OnProvidersExecuted(ApplicationModelProviderContext context) { }

        /// <exception cref="InvalidOperationException">An action declares its own route or HTTP method that differs from its contract.</exception>
        public void OnProvidersExecuting(ApplicationModelProviderContext context)
        {
            ArgumentNullException.ThrowIfNull(context);
            foreach (ControllerModel controller in context.Result.Controllers)
            {
                Type controllerType = controller.ControllerType.AsType();
                foreach (Type contract in controllerType.GetInterfaces().Where(IsContract))
                {
                    InterfaceMapping map = controllerType.GetInterfaceMap(contract);
                    for (int i = 0; i < map.InterfaceMethods.Length; i++)
                    {
                        MethodInfo target = map.TargetMethods[i];
                        ActionModel? action = controller.Actions.FirstOrDefault(x => x.ActionMethod.HasSameMetadataDefinitionAs(target));
                        if (action is null) continue; // explicit implementation or [NonAction]: not an MVC action
                        Apply(controller, action, _reader.GetOperation(map.InterfaceMethods[i]));
                    }
                }
            }
        }

        static bool IsContract(Type type)
            => type.GetCustomAttribute<ApiRouteAttribute>() is not null
            || type.GetMethods().Any(x => x.GetCustomAttribute<ApiHttpMethodAttribute>() is not null);

        static void Apply(ControllerModel controller, ActionModel action, ApiOperation operation)
        {
            string where = $"{controller.ControllerType.Name}.{action.ActionMethod.Name} (contract {operation.ContractType.Name})";
            CheckOwnRoute(controller, action, operation, where);

            // Keep the endpoint metadata MVC took from the action attributes ([Authorize], filters...), minus route and method.
            List<object> metadata = action.Selectors.FirstOrDefault()?.EndpointMetadata
                .Where(x => x is not IRouteTemplateProvider and not IHttpMethodMetadata and not IActionHttpMethodProvider).ToList() ?? new();
            action.Selectors.Clear();
            SelectorModel selector = new()
            {
                // Leading '/' so a controller level [Route] does not prefix it: the contract owns the full template.
                AttributeRouteModel = new AttributeRouteModel { Template = "/" + operation.RouteTemplate },
            };
            selector.ActionConstraints.Add(new HttpMethodActionConstraint([operation.HttpMethod]));
            foreach (object item in metadata) selector.EndpointMetadata.Add(item);
            selector.EndpointMetadata.Add(new HttpMethodMetadata([operation.HttpMethod]));
            action.Selectors.Add(selector);

            for (int i = 0; i < operation.Parameters.Count && i < action.Parameters.Count; i++)
                ApplyBinding(action.Parameters[i], operation.Parameters[i], where);

            if (!action.Filters.OfType<ProducesResponseTypeAttribute>().Any(x => x.StatusCode == operation.SuccessStatusCode))
                action.Filters.Add(new ProducesResponseTypeAttribute(operation.ResultType ?? typeof(void), operation.SuccessStatusCode));
            if (operation.SuccessStatusCode != 200)
                action.Filters.Add(new ApiSuccessStatusCodeFilter(operation.SuccessStatusCode));
        }

        static void CheckOwnRoute(ControllerModel controller, ActionModel action, ApiOperation operation, string where)
        {
            string? controllerTemplate = controller.Selectors.Select(x => x.AttributeRouteModel?.Template).FirstOrDefault(x => x is not null);
            foreach (SelectorModel selector in action.Selectors)
            {
                if (selector.AttributeRouteModel is { } route && route.Template is not null)
                {
                    string own = (AttributeRouteModel.CombineTemplates(controllerTemplate, route.Template) ?? string.Empty).Trim('/');
                    if (!string.Equals(own, operation.RouteTemplate, StringComparison.OrdinalIgnoreCase))
                        throw new InvalidOperationException(
                            $"{where}: the action route '{own}' differs from the contract route '{operation.RouteTemplate}'. Remove the action's route attribute.");
                }
                foreach (HttpMethodActionConstraint constraint in selector.ActionConstraints.OfType<HttpMethodActionConstraint>())
                {
                    if (!constraint.HttpMethods.Contains(operation.HttpMethod, StringComparer.OrdinalIgnoreCase))
                        throw new InvalidOperationException(
                            $"{where}: the action HTTP method '{string.Join(",", constraint.HttpMethods)}' differs from the contract method '{operation.HttpMethod}'. Remove the action's Http* attribute.");
                }
            }
        }

        static void ApplyBinding(ParameterModel parameter, ApiOperationParameter contract, string where)
        {
            BindingSource? source = contract.Source switch
            {
                ApiParameterSource.Route => BindingSource.Path,
                ApiParameterSource.Query => BindingSource.Query,
                ApiParameterSource.Body => BindingSource.Body,
                ApiParameterSource.Header => BindingSource.Header,
                _ => null,
            };
            if (source is null) return; // CancellationToken and other ignored parameters keep MVC's binding

            BindingInfo binding = parameter.BindingInfo ??= new BindingInfo();
            if (binding.BindingSource is not null && binding.BindingSource != source)
                throw new InvalidOperationException(
                    $"{where}: parameter '{parameter.ParameterName}' is bound from {binding.BindingSource.DisplayName} but the contract says {source.DisplayName}.");
            binding.BindingSource = source;
            if (source == BindingSource.Body && typeof(Stream).IsAssignableFrom(parameter.ParameterType))
                binding.BinderType = typeof(RequestBodyStreamModelBinder);
            // A complex query object binds its properties without prefix, as the client sends them.
            if (source != BindingSource.Body && (source == BindingSource.Header || IsSimple(parameter.ParameterType)))
                binding.BinderModelName = contract.Name;
        }

        static bool IsSimple(Type type)
            => TypeDescriptor.GetConverter(Nullable.GetUnderlyingType(type) ?? type).CanConvertFrom(typeof(string));
    }
}
