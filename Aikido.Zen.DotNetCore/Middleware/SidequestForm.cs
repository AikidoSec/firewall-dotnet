using System;
using System.Collections.Generic;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Aikido.Zen.Core.Helpers;
using Microsoft.AspNetCore.Http;
using Microsoft.Net.Http.Headers;

namespace Aikido.Zen.DotNetCore.Middleware
{
    internal static class SidequestForm
    {
        private static readonly UTF8Encoding Utf8 = new UTF8Encoding(false, true);

        internal static async Task<Dictionary<string, object>> ReadSidequestFormAsync(this HttpRequest request,
            string[] fields, int limit, CancellationToken cancellationToken)
        {
            var body = request.Body;
            if (!body.CanSeek || request.Headers.ContainsKey(HeaderNames.ContentEncoding) || request.Headers[HeaderNames.ContentType].Count != 1)
            {
                return null;
            }

            var type = request.GetTypedHeaders().ContentType;
            if (type == null)
            {
                return null;
            }
            var charset = HeaderUtilities.RemoveQuotes(type.Charset);
            if (charset.HasValue && !charset.Equals("utf-8", StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }
            var json = type.MediaType.Equals("application/json", StringComparison.OrdinalIgnoreCase);
            if (!json && !type.MediaType.Equals("application/x-www-form-urlencoded", StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            var position = body.Position;
            try
            {
                body.Position = 0;
                using var buffer = await HttpHelper.ReadBodyWithinLimitAsync(body, limit, cancellationToken).ConfigureAwait(false);
                if (buffer == null) return null;
                return json
                    ? ReadJson(buffer.GetBuffer(), (int)buffer.Length, fields)
                    : await ReadUrlEncodedAsync(buffer, fields, cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                body.Position = position;
            }
        }

        private static Dictionary<string, object> ReadJson(byte[] bytes, int count, string[] allowed)
        {
            var values = new Dictionary<string, object>();
            Utf8.GetCharCount(bytes, 0, count);
            using (var document = JsonDocument.Parse(new ReadOnlyMemory<byte>(bytes, 0, count)))
            {
                var root = document.RootElement;
                if (root.ValueKind != JsonValueKind.Object) return null;
                foreach (var field in allowed)
                {
                    if (!root.TryGetProperty(field, out var value)) continue;
                    switch (value.ValueKind)
                    {
                        case JsonValueKind.Number when value.TryGetDouble(out var number) && Math.Abs(number) <= 9007199254740991d:
                            values[field] = number;
                            break;
                        case JsonValueKind.String:
                        case JsonValueKind.True:
                        case JsonValueKind.False:
                            values[field] = JsonHelper.ToJsonObj(value);
                            break;
                    }
                }
            }
            return values;
        }

        private static async Task<Dictionary<string, object>> ReadUrlEncodedAsync(MemoryStream buffer, string[] fields, CancellationToken cancellationToken)
        {
            var bytes = buffer.GetBuffer();
            var count = (int)buffer.Length;
            for (var i = 0; i < count; i++)
            {
                if (bytes[i] == '%' && (count - i < 3 || !Uri.IsHexDigit((char)bytes[i + 1]) || !Uri.IsHexDigit((char)bytes[i + 2])))
                    return null;
            }
            Utf8.GetCharCount(WebUtility.UrlDecodeToBytes(bytes, 0, count));

            var formRequest = new DefaultHttpContext().Request;
            formRequest.ContentType = "application/x-www-form-urlencoded";
            formRequest.Body = buffer;
            var form = await formRequest.ReadFormAsync(cancellationToken).ConfigureAwait(false);
            if (form.Any(pair => pair.Value.Count != 1)) return null;

            var values = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
            foreach (var field in fields)
            {
                if (form.TryGetValue(field, out var value)) values[field] = value[0];
            }
            return values;
        }
    }
}
