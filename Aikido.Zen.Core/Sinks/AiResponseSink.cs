using System;
using System.Net.Http;
using System.Text.Json;
using System.Threading.Tasks;

namespace Aikido.Zen.Core.Sinks
{
    internal static class AiResponseSink
    {
        private const int MaxResponseBytes = 2 * 1024 * 1024;

        [SinkPostfix(typeof(HttpClient), "SendAsync", "System.Net.Http.HttpRequestMessage", "System.Net.Http.HttpCompletionOption", "System.Threading.CancellationToken")]
        internal static void OnBufferedResponse(HttpRequestMessage request, HttpCompletionOption completionOption, ref Task<HttpResponseMessage> __result)
        {
            if (completionOption == HttpCompletionOption.ResponseContentRead && request?.Method == HttpMethod.Post &&
                OutboundRequestStateStore.TryGetHttpRequestState(request, out var state) &&
                state.TargetUri.AbsolutePath.EndsWith("/responses", StringComparison.Ordinal))
            {
                __result = RecordAiUsage(__result, state);
            }
        }

        private static async Task<HttpResponseMessage> RecordAiUsage(Task<HttpResponseMessage> task, OutboundRequestState state)
        {
            var response = await task.ConfigureAwait(false);
            try
            {
                if (!response.IsSuccessStatusCode || Context.IsBypassed(state.Context)) return response;

                var headers = response.Content?.Headers;
                var mediaType = headers?.ContentType?.MediaType;
                if (mediaType == null || (!mediaType.Equals("application/json", StringComparison.OrdinalIgnoreCase) &&
                    !mediaType.EndsWith("+json", StringComparison.OrdinalIgnoreCase)))
                    return response;

                // Reading ContentLength can add the header to a buffered response.
                if (headers.Contains("Content-Length") && headers.ContentLength > MaxResponseBytes) return response;
                var bytes = await response.Content.ReadAsByteArrayAsync().ConfigureAwait(false);
                if (bytes.Length > MaxResponseBytes) return response;

                using (var json = JsonDocument.Parse(bytes))
                {
                    var root = json.RootElement;
                    if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("model", out var value) ||
                        value.ValueKind != JsonValueKind.String) return response;
                    var model = value.GetString();
                    if (string.IsNullOrWhiteSpace(model) || model.Length > 256) return response;

                    root.TryGetProperty("usage", out var usage);
                    var uri = state.TargetUri;
                    Agent.Instance.Context.OnAiCall(uri.Scheme + "://" + uri.Authority, model,
                        Tokens(usage, "input_tokens"), Tokens(usage, "output_tokens"), state.Context?.Route);
                }
            }
            catch (Exception)
            {
                // Invalid telemetry must not affect the caller's response.
            }
            return response;
        }

        private static long Tokens(JsonElement usage, string name) =>
            usage.ValueKind == JsonValueKind.Object && usage.TryGetProperty(name, out var value) &&
            value.ValueKind == JsonValueKind.Number && value.TryGetUInt32(out var count) ? count : 0;
    }
}
