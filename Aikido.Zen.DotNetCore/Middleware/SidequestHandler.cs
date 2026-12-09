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

            var rawTarget = http.Features.Get<IHttpRequestFeature>()?.RawTarget;
            if (rawTarget?.StartsWith('/') != true) return false;

            lock (InflightLock)
            {
                if (_inflight >= settings.MaxInflightRequests) return false;
                _inflight++;
            }
            SidequestDecoy decoy;
            try
            {
                var elapsed = Stopwatch.StartNew();
                using var deadline = CancellationTokenSource.CreateLinkedTokenSource(sidequest.Shutdown, http.RequestAborted);
                deadline.CancelAfter(settings.ResponseTimeoutMs);
                bool WithinDeadline() => !deadline.IsCancellationRequested && elapsed.ElapsedMilliseconds < settings.ResponseTimeoutMs;

                var end = rawTarget.AsSpan().IndexOfAny('?', '#');
                var path = end < 0 ? rawTarget : rawTarget[..end];
                var token = EnvironmentHelper.Token;
                var action = await sidequest.RuntimeApi.GetSidequestResponse(token, context.RemoteAddress, context.User?.Id,
                    context.Method, path, deadline.Token);
                if (action is SidequestFormContinuation form)
                {
                    if (!WithinDeadline()) return false;
                    var fields = http.Request.GetSidequestFields(context, form.BodyFields, settings.MaxBodySizeBytes);
                    if (fields == null || !WithinDeadline()) return false;
                    action = await sidequest.RuntimeApi.SubmitSidequestForm(token, context.RemoteAddress, form.ContinuationId, fields, deadline.Token);
                }
                decoy = action as SidequestDecoy;
                if (decoy == null || !WithinDeadline()) return false;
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
            if (response.HasStarted) return false;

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
    }
}
