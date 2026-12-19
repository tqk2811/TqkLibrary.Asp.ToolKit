namespace TqkLibrary.Asp.ToolKit.Contracts.Attributes
{
    /// <summary>HTTP status code of a successful response (default 200).</summary>
    [AttributeUsage(AttributeTargets.Method, Inherited = false, AllowMultiple = false)]
    public sealed class ApiStatusCodeAttribute : Attribute
    {
        public ApiStatusCodeAttribute(int statusCode)
        {
            if (statusCode < 200 || statusCode > 299)
                throw new ArgumentOutOfRangeException(nameof(statusCode), statusCode, "A success status code must be 2xx.");
            StatusCode = statusCode;
        }

        public int StatusCode { get; }
    }
}
