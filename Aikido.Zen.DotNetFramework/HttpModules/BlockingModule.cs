using System;
using System.Globalization;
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
                var agentContext = Agent.Instance.Context;

                Agent.Instance.SetBlockingMiddlewareInstalled(true);

                // If the context is missing or bypassed, skip blocking checks
                if (Context.IsNullOrBypassed(aikidoContext))
                {
                    return;
                }

                // block the request if the user is blocked
                if (Agent.Instance.Context.IsBlocked(aikidoContext, out var reason))
                {
                    Agent.Instance.Context.AddAbortedRequest();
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
                    Agent.Instance.Context.AddRateLimitedRequest();
                    CompleteRequestWithResponse(
                        httpContext,
                        429,
                        $"You are rate limited by Aikido firewall. (Your IP: {HttpUtility.HtmlEncode(aikidoContext.RemoteAddress)})",
                        completeRequest,
                        effectiveConfig != null ? GetRetryAfterHeaderValue(effectiveConfig) : null);
                    return;
                }

                var sidequest = Agent.Instance.Sidequest;
                var settings = sidequest.GetSettingsForIp(aikidoContext.RemoteAddress);
                var response = httpContext.Response;
                if (settings == null || response.HeadersWritten || agentContext.Config.IsProtectionDisabledForEndpoint(aikidoContext)) return;

                var request = httpContext.Request;
                var decoy = await sidequest.GetDecoyAsync(aikidoContext, settings, request.ServerVariables["UNENCODED_URL"] ?? request.RawUrl,
                    request.Headers["Content-Type"], request.TimedOutToken);
                if (decoy == null || response.HeadersWritten) return;

                aikidoContext.ServedSidequest = true;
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
                if (decoy.Status != 204 && decoy.Status != 304)
                {
                    response.AppendHeader("Content-Length", decoy.Body.Length.ToString(CultureInfo.InvariantCulture));
                }
                if (decoy.Body.Length > 0 && !string.Equals(request.HttpMethod, "HEAD", StringComparison.OrdinalIgnoreCase))
                {
                    response.BinaryWrite(decoy.Body);
                }
            }
            catch (Exception ex) when (aikidoContext?.ServedSidequest != true)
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
