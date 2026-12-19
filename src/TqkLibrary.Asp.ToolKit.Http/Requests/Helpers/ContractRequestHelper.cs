using System.Collections;
using System.ComponentModel;
using System.Net.Http.Headers;

namespace TqkLibrary.Asp.ToolKit.Http.Requests.Helpers
{
    /// <summary>
    /// Value formatting used by generated contract clients (InvariantCulture, same as <see cref="UrlBuilder"/>).
    /// Not meant to be called by hand.
    /// </summary>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static class ContractRequestHelper
    {
        /// <summary>Escaped value of a required route parameter.</summary>
        /// <exception cref="ArgumentNullException">The value is null or formats to an empty string.</exception>
        public static string Route(object? value, string name)
        {
            string? text = UrlBuilder.FormatValue(value);
            if (string.IsNullOrEmpty(text)) throw new ArgumentNullException(name, $"Route parameter '{name}' is required.");
            return Uri.EscapeDataString(text);
        }

        /// <summary>Escaped value of an optional route parameter (<c>{id?}</c>, <c>{id=5}</c>); null gives an empty segment.</summary>
        public static string OptionalRoute(object? value)
        {
            string? text = UrlBuilder.FormatValue(value);
            return string.IsNullOrEmpty(text) ? string.Empty : Uri.EscapeDataString(text);
        }

        /// <summary>Catch-all route value (<c>{*path}</c>): each segment escaped, <c>/</c> kept.</summary>
        /// <exception cref="ArgumentNullException">Required and the value is null or empty.</exception>
        public static string CatchAllRoute(object? value, string name, bool optional)
        {
            string? text = UrlBuilder.FormatValue(value);
            if (string.IsNullOrEmpty(text))
            {
                if (optional) return string.Empty;
                throw new ArgumentNullException(name, $"Route parameter '{name}' is required.");
            }
            return string.Join("/", text.Split('/').Select(Uri.EscapeDataString));
        }

        /// <summary>Removes the empty segments left by optional route parameters.</summary>
        public static string Path(string path)
        {
            ArgumentNullException.ThrowIfNull(path);
            if (path.IndexOf("//", StringComparison.Ordinal) < 0 && !path.EndsWith('/') && !path.StartsWith('/')) return path;
            return string.Join("/", path.Split('/', StringSplitOptions.RemoveEmptyEntries));
        }

        /// <summary>
        /// Query value: a sequence that is not an <see cref="ICollection"/> (LINQ query, iterator) is materialized so
        /// <see cref="UrlBuilder.WithParamIfNotNull(string, object?)"/> repeats the key for each item.
        /// </summary>
        public static object? Query(object? value)
        {
            if (value is null or string or ICollection) return value;
            if (value is IEnumerable enumerable) return enumerable.Cast<object?>().ToList();
            return value;
        }

        /// <summary>Request path with the query; the path may be empty.</summary>
        public static string Url(string path, UrlBuilder query)
        {
            ArgumentNullException.ThrowIfNull(query);
            string url = query.ToString();
            // the UrlBuilder was created with a placeholder because its constructor rejects an empty url
            return url.Length > 1 && url[0] == '?' ? path + url : path;
        }

        /// <summary>Header value; a collection is joined with <c>,</c>. Null when there is nothing to send.</summary>
        public static string? Header(object? value)
        {
            if (value is null) return null;
            if (value is not string && value is IEnumerable enumerable)
            {
                string joined = string.Join(",", enumerable.Cast<object?>().Select(UrlBuilder.FormatValue).Where(x => !string.IsNullOrEmpty(x)));
                return joined.Length == 0 ? null : joined;
            }
            string? text = UrlBuilder.FormatValue(value);
            return string.IsNullOrEmpty(text) ? null : text;
        }

        /// <summary>Body of a <see cref="Stream"/> parameter (<c>application/octet-stream</c>); the caller keeps owning the stream.</summary>
        public static HttpContent StreamBody(Stream stream)
        {
            ArgumentNullException.ThrowIfNull(stream);
            StreamContent content = new StreamContent(stream);
            content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
            return content;
        }
    }
}
