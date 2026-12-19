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
using TqkLibrary.Asp.ToolKit.Contracts.Exceptions;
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
    /// A controller may repeat what the contract says but may not contradict it: a different controller
    /// <c>[Route]</c>, action route or HTTP method, parameter binding source or name, or 2xx
    /// <c>[ProducesResponseType]</c> throws <see cref="ApiContractException"/> at startup. The analyzer shipped in this
    /// package (TQKASP001-006) reports the same mismatches at build time.
    /// </para>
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

        /// <exception cref="ApiContractException">
        /// A controller declares a route, HTTP method, parameter binding or 2xx response status that differs from its
        /// contract. All mismatches of the application are listed in one message.
        /// </exception>
        public void OnProvidersExecuting(ApplicationModelProviderContext context)
        {
            ArgumentNullException.ThrowIfNull(context);
            List<string> errors = new();
            foreach (ControllerModel controller in context.Result.Controllers)
            {
                Type controllerType = controller.ControllerType.AsType();
                foreach (Type contract in controllerType.GetInterfaces().Where(IsContract))
                {
                    CheckControllerRoute(controller, contract, errors);
                    InterfaceMapping map = controllerType.GetInterfaceMap(contract);
                    for (int i = 0; i < map.InterfaceMethods.Length; i++)
                    {
                        MethodInfo target = map.TargetMethods[i];
                        ActionModel? action = controller.Actions.FirstOrDefault(x => x.ActionMethod.HasSameMetadataDefinitionAs(target));
                        if (action is null) continue; // explicit implementation or [NonAction]: not an MVC action
                        Apply(controller, action, map.InterfaceMethods[i], _reader.GetOperation(map.InterfaceMethods[i]), errors);
                    }
                }
            }
            if (errors.Count > 0)
                throw new ApiContractException(
                    "Controllers declare routing that differs from their contract interfaces. Remove the controller's own attribute or make it equal to the contract:"
                    + Environment.NewLine + string.Join(Environment.NewLine, errors.Select(x => " - " + x)));
        }

        static bool IsContract(Type type)
            => type.GetCustomAttribute<ApiRouteAttribute>() is not null
            || type.GetMethods().Any(x => x.GetCustomAttribute<ApiHttpMethodAttribute>() is not null);

        /// <summary>
        /// A controller level <c>[Route]</c> must be absent or equal to the <see cref="ApiRouteAttribute"/> of every
        /// contract the controller implements (none when the contract has no prefix).
        /// </summary>
        static void CheckControllerRoute(ControllerModel controller, Type contract, List<string> errors)
        {
            string prefix = (contract.GetCustomAttribute<ApiRouteAttribute>()?.Template ?? string.Empty).Trim('/');
            foreach (string template in controller.Selectors.Select(x => x.AttributeRouteModel?.Template).OfType<string>())
            {
                if (!string.Equals(template.Trim('/'), prefix, StringComparison.OrdinalIgnoreCase))
                    errors.Add($"{controller.ControllerType.Name} implements {contract.Name}: the controller route is '{template}' but the contract route prefix is '{(prefix.Length == 0 ? "(none)" : prefix)}'.");
            }
        }

        static void Apply(ControllerModel controller, ActionModel action, MethodInfo interfaceMethod, ApiOperation operation, List<string> errors)
        {
            string where = $"{controller.ControllerType.Name}.{action.ActionMethod.Name} implements {operation.ContractType.Name}.{interfaceMethod.Name}";
            CheckOwnRoute(controller, action, operation, where, errors);
            CheckResponseStatus(action, operation, where, errors);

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
                ApplyBinding(action.Parameters[i], operation.Parameters[i], where, errors);

            if (!action.Filters.OfType<ProducesResponseTypeAttribute>().Any(x => x.StatusCode == operation.SuccessStatusCode))
                action.Filters.Add(new ProducesResponseTypeAttribute(operation.ResultType ?? typeof(void), operation.SuccessStatusCode));
            if (operation.SuccessStatusCode != 200)
                action.Filters.Add(new ApiSuccessStatusCodeFilter(operation.SuccessStatusCode));
        }

        static void CheckOwnRoute(ControllerModel controller, ActionModel action, ApiOperation operation, string where, List<string> errors)
        {
            string? controllerTemplate = controller.Selectors.Select(x => x.AttributeRouteModel?.Template).FirstOrDefault(x => x is not null);
            foreach (SelectorModel selector in action.Selectors)
            {
                if (selector.AttributeRouteModel is { } route && route.Template is not null)
                {
                    string own = (AttributeRouteModel.CombineTemplates(controllerTemplate, route.Template) ?? string.Empty).Trim('/');
                    if (!string.Equals(own, operation.RouteTemplate, StringComparison.OrdinalIgnoreCase))
                        errors.Add($"{where}: the action route is '{own}' but the contract route is '{operation.RouteTemplate}'.");
                }
                foreach (HttpMethodActionConstraint constraint in selector.ActionConstraints.OfType<HttpMethodActionConstraint>())
                {
                    if (constraint.HttpMethods.Any(x => !string.Equals(x, operation.HttpMethod, StringComparison.OrdinalIgnoreCase)))
                        errors.Add($"{where}: the action HTTP method is '{string.Join(",", constraint.HttpMethods)}' but the contract method is '{operation.HttpMethod}'.");
                }
            }
        }

        /// <summary>
        /// A 2xx <see cref="ProducesResponseTypeAttribute"/> on the action must be the contract success status; other
        /// status codes (errors, redirects) and the response type are not checked.
        /// </summary>
        static void CheckResponseStatus(ActionModel action, ApiOperation operation, string where, List<string> errors)
        {
            foreach (ProducesResponseTypeAttribute produces in action.Filters.OfType<ProducesResponseTypeAttribute>())
            {
                if (produces.StatusCode is >= 200 and <= 299 && produces.StatusCode != operation.SuccessStatusCode)
                    errors.Add($"{where}: the action declares success status {produces.StatusCode} but the contract status is {operation.SuccessStatusCode}.");
            }
        }

        static void ApplyBinding(ParameterModel parameter, ApiOperationParameter contract, string where, List<string> errors)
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
            {
                errors.Add($"{where}: parameter '{parameter.ParameterName}' is bound from {binding.BindingSource.DisplayName} but the contract binds it from {source.DisplayName}.");
                return;
            }
            if (source != BindingSource.Body && binding.BinderModelName is { } ownName
                && !string.Equals(ownName, contract.Name, StringComparison.OrdinalIgnoreCase))
            {
                errors.Add($"{where}: parameter '{parameter.ParameterName}' is bound by name '{ownName}' but the contract name is '{contract.Name}'.");
                return;
            }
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
