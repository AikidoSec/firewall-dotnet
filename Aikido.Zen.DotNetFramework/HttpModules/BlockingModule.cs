using System;
using System.Threading.Tasks;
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
            var helper = new EventHandlerTaskAsyncHelper(Context_PostAuthenticateRequestAsync);
            context.AddOnPostAuthenticateRequestAsync(helper.BeginEventHandler, helper.EndEventHandler);
        }

        private Task Context_PostAuthenticateRequestAsync(object sender, EventArgs e)
        {
            var application = (HttpApplication)sender;
            return HandleBlockingAsync(application.Context, application.CompleteRequest);
        }

        internal static async Task HandleBlockingAsync(HttpContext httpContext, Action completeRequest)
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

                // block the request if the user is blocked
                if (agentContext.IsBlocked(aikidoContext, out var reason))
                {
                    agentContext.AddAbortedRequest();
                    LogHelper.DebugLog(Agent.Logger, $"Request blocked: {HttpUtility.HtmlEncode(reason)}");
                    CompleteRequestWithResponse(
                        httpContext,
                        403,
                        $"Your request is blocked: {HttpUtility.HtmlEncode(reason)}",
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
                    return;
                }

                await TryServeSidequestAsync(httpContext, aikidoContext, agent, completeRequest);
            }
            catch (Exception ex) when (aikidoContext?.ServedSidequest != true)
            {
                LogHelper.ErrorLog(Agent.Logger, $"Error blocking request: {ex.Message}");
            }
        }

        private static async Task TryServeSidequestAsync(HttpContext http, Context context, Agent agent, Action completeRequest)
        {
            var settings = agent.GetSidequestSettingsForRequest(context);
            var response = http.Response;
            if (settings == null || response.HeadersWritten) return;

            var request = http.Request;
            var rawTarget = request.ServerVariables["UNENCODED_URL"] ?? request.RawUrl;
            var decoy = await agent.Sidequest.GetDecoyAsync(context, settings, rawTarget, request.Headers["Content-Type"], request.TimedOutToken);
            if (decoy == null || response.HeadersWritten) return;

            context.ServedSidequest = true;
            completeRequest();
            response.Clear();
            response.ClearHeaders();
            response.TrySkipIisCustomErrors = true;
            response.SuppressFormsAuthenticationRedirect = true;
            response.StatusCode = decoy.Status;
            foreach (var header in decoy.HeadersToForward)
            {
                response.AppendHeader(header.Key, header.Value);
            }
            response.AppendHeader("Cache-Control", "no-store");
            if (decoy.Body.Length > 0)
            {
                response.BinaryWrite(decoy.Body);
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
