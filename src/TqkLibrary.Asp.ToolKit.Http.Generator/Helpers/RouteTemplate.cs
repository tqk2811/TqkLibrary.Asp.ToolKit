using System;
using System.Collections.Generic;
using System.Text;
using TqkLibrary.Asp.ToolKit.Http.Generator.Models;

namespace TqkLibrary.Asp.ToolKit.Http.Generator.Helpers
{
    /// <summary>
    /// Re-implementation of <c>TqkLibrary.Asp.ToolKit.Contracts.Helpers.ApiRouteTemplate</c> (netstandard2.0): change
    /// both together.
    /// Also compiled into TqkLibrary.Asp.ToolKit.Http.AspNetCore.Analyzers (linked file).
    /// </summary>
    internal static class RouteTemplate
    {
        /// <summary>Same as <c>ApiRouteTemplate.Combine</c>.</summary>
        public static string Combine(string? prefix, string? template)
        {
            string t = template ?? string.Empty;
            if (t.StartsWith("~/", StringComparison.Ordinal)) return t.Substring(2).Trim('/');
            if (t.StartsWith("/", StringComparison.Ordinal)) return t.Trim('/');
            string p = (prefix ?? string.Empty).Trim('/');
            t = t.Trim('/');
            if (p.Length == 0) return t;
            if (t.Length == 0) return p;
            return p + "/" + t;
        }

        /// <summary>
        /// Splits a template into literal text and parameters; parameter names follow <c>ApiRouteTemplate.GetParameterNames</c>.
        /// </summary>
        /// <exception cref="FormatException">Unclosed <c>{</c> or empty parameter name (same messages as the runtime).</exception>
        public static List<RouteSegment> Parse(string template)
        {
            List<RouteSegment> segments = new();
            StringBuilder literal = new();
            for (int i = 0; i < template.Length; i++)
            {
                char c = template[i];
                if (c == '}' && i + 1 < template.Length && template[i + 1] == '}') { literal.Append('}'); i++; continue; }
                if (c != '{') { literal.Append(c); continue; }
                if (i + 1 < template.Length && template[i + 1] == '{') { literal.Append('{'); i++; continue; }
                int end = template.IndexOf('}', i + 1);
                if (end < 0) throw new FormatException($"Unclosed '{{' in route template '{template}'.");
                string raw = template.Substring(i + 1, end - i - 1);
                bool catchAll = raw.StartsWith("*", StringComparison.Ordinal);
                string name = raw.TrimStart('*');
                bool optional = name.EndsWith("?", StringComparison.Ordinal) || name.IndexOf('=') >= 0;
                int cut = name.IndexOfAny(new[] { ':', '=', '?' });
                if (cut >= 0) name = name.Substring(0, cut);
                if (name.Length == 0) throw new FormatException($"Empty route parameter in template '{template}'.");
                if (literal.Length > 0) { segments.Add(RouteSegment.Text(literal.ToString())); literal.Clear(); }
                segments.Add(RouteSegment.Parameter(name, optional, catchAll));
                i = end;
            }
            if (literal.Length > 0) segments.Add(RouteSegment.Text(literal.ToString()));
            return segments;
        }
    }
}
