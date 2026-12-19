using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace TqkLibrary.Asp.ToolKit.Http.AspNetCore.Filters
{
    /// <summary>
    /// Gives a contract action the status of its <c>[ApiStatusCode]</c> when the action returned a plain success
    /// (value, envelope or empty result with status 200 or none). Runs inside the API envelope filter, so it sees the
    /// wrapped result. A 204 drops the body.
    /// </summary>
    public sealed class ApiSuccessStatusCodeFilter : IAsyncResultFilter, IOrderedFilter
    {
        public ApiSuccessStatusCodeFilter(int statusCode)
        {
            StatusCode = statusCode;
        }

        public int StatusCode { get; }

        /// <summary>Higher than the envelope filter (0): runs after it rewrote the result.</summary>
        public int Order => 1000;

        public Task OnResultExecutionAsync(ResultExecutingContext context, ResultExecutionDelegate next)
        {
            if (!context.HttpContext.Response.HasStarted)
            {
                switch (context.Result)
                {
                    case ObjectResult objectResult when objectResult.StatusCode is null or 200:
                        if (StatusCode == 204) context.Result = new StatusCodeResult(204);
                        else objectResult.StatusCode = StatusCode;
                        break;
                    case EmptyResult:
                    case StatusCodeResult { StatusCode: 200 }:
                        context.Result = new StatusCodeResult(StatusCode);
                        break;
                }
            }
            return next();
        }
    }
}
