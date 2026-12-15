using System.Diagnostics;
using Aikido.Zen.Core.Models;
using System.Runtime.CompilerServices;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using System.Linq;

[assembly: InternalsVisibleTo("Aikido.Zen.Test")]
[assembly: InternalsVisibleTo("Aikido.Zen.Benchmarks")]
[assembly: InternalsVisibleTo("Aikido.Zen.Tests.DotNetCore")]
[assembly: InternalsVisibleTo("Aikido.Zen.Tests.DotNetFramework")]
namespace Aikido.Zen.Core.Helpers
{
    /// <summary>
    /// Helper class for implementing rate limiting functionality
    /// </summary>
    internal static class RateLimitingHelper
    {
        private static LRUCache<string, List<long>> RateLimitedItems = new LRUCache<string, List<long>>(10000, 120 * 60 * 1000); // 10000 items, 120 minutes TTL
        private static readonly object _lock = new object();

        /// <summary>
        /// Determines if a request should be allowed based on sliding window rate limiting rules
        /// </summary>
        /// <param name="key">Unique identifier for the rate limit (typically combines route and user/IP)</param>
        /// <param name="windowSizeInMS">Time window in milliseconds for rate limiting</param>
        /// <param name="maxRequests">Maximum number of requests allowed within the time window</param>
        /// <returns>True if request is allowed, false if it should be rate limited</returns>
        internal static bool IsAllowed(string key, int windowSizeInMS, int maxRequests)
        {
            if (maxRequests <= 0) return false;
            if (windowSizeInMS <= 0) return true;

            var currentTime = GetCurrentTimestamp();

            // since http requests are handled in parallel, we need to lock the cache to prevent race conditions
            lock (_lock)
            {
                // Get or create the list of timestamps for this key
                if (!RateLimitedItems.TryGetValue(key, out var timestamps))
                {
                    timestamps = new List<long> { currentTime };
                    RateLimitedItems.Set(key, timestamps);
                    return true;
                }

                // Remove timestamps that are outside the window
                timestamps.RemoveAll(timestamp => currentTime - timestamp > windowSizeInMS);

                // Add current timestamp
                timestamps.Add(currentTime);

                // Update the cache with filtered timestamps
                RateLimitedItems.Set(key, timestamps);

                // Check if the number of requests is within limits
                return timestamps.Count <= maxRequests;
            }
        }

        /// <summary>
        /// Determines if a request should be allowed based on all applicable rate limiting rules
        /// </summary>
        /// <param name="context">The context of the request</param>
        /// <param name="endpoints">The filtered list of endpoints</param>
        /// <param name="configuration">The current agent configuration.</param>
        /// <returns>A tuple containing: (isAllowed, effectiveConfig) where effectiveConfig is the config that caused rate limiting (if any)</returns>
        internal static (bool isAllowed, RateLimitingConfig effectiveConfig) IsRequestAllowed(
            Context context,
            IEnumerable<EndpointConfig> endpoints,
            AgentConfiguration configuration)
        {
            if (string.IsNullOrEmpty(context?.Method) || string.IsNullOrEmpty(context?.Route))
            {
                return (true, null);
            }

            if (context.User != null && configuration?.IsUserExcludedFromRateLimiting(context.User.Id) == true)
            {
                return (true, null);
            }

            if (string.IsNullOrEmpty(context.RemoteAddress) &&
                string.IsNullOrEmpty(context.User?.Id) &&
                string.IsNullOrEmpty(context.RateLimitGroup))
            {
                return (true, null);
            }

            if (endpoints == null || !endpoints.Any())
            {
                return (true, null);
            }

            // Find endpoints that have rate limiting enabled
            var rateLimitedEndpoints = endpoints
                .Where(e => e.RateLimiting != null && e.RateLimiting.Enabled)
                .ToList();

            if (!rateLimitedEndpoints.Any())
            {
                return (true, null);
            }

            if (RouteHelper.HasExactMatch(context, rateLimitedEndpoints, out var exactMatch))
            {
                return (IsAllowed(exactMatch, GetRateLimitKeySuffix(context)), exactMatch.RateLimiting);
            }

            var wildcardMatches = RouteHelper.MatchEndpoints(context, rateLimitedEndpoints, includeExactMatch: false);
            if (wildcardMatches.Count == 0)
            {
                return (true, null);
            }

            var rateLimitKeySuffix = GetRateLimitKeySuffix(context);
            foreach (var endpoint in wildcardMatches)
            {
                if (!IsAllowed(endpoint, rateLimitKeySuffix))
                {
                    return (false, endpoint.RateLimiting);
                }
            }

            return (true, null);
        }

        private static bool IsAllowed(EndpointConfig endpoint, string keySuffix)
        {
            var key = $"{endpoint.Method}|{endpoint.Route}:{keySuffix}";
            var config = endpoint.RateLimiting;
            return IsAllowed(key, config.WindowSizeInMS, config.MaxRequests);
        }

        private static string GetRateLimitKeySuffix(Context context)
        {
            var group = context.RateLimitGroup;
            var user = context.User?.Id;
            var ip = context.RemoteAddress;

            if (!string.IsNullOrEmpty(group))
            {
                return $"group:{group}";
            }

            if (!string.IsNullOrEmpty(user))
            {
                return $"user:{user}";
            }

            if (!string.IsNullOrEmpty(ip))
            {
                return $"ip:{ip}";
            }

            return null;
        }

        private static long GetCurrentTimestamp()
        {
            return (long)(Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency * 1000);
        }

        internal static void ResetCache(int size, int ttlInMs)
        {
            RateLimitedItems = new LRUCache<string, List<long>>(size, ttlInMs);
        }
    }
}
