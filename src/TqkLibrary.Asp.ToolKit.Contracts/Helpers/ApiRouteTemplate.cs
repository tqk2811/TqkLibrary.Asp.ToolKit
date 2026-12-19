namespace TqkLibrary.Asp.ToolKit.Contracts.Helpers
{
    /// <summary>Route template helpers shared by client, server and (re-implemented) source generator.</summary>
    public static class ApiRouteTemplate
    {
        /// <summary>
        /// Combines the interface prefix and the method template. A method template starting with <c>/</c> or
        /// <c>~/</c> ignores the prefix. The result has no leading or trailing <c>/</c>.
        /// </summary>
        public static string Combine(string? prefix, string? template)
        {
            string t = template ?? string.Empty;
            if (t.StartsWith("~/", StringComparison.Ordinal)) return t.Substring(2).Trim('/');
            if (t.StartsWith('/')) return t.Trim('/');
            string p = (prefix ?? string.Empty).Trim('/');
            t = t.Trim('/');
            if (p.Length == 0) return t;
            if (t.Length == 0) return p;
            return p + "/" + t;
        }

        /// <summary>
        /// Names of the route parameters of a template: <c>{id}</c>, <c>{id:int}</c>, <c>{id?}</c>, <c>{id=5}</c>,
        /// <c>{*path}</c>, <c>{**path}</c> all give <c>id</c>/<c>path</c>. <c>{{</c>/<c>}}</c> are literal braces.
        /// </summary>
        public static IReadOnlyList<string> GetParameterNames(string template)
        {
            ArgumentNullException.ThrowIfNull(template);
            List<string> names = new();
            for (int i = 0; i < template.Length; i++)
            {
                if (template[i] != '{') continue;
                if (i + 1 < template.Length && template[i + 1] == '{') { i++; continue; }
                int end = template.IndexOf('}', i + 1);
                if (end < 0) throw new FormatException($"Unclosed '{{' in route template '{template}'.");
                string name = template.Substring(i + 1, end - i - 1).TrimStart('*');
                int cut = name.IndexOfAny([':', '=', '?']);
                if (cut >= 0) name = name.Substring(0, cut);
                if (name.Length == 0) throw new FormatException($"Empty route parameter in template '{template}'.");
                names.Add(name);
                i = end;
            }
            return names;
        }
    }
}
