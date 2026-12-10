using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using Aikido.Zen.Core.Helpers;

namespace Aikido.Zen.Core.Api
{
    internal abstract class SidequestAction
    {
        internal static SidequestAction Parse(JsonElement root, JsonSerializerOptions options)
        {
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("kind", out var kind) || kind.ValueKind != JsonValueKind.String)
            {
                return null;
            }

            switch (kind.GetString())
            {
                case "decoy":
                    var decoy = root.Deserialize<SidequestDecoy>(options);
                    if (decoy.Status < 200 || decoy.Status > 599 || decoy.Body == null ||
                        decoy.Headers == null || !decoy.Headers.All(IsValidHeader))
                    {
                        return null;
                    }
                    var bodyForbidden = decoy.Status == 204 || decoy.Status == 205 || decoy.Status == 304;
                    return bodyForbidden && decoy.Body.Length != 0 ? null : decoy;
                case "form":
                    var form = root.Deserialize<SidequestFormContinuation>(options);
                    if (string.IsNullOrEmpty(form.ContinuationId) || form.BodyFields == null || Array.Exists(form.BodyFields, field => field == null))
                    {
                        return null;
                    }
                    return form;
                default:
                    return null;
            }
        }

        private static bool IsValidHeader(KeyValuePair<string, string> header) =>
            header.Key.Length > 0 && header.Key.All(ContentTypeHelper.IsTokenChar)
            && header.Value != null && header.Value.All(c => c == '\t' || (c >= ' ' && c <= '~'));
    }

    internal sealed class SidequestDecoy : SidequestAction
    {
        private static readonly HashSet<string> ManagedHeaders = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "Cache-Control", "Content-Length", "Transfer-Encoding", "Trailer", "Connection",
            "Keep-Alive", "Proxy-Authenticate", "Proxy-Authorization", "TE", "Upgrade"
        };

        public int Status { get; set; }
        public Dictionary<string, string> Headers { get; set; }
        internal IEnumerable<KeyValuePair<string, string>> HeadersToForward => Headers.Where(header => !ManagedHeaders.Contains(header.Key));
        [JsonPropertyName("bodyBase64")]
        public byte[] Body { get; set; } = Array.Empty<byte>();
    }

    internal sealed class SidequestFormContinuation : SidequestAction
    {
        public string ContinuationId { get; set; }
        public string[] BodyFields { get; set; }
    }
}
