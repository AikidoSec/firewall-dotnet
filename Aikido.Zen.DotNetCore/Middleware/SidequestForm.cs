using Aikido.Zen.Core;
using Microsoft.AspNetCore.Http;
using Microsoft.Net.Http.Headers;

namespace Aikido.Zen.DotNetCore.Middleware
{
    internal static class SidequestForm
    {
        internal static Dictionary<string, object> GetSidequestFields(this HttpRequest request, Context context, string[] fields, int limit)
        {
            if (context.ParsedBody is not Dictionary<string, object> body || context.HasRepeatedFormFields ||
                context.Body?.CanSeek != true || context.Body.Length > limit || request.Headers.ContainsKey(HeaderNames.ContentEncoding) ||
                request.Headers[HeaderNames.ContentType].Count != 1)
            {
                return null;
            }

            var type = request.GetTypedHeaders().ContentType;
            if (type == null) return null;
            var charset = HeaderUtilities.RemoveQuotes(type.Charset);
            if (charset.HasValue && !charset.Equals("utf-8", StringComparison.OrdinalIgnoreCase)) return null;

            var form = type.MediaType.Equals("application/x-www-form-urlencoded", StringComparison.OrdinalIgnoreCase);
            if (!form && !type.MediaType.Equals("application/json", StringComparison.OrdinalIgnoreCase)) return null;

            var comparer = form ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
            var allowed = new HashSet<string>(fields, comparer);
            var selected = new Dictionary<string, object>(comparer);
            foreach (var pair in body)
            {
                // FormReader can capture "flag&answer=value" as one field named "flag&answer".
                if (form && pair.Key.Contains('&')) return null;
                if (!allowed.TryGetValue(pair.Key, out var name)) continue;
                if (pair.Value is string or bool)
                {
                    selected[name] = pair.Value;
                }
                else if (pair.Value is long or double)
                {
                    var number = Convert.ToDouble(pair.Value);
                    if (Math.Abs(number) <= 9007199254740991d) selected[name] = number;
                }
            }
            return selected;
        }
    }
}
