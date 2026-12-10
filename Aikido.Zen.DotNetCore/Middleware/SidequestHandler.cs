using Aikido.Zen.Core;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;

namespace Aikido.Zen.DotNetCore.Middleware
{
    internal static class SidequestHandler
    {
        internal static async Task<bool> TryServeSidequestAsync(this HttpContext http, Context context, Agent agent)
        {
            var sidequest = agent.Sidequest;
            var settings = sidequest.GetSettingsForIp(context.RemoteAddress);
            if (settings == null || http.Response.HasStarted || agent.Context.Config.IsProtectionDisabledForEndpoint(context))
            {
                return false;
            }

            var rawTarget = http.Features.Get<IHttpRequestFeature>()?.RawTarget;
            var decoy = await sidequest.GetDecoyAsync(context, settings, rawTarget, http.Request.ContentType, http.RequestAborted);
            var response = http.Response;
            if (decoy == null || response.HasStarted) return false;

            context.ServedSidequest = true;
            response.StatusCode = decoy.Status;
            foreach (var header in decoy.HeadersToForward)
            {
                response.Headers[header.Key] = header.Value;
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
