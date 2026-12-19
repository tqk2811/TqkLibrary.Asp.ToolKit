using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace TqkLibrary.Asp.ToolKit.Http.AspNetCore.Binders
{
    /// <summary>
    /// Binds a contract <see cref="Stream"/> body parameter to the raw request body (no input formatter, no
    /// buffering). The stream belongs to the request: do not dispose it.
    /// </summary>
    public sealed class RequestBodyStreamModelBinder : IModelBinder
    {
        public Task BindModelAsync(ModelBindingContext bindingContext)
        {
            ArgumentNullException.ThrowIfNull(bindingContext);
            bindingContext.Result = ModelBindingResult.Success(bindingContext.HttpContext.Request.Body);
            return Task.CompletedTask;
        }
    }
}
