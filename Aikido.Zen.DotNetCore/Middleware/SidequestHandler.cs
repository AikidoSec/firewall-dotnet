using System.Diagnostics;
using Aikido.Zen.Core;
using Aikido.Zen.Core.Api;
using Aikido.Zen.Core.Helpers;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;

namespace Aikido.Zen.DotNetCore.Middleware
{
    internal static class SidequestHandler
    {
        private static readonly HashSet<string> ManagedHeaders = new(StringComparer.OrdinalIgnoreCase)
        {
            "Cache-Control", "Content-Length", "Transfer-Encoding", "Trailer", "Connection",
            "Keep-Alive", "Proxy-Authenticate", "Proxy-Authorization", "TE", "Upgrade"
        };
        private static readonly object InflightLock = new();
        private static int _inflight;

        internal static async Task<bool> TryServeSidequestAsync(this HttpContext http, Context context, Agent agent)
        {
            var sidequest = agent.Sidequest;
            var settings = sidequest.GetSettingsForIp(context.RemoteAddress);
            if (settings == null || http.Response.HasStarted || agent.Context.Config.IsProtectionDisabledForEndpoint(context))
            {
                return false;
            }

            var path = GetRawPath(http.Features.Get<IHttpRequestFeature>()?.RawTarget);
            if (path == null) return false;

            var elapsed = Stopwatch.StartNew();
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(sidequest.Shutdown, http.RequestAborted);
            bool WithinDeadline() => !deadline.IsCancellationRequested && elapsed.ElapsedMilliseconds < settings.ResponseTimeoutMs;

            lock (InflightLock)
            {
                if (_inflight >= settings.MaxInflightRequests) return false;
                _inflight++;
            }
            SidequestDecoy decoy;
            try
            {
                deadline.CancelAfter(settings.ResponseTimeoutMs);
                var token = EnvironmentHelper.Token;
                var action = await sidequest.RuntimeApi.GetSidequestResponse(token, context.RemoteAddress, context.User?.Id,
                    context.Method, path, deadline.Token);
                if (action is SidequestFormContinuation form)
                {
                    if (!WithinDeadline()) return false;
                    var fields = await http.Request.ReadSidequestFormAsync(form.BodyFields, settings.MaxBodySizeBytes, deadline.Token);
                    if (fields == null || !WithinDeadline()) return false;
                    action = await sidequest.RuntimeApi.SubmitSidequestForm(token, context.RemoteAddress, form.ContinuationId, fields, deadline.Token);
                }
                decoy = action as SidequestDecoy;
            }
            catch (Exception)
            {
                return false;
            }
            finally
            {
                lock (InflightLock) _inflight--;
            }

            var response = http.Response;
            if (decoy == null || !WithinDeadline() || response.HasStarted) return false;

            context.ServedSidequest = true;
            response.StatusCode = decoy.Status;
            foreach (var header in decoy.Headers)
            {
                if (!ManagedHeaders.Contains(header.Key))
                {
                    response.Headers[header.Key] = header.Value;
                }
            }
            response.Headers.Remove("Transfer-Encoding");
            response.Headers.Remove("Trailer");
            response.Headers["Cache-Control"] = "no-store";
            response.ContentLength = decoy.Status == 204 || decoy.Status == 304 ? null : decoy.Body.Length;
            if (decoy.Body.Length > 0 && !HttpMethods.IsHead(http.Request.Method))
            {
                await response.Body.WriteAsync(decoy.Body, http.RequestAborted);
            }
            return true;
        }

        private static string GetRawPath(string rawTarget)
        {
            if (string.IsNullOrEmpty(rawTarget)) return null;
            var end = rawTarget.IndexOfAny(new[] { '?', '#' });
            var path = end < 0 ? rawTarget : rawTarget.Substring(0, end);
            if (path.StartsWith("/", StringComparison.Ordinal) || path == "*")
            {
                return path;
            }
            if (!path.StartsWith("http://", StringComparison.OrdinalIgnoreCase) &&
                !path.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }
            var slash = path.IndexOf('/', path.IndexOf("://", StringComparison.Ordinal) + 3);
            return slash < 0 ? "/" : path.Substring(slash);
        }
    }
}
