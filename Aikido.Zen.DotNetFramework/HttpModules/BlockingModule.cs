using System;
using System.Web;
using Aikido.Zen.Core;
using Aikido.Zen.Core.Helpers;
using Aikido.Zen.Core.Models;
using Context = Aikido.Zen.Core.Context;

namespace Aikido.Zen.DotNetFramework.HttpModules
{
    /// <summary>
    /// This Http module is used to block incoming requests based on the firewall's configuration
    /// </summary>
    internal class BlockingModule : IHttpModule
    {
        public void Dispose()
        {
            // Nothing to dispose
        }

        public void Init(HttpApplication context)
        {
            LogHelper.DebugLog(Agent.Logger, "BlockingModule initialized");
            context.PostAuthorizeRequest += Context_PostAuthorizeRequest;
        }

        private void Context_PostAuthorizeRequest(object sender, EventArgs e)
        {
            var application = (HttpApplication)sender;
            HandleBlocking(application.Context, application.CompleteRequest);
        }

        internal static void HandleBlocking(HttpContext httpContext, Action completeRequest)
        {
            var aikidoContext = Zen.GetContext();
            try
            {
                LogHelper.DebugLog(Agent.Logger, "Checking if request needs to be blocked");
                var agent = Agent.Instance;
                var agentContext = agent.Context;

                agent.SetBlockingMiddlewareInstalled(true);

                // If the context is missing or bypassed, skip blocking checks
                if (Context.IsNullOrBypassed(aikidoContext))
                {
                    return;
                }

                if (agentContext.IsBlocked(aikidoContext, out var reason))
                {
                    agentContext.AddAbortedRequest();
                    var response = AgentContext.GetBlockResponse(reason, aikidoContext.RemoteAddress);
                    if (response.ContentType != null)
                    {
                        httpContext.Response.ContentType = response.ContentType;
                    }

                    LogHelper.DebugLog(Agent.Logger, $"Request blocked: {HttpUtility.HtmlEncode(reason)}");
                    CompleteRequestWithResponse(
                        httpContext,
                        403,
                        HttpUtility.HtmlEncode(response.Body),
                        completeRequest);
                    return;
                }

                // Use the helper to check all rate limiting rules
                var (isAllowed, effectiveConfig) = RateLimitingHelper.IsRequestAllowed(aikidoContext, agentContext.Config.Endpoints, agentContext.Config);

                if (!isAllowed)
                {
                    agentContext.AddRateLimitedRequest();
                    CompleteRequestWithResponse(
                        httpContext,
                        429,
                        $"You are rate limited by Aikido firewall. (Your IP: {HttpUtility.HtmlEncode(aikidoContext.RemoteAddress)})",
                        completeRequest,
                        effectiveConfig != null ? GetRetryAfterHeaderValue(effectiveConfig) : null);
                }
            }
            catch (Exception ex)
            {
                LogHelper.ErrorLog(Agent.Logger, $"Error blocking request: {ex.Message}");
            }
        }

        internal static void CompleteRequestWithResponse(HttpContext httpContext, int statusCode, string responseBody, Action completeRequest, string retryAfter = null)
        {
            httpContext.Response.TrySkipIisCustomErrors = true;
            httpContext.Response.StatusCode = statusCode;

            if (!string.IsNullOrEmpty(retryAfter))
            {
                httpContext.Response.AppendHeader("Retry-After", retryAfter);
            }

            if (!string.IsNullOrEmpty(responseBody))
            {
                httpContext.Response.Write(responseBody);
            }

            // CompleteRequest short-circuits pipeline nicer than Response.End (no ThreadAbortException)
            // Stored as Action for easy unit testing
            completeRequest?.Invoke();
        }

        internal static string GetRetryAfterHeaderValue(RateLimitingConfig config)
        {
            return Math.Ceiling(config.WindowSizeInMS / 1000.0).ToString();
        }
    }
}
