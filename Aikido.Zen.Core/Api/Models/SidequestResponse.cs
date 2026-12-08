using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Serialization;
using Aikido.Zen.Core.Helpers;

namespace Aikido.Zen.Core.Api
{
    internal sealed class SidequestResponse
    {
        public string Kind { get; set; }
        public int Status { get; set; }
        public Dictionary<string, string> Headers { get; set; }
        [JsonPropertyName("bodyBase64")]
        public byte[] Body { get; set; } = Array.Empty<byte>();
        public string ContinuationId { get; set; }
        public string[] BodyFields { get; set; }

        internal bool IsForm => Kind == "form" && !string.IsNullOrEmpty(ContinuationId)
            && BodyFields != null && Array.TrueForAll(BodyFields, field => field != null);

        internal bool IsDecoy => Kind == "decoy" && Status >= 200 && Status <= 599 && Body != null
            && (Body.Length == 0 || (Status != 204 && Status != 205 && Status != 304))
            && Headers != null && Headers.All(IsValidHeader);

        private static bool IsValidHeader(KeyValuePair<string, string> header) =>
            header.Key.Length > 0 && header.Key.All(ContentTypeHelper.IsTokenChar)
            && header.Value != null && header.Value.All(c => c == '\t' || (c >= ' ' && c <= '~'));
    }
}
