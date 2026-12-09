using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using Aikido.Zen.Core.Helpers;
using Aikido.Zen.Core.Realtime;

namespace Aikido.Zen.Core.Api
{
    internal class RuntimeAPIClient : IRuntimeAPIClient
    {
        private const int MaxSidequestResponseBytes = 2 * 1024 * 1024;
        private static readonly TimeSpan SseReadTimeout = TimeSpan.FromSeconds(70);
        private readonly HttpClient _httpClient;
        private readonly Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> _sendSidequest;
        private static readonly JsonSerializerOptions SidequestJsonOptions = new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
        };

        // These calls run inside an app request. Using the handler directly keeps them out of the app's outbound HTTP sinks.
        private static readonly HttpMessageInvoker SidequestTransport = new HttpMessageInvoker(new HttpClientHandler
        {
            AllowAutoRedirect = false,
            UseCookies = false,
            AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate
        });

        public RuntimeAPIClient()
        {
            _httpClient = ApiClientHttpClientFactory.Create();
            _sendSidequest = SidequestTransport.SendAsync;
        }

        public RuntimeAPIClient(HttpClient httpClient)
        {
            _httpClient = httpClient ?? throw new ArgumentNullException(nameof(httpClient));
            _sendSidequest = (request, token) => httpClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token);
        }

        public async Task<ConfigLastUpdatedAPIResponse> GetConfigLastUpdated(string token, CancellationToken cancellationToken)
        {
            try
            {
                var request = APIHelper.CreateRequest(token, new Uri(EnvironmentHelper.AikidoUrl), "config", HttpMethod.Get);
                var response = await _httpClient.SendAsync(request, cancellationToken);
                return APIHelper.ToAPIResponse<ConfigLastUpdatedAPIResponse>(response);
            }
            catch (TaskCanceledException ex)
            {
                LogHelper.WarningLog(Agent.Logger, ex, "Failed to retrieve config last updated (possible timeout)");
                return new ConfigLastUpdatedAPIResponse { Success = false, Error = "timeout" };
            }
            catch (Exception ex)
            {
                LogHelper.WarningLog(Agent.Logger, ex, "Failed to retrieve config last updated");
                return new ConfigLastUpdatedAPIResponse { Success = false, Error = "unknown_error" };
            }
        }

        public async Task<ReportingAPIResponse> GetConfig(string token, CancellationToken cancellationToken)
        {
            try
            {
                var request = APIHelper.CreateRequest(token, new Uri(EnvironmentHelper.AikidoUrl), "/api/runtime/config", HttpMethod.Get);
                var response = await _httpClient.SendAsync(request, cancellationToken);
                return APIHelper.ToAPIResponse<ReportingAPIResponse>(response);
            }
            catch (TaskCanceledException ex)
            {
                LogHelper.WarningLog(Agent.Logger, ex, "Failed to retrieve config (possible timeout)");
                return new ReportingAPIResponse { Success = false, Error = "timeout" };
            }
            catch (Exception ex)
            {
                LogHelper.WarningLog(Agent.Logger, ex, "Failed to retrieve config");
                return new ReportingAPIResponse { Success = false, Error = "unknown_error" };
            }
        }

        public async Task<SidequestConfigResponse> GetSidequestConfig(string token, CancellationToken cancellationToken)
        {
            using (var request = APIHelper.CreateRequest(token, new Uri(EnvironmentHelper.AikidoUrl),
                "/api/runtime/sidequest/config", HttpMethod.Get))
            using (var response = await _httpClient.SendAsync(request, cancellationToken).ConfigureAwait(false))
            {
                if (response.StatusCode != HttpStatusCode.OK)
                {
                    return null;
                }

                var json = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
                return JsonSerializer.Deserialize<SidequestConfigResponse>(json, ZenApi.JsonSerializerOptions);
            }
        }

        public Task<SidequestAction> GetSidequestResponse(string token, string ipAddress, string userId,
            string method, string path, CancellationToken cancellationToken)
        {
            return PostSidequest(token, "/api/runtime/sidequest/response", new { ipAddress, userId, method, path }, cancellationToken);
        }

        public async Task<SidequestDecoy> SubmitSidequestForm(string token, string ipAddress, string continuationId,
            Dictionary<string, object> bodyFields, CancellationToken cancellationToken)
        {
            var action = await PostSidequest(token, "/api/runtime/sidequest/submit",
                new { ipAddress, continuationId, bodyFields }, cancellationToken).ConfigureAwait(false);
            return action as SidequestDecoy;
        }

        private async Task<SidequestAction> PostSidequest(string token, string path, object payload, CancellationToken cancellationToken)
        {
            var content = new StringContent(JsonSerializer.Serialize(payload, SidequestJsonOptions), Encoding.UTF8, "application/json");
            using (var request = APIHelper.CreateRequest(token, new Uri(EnvironmentHelper.AikidoUrl), path, HttpMethod.Post, content))
            using (var response = await _sendSidequest(request, cancellationToken).ConfigureAwait(false))
            {
                if (response.StatusCode != HttpStatusCode.OK || response.Content.Headers.ContentLength > MaxSidequestResponseBytes)
                {
                    return null;
                }
                try
                {
                    using (var stream = await response.Content.ReadAsStreamAsync().ConfigureAwait(false))
                    using (var json = await ReadSidequestJson(stream, cancellationToken).ConfigureAwait(false))
                    {
                        return json == null ? null : SidequestAction.Parse(json.RootElement, SidequestJsonOptions);
                    }
                }
                catch (JsonException)
                {
                    return null;
                }
            }
        }

        private static async Task<JsonDocument> ReadSidequestJson(Stream stream, CancellationToken cancellationToken)
        {
            using (var body = new MemoryStream())
            {
                var buffer = new byte[8192];
                while (true)
                {
                    var remaining = MaxSidequestResponseBytes - (int)body.Length;
                    var read = await stream.ReadAsync(buffer, 0, Math.Min(buffer.Length, remaining + 1), cancellationToken).ConfigureAwait(false);
                    if (read > remaining) return null;
                    if (read == 0) break;
                    body.Write(buffer, 0, read);
                }

                body.Position = 0;
                return JsonDocument.Parse(body);
            }
        }

        public async Task<HttpStatusCode> SubscribeToConfigUpdates(
            string token,
            Func<long, Task> onUpdate,
            Action<SidequestIpChanges> onIpChanges,
            CancellationToken cancellationToken)
        {
            using (var request = APIHelper.CreateRequest(
                token,
                new Uri(EnvironmentHelper.AikidoUrl),
                "/api/runtime/stream",
                HttpMethod.Get))
            {
                request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("text/event-stream"));
                request.Headers.AcceptEncoding.Clear();
                request.Headers.CacheControl = new CacheControlHeaderValue { NoCache = true };

                // ResponseHeadersRead limits HttpClient.Timeout to receiving the headers;
                // stream inactivity is handled separately by SseReadTimeout.
                using (var response = await _httpClient.SendAsync(
                    request,
                    HttpCompletionOption.ResponseHeadersRead,
                    cancellationToken).ConfigureAwait(false))
                {
                    if (!response.IsSuccessStatusCode)
                    {
                        return response.StatusCode;
                    }

                    using (var stream = await response.Content.ReadAsStreamAsync().ConfigureAwait(false))
                    using (var reader = new StreamReader(stream))
                    {
                        var parser = new SseParser();

                        while (!cancellationToken.IsCancellationRequested)
                        {
                            var line = await WaitForLineOrTimeout(
                                reader.ReadLineAsync(),
                                cancellationToken,
                                SseReadTimeout).ConfigureAwait(false);
                            if (line == null)
                            {
                                return response.StatusCode;
                            }

                            if (!parser.TryProcessLine(line, out var eventName, out var data))
                            {
                                continue;
                            }

                            try
                            {
                                if (eventName == "sidequest-ips-changed")
                                {
                                    var changes = JsonSerializer.Deserialize<SidequestIpChanges>(data, ZenApi.JsonSerializerOptions);
                                    onIpChanges(changes);
                                }
                                else if (eventName == "config-updated")
                                {
                                    var payload = JsonSerializer.Deserialize<ConfigLastUpdatedAPIResponse>(data, ZenApi.JsonSerializerOptions);
                                    if (payload != null)
                                    {
                                        await onUpdate(payload.ConfigUpdatedAt).ConfigureAwait(false);
                                    }
                                }
                            }
                            catch (JsonException ex)
                            {
                                LogHelper.DebugLog(
                                    Agent.Logger,
                                    ex,
                                    "Ignoring invalid realtime config update payload");
                            }
                        }
                    }

                    return response.StatusCode;
                }
            }
        }

        internal static async Task<string> WaitForLineOrTimeout(
            Task<string> readTask,
            CancellationToken cancellationToken,
            TimeSpan timeout)
        {
            using (var timeoutSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
            {
                var timeoutTask = Task.Delay(timeout, timeoutSource.Token);
                var completedTask = await Task.WhenAny(readTask, timeoutTask).ConfigureAwait(false);

                if (completedTask == readTask)
                {
                    timeoutSource.Cancel();
                    return await readTask.ConfigureAwait(false);
                }
            }

            cancellationToken.ThrowIfCancellationRequested();
            throw new TimeoutException("Realtime config connection did not receive data before the read timeout");
        }
    }
}
