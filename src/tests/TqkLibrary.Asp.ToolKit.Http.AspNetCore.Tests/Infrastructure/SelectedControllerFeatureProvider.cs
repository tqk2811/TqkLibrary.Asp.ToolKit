using Microsoft.AspNetCore.Mvc.ApplicationParts;
using Microsoft.AspNetCore.Mvc.Controllers;
using System.Reflection;

namespace TqkLibrary.Asp.ToolKit.Http.AspNetCore.Tests.Infrastructure
{
    /// <summary>Only the given controllers are loaded.</summary>
    public sealed class SelectedControllerFeatureProvider : IApplicationFeatureProvider<ControllerFeature>
    {
        readonly Type[] _types;

        public SelectedControllerFeatureProvider(params Type[] types) => _types = types;

        public void PopulateFeature(IEnumerable<ApplicationPart> parts, ControllerFeature feature)
        {
            foreach (Type type in _types) feature.Controllers.Add(type.GetTypeInfo());
        }
    }
}
