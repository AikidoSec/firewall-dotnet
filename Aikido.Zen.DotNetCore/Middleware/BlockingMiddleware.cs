using System.Web; // Import for HTML encoding
using Aikido.Zen.Core;
using Aikido.Zen.Core.Helpers;
using Aikido.Zen.Core.Models;
using Microsoft.AspNetCore.Http;

namespace Aikido.Zen.DotNetCore.Middleware
{
    /// <summary>
    /// This middleware is used to block incoming requests based on the firewall's configuration
    /// </summary>
    internal class BlockingMiddleware : IMiddleware
    {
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

            try
            {
                LogHelper.DebugLog(Agent.Logger, "Checking if request should be blocked");
                var agentContext = agent.Context;

                if (agentContext.IsBlocked(aikidoContext, out var reason))
                {
                    agentContext.AddAbortedRequest();
                    var response = AgentContext.GetBlockResponse(reason, aikidoContext.RemoteAddress);
                    if (response.ContentType != null)
                    {
                        context.Response.ContentType = response.ContentType;
                    }

                    context.Response.StatusCode = 403;
                    LogHelper.DebugLog(Agent.Logger, $"Request blocked: {HttpUtility.HtmlEncode(reason)}");
                    await context.Response.WriteAsync(HttpUtility.HtmlEncode(response.Body));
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
            }
            catch (Exception ex)
            {
                LogHelper.ErrorLog(Agent.Logger, $"Error blocking request: {ex.Message}");
            }

            await next(context);
        }

        internal static string GetRetryAfterHeaderValue(RateLimitingConfig config)
        {
            return Math.Ceiling(config.WindowSizeInMS / 1000.0).ToString();
        }
    }
}
