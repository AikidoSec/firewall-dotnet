using System;
using System.Collections.Generic;
using Microsoft.Net.Http.Headers;

namespace Aikido.Zen.Core.Sidequest
{
    internal static class SidequestFormFields
    {
        internal static Dictionary<string, object> Select(Context context, string contentType, string[] fields, int limit)
        {
            if (!(context.ParsedBody is Dictionary<string, object> body) || context.Body?.CanSeek != true ||
                context.Body.Length > limit || context.Headers.ContainsKey("Content-Encoding") ||
                !MediaTypeHeaderValue.TryParse(contentType, out var type)) return null;

            var form = type.MediaType.Equals("application/x-www-form-urlencoded", StringComparison.OrdinalIgnoreCase);
            if (!form && !type.MediaType.Equals("application/json", StringComparison.OrdinalIgnoreCase)) return null;

            var comparer = form ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
            var allowed = new Dictionary<string, string>(comparer);
            foreach (var field in fields)
            {
                if (!allowed.ContainsKey(field)) allowed.Add(field, field);
            }
            var selected = new Dictionary<string, object>(comparer);
            foreach (var pair in body)
            {
                // FormReader can capture "flag&answer=value" as one field named "flag&answer".
                if (form && pair.Key.IndexOf('&') >= 0) return null;
                if (!allowed.TryGetValue(pair.Key, out var name)) continue;
                if (pair.Value is string || pair.Value is bool)
                {
                    selected[name] = pair.Value;
                }
                else if (pair.Value is long || pair.Value is double)
                {
                    var number = Convert.ToDouble(pair.Value);
                    if (Math.Abs(number) <= 9007199254740991d) selected[name] = number;
                }
            }
            return selected;
        }
    }
}
