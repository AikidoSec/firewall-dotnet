using System.Web; // Import for HTML encoding
using Aikido.Zen.Core;
using Aikido.Zen.Core.Api;
using Aikido.Zen.Core.Helpers;
using Aikido.Zen.Core.Models;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;

namespace Aikido.Zen.DotNetCore.Middleware
{
    /// <summary>
    /// This middleware is used to block incoming requests based on the firewall's configuration
    /// </summary>
    internal class BlockingMiddleware : IMiddleware
    {
        private static readonly HashSet<string> ManagedHeaders = new(StringComparer.OrdinalIgnoreCase)
        {
            "Cache-Control", "Content-Length", "Transfer-Encoding", "Trailer", "Connection",
            "Keep-Alive", "Proxy-Authenticate", "Proxy-Authorization", "TE", "Upgrade"
        };

        public async Task InvokeAsync(HttpContext context, RequestDelegate next)
        {
            var aikidoContext = context.Items["Aikido.Zen.Context"] as Context;
            var agent = Agent.Instance;
            agent.SetBlockingMiddlewareInstalled(true);
            if (Context.IsNullOrBypassed(aikidoContext))
            {
                await next(context);
                return;
            }

            SidequestResponse decoy = null;
            try
            {
                LogHelper.DebugLog(Agent.Logger, "Checking if request should be blocked");
                var agentContext = agent.Context;

                // block the request if the user is blocked
                if (agentContext.IsBlocked(aikidoContext, out var reason))
                {
                    agentContext.AddAbortedRequest();
                    context.Response.StatusCode = 403;
                    LogHelper.DebugLog(Agent.Logger, $"Request blocked: {HttpUtility.HtmlEncode(reason)}");
                    await context.Response.WriteAsync($"Your request is blocked: {HttpUtility.HtmlEncode(reason)}");
                    return;
                }

                // Check if rate limiting should be applied
                var remoteAddress = HttpUtility.HtmlEncode(aikidoContext.RemoteAddress); // HTML escape the remote address

                // Use the helper to check all rate limiting rules
                var (isAllowed, effectiveConfig) = RateLimitingHelper.IsRequestAllowed(aikidoContext, agentContext.Config.Endpoints, agentContext.Config);

                if (!isAllowed)
                {
                    agentContext.AddRateLimitedRequest();
                    context.Response.StatusCode = 429;

                    if (effectiveConfig != null)
                    {
                        context.Response.Headers.Add("Retry-After", GetRetryAfterHeaderValue(effectiveConfig));
                    }

                    await context.Response.WriteAsync($"You are rate limited by Aikido firewall. (Your IP: {remoteAddress})");
                    return;
                }

                if (!context.Response.HasStarted)
                {
                    var target = context.Features.Get<IHttpRequestFeature>()?.RawTarget;
                    decoy = await agent.GetSidequestResponseAsync(aikidoContext, target, context.Request.Headers, context.RequestAborted);
                }
            }
            catch (Exception ex)
            {
                LogHelper.ErrorLog(Agent.Logger, $"Error blocking request: {ex.Message}");
            }
            if (decoy == null || context.Response.HasStarted)
            {
                await next(context);
                return;
            }

            aikidoContext.ServedSidequest = true;
            await WriteDecoyAsync(context, decoy);
        }

        private static async Task WriteDecoyAsync(HttpContext context, SidequestResponse decoy)
        {
            var response = context.Response;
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
            if (decoy.Body.Length > 0 && !HttpMethods.IsHead(context.Request.Method))
            {
                await response.Body.WriteAsync(decoy.Body, context.RequestAborted);
            }
        }

        internal static string GetRetryAfterHeaderValue(RateLimitingConfig config)
        {
            return Math.Ceiling(config.WindowSizeInMS / 1000.0).ToString();
        }
    }
}
