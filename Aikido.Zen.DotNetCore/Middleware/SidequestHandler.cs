using Aikido.Zen.Core;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;

namespace Aikido.Zen.DotNetCore.Middleware
{
    internal static class SidequestHandler
    {
        internal static async Task TryServeSidequestAsync(this HttpContext http, Context context, Agent agent)
        {
            var settings = agent.GetSidequestSettingsForRequest(context);
            var response = http.Response;
            if (settings == null || response.HasStarted) return;

            var rawTarget = http.Features.Get<IHttpRequestFeature>()?.RawTarget;
            var decoy = await agent.Sidequest.GetDecoyAsync(context, settings, rawTarget, http.Request.ContentType, http.RequestAborted);
            if (decoy == null || response.HasStarted) return;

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
        }
    }
}
