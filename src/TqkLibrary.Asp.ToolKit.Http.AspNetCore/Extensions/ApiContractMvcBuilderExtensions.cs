using Microsoft.AspNetCore.Mvc.ApplicationModels;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using TqkLibrary.Asp.ToolKit.Http.AspNetCore.Conventions;

namespace TqkLibrary.Asp.ToolKit.Http.AspNetCore.Extensions
{
    public static class ApiContractMvcBuilderExtensions
    {
        /// <summary>
        /// Controllers implementing a contract interface take route, HTTP method, bindings and success status from
        /// it (<see cref="ApiContractApplicationModelProvider"/>). Contract errors and conflicting action attributes
        /// throw when MVC builds its actions (first request or endpoint mapping).
        /// </summary>
        public static IMvcBuilder AddApiContracts(this IMvcBuilder builder)
        {
            ArgumentNullException.ThrowIfNull(builder);
            builder.Services.TryAddEnumerable(ServiceDescriptor.Transient<IApplicationModelProvider, ApiContractApplicationModelProvider>());
            return builder;
        }
    }
}
