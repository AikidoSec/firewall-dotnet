using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Aikido.Zen.Core.Helpers;
using Microsoft.Extensions.Primitives;

namespace Aikido.Zen.Core.Sidequest
{
    internal static class SidequestForm
    {
        private static readonly UTF8Encoding Utf8 = new UTF8Encoding(false, true);

        internal static async Task<Dictionary<string, object>> ReadAsync(Stream body, IDictionary<string, StringValues> headers,
            string[] fields, int limit, CancellationToken cancellationToken)
        {
            if (body == null || !body.CanSeek || !headers.TryGetValue("Content-Type", out var contentType) ||
                contentType.Count != 1 || !MediaTypeHeaderValue.TryParse(contentType[0], out var type))
            {
                return null;
            }

            if (type.CharSet != null && !string.Equals(type.CharSet.Trim('"'), "utf-8", StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            if (headers.TryGetValue("Content-Encoding", out var encoding) &&
                (encoding.Count != 1 || !string.Equals(encoding[0], "identity", StringComparison.OrdinalIgnoreCase)))
            {
                return null;
            }

            var json = string.Equals(type.MediaType, "application/json", StringComparison.OrdinalIgnoreCase);
            if (!json && !string.Equals(type.MediaType, "application/x-www-form-urlencoded", StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            var bytes = new byte[limit + 1];
            var count = 0;
            var position = body.Position;
            try
            {
                body.Position = 0;
                while (count < bytes.Length)
                {
                    var read = await body.ReadAsync(bytes, count, bytes.Length - count, cancellationToken).ConfigureAwait(false);
                    if (read == 0) break;
                    count += read;
                }
            }
            finally
            {
                body.Position = position;
            }

            if (count > limit) return null;
            var allowed = new HashSet<string>(fields, StringComparer.Ordinal);
            return json ? ReadJson(bytes, count, allowed) : ReadUrlEncoded(bytes, count, allowed);
        }

        private static Dictionary<string, object> ReadJson(byte[] bytes, int count, HashSet<string> allowed)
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

        private static Dictionary<string, object> ReadUrlEncoded(byte[] bytes, int count, HashSet<string> allowed)
        {
            var values = new Dictionary<string, object>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            for (var start = 0; start < count;)
            {
                var end = Array.IndexOf(bytes, (byte)'&', start, count - start);
                if (end < 0) end = count;
                if (end > start)
                {
                    var equals = Array.IndexOf(bytes, (byte)'=', start, end - start);
                    if (equals < 0) equals = end;
                    var key = Decode(bytes, start, equals);
                    var value = Decode(bytes, Math.Min(equals + 1, end), end);
                    if (!seen.Add(key)) return null;
                    if (allowed.Contains(key)) values.Add(key, value);
                }
                start = end + 1;
            }
            return values;
        }

        private static string Decode(byte[] bytes, int start, int end)
        {
            for (var i = start; i < end; i++)
            {
                if (bytes[i] == '%' && (i + 2 >= end || !Uri.IsHexDigit((char)bytes[i + 1]) || !Uri.IsHexDigit((char)bytes[i + 2])))
                {
                    throw new FormatException("Invalid form encoding");
                }
            }
            return Utf8.GetString(WebUtility.UrlDecodeToBytes(bytes, start, end - start));
        }
    }
}
