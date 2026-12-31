using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using Aikido.Zen.Core.Api;
using Aikido.Zen.Core.Helpers;
using Aikido.Zen.Core.Models.Ip;
using Aikido.Zen.Core.Models.Events;

namespace Aikido.Zen.Core.Models
{
    /// <summary>
    /// Manages configuration settings for the agent, including blocklists, firewall settings, and endpoint configurations.
    /// This class is thread-safe and handles concurrent access to its collections.
    /// </summary>
    public class AgentConfiguration
    {
        private readonly IdnMapping _idnMapping = new IdnMapping();
        private readonly ConcurrentDictionary<string, string> _blockedUsers = new ConcurrentDictionary<string, string>();
        private readonly ConcurrentDictionary<string, string> _usersExcludedFromRateLimiting = new ConcurrentDictionary<string, string>();
        private Regex _blockedUserAgents;
        private Regex _monitoredUserAgents;
        private BlockList _blockList = new BlockList();
        private List<EndpointConfig> _endpoints = new List<EndpointConfig>();
        private List<(string Key, Regex Pattern)> _userAgentDetails = new List<(string Key, Regex Pattern)>();
        private List<(string Key, IPRange List)> _monitoredIPAddresses = new List<(string Key, IPRange List)>();
        private volatile OutboundDomainRules _domains = new OutboundDomainRules();
        private readonly ConcurrentDictionary<string, string> _enabledFeatures = new ConcurrentDictionary<string, string>();
        private readonly object _endpointsLock = new object();
        private readonly object _monitoringLock = new object();
        private volatile RequestCountExclusions _requestCountExclusions;

        public long ConfigLastUpdated { get; set; } = 0;
        public int HeartbeatIntervalInMS { get; private set; } = 0;

        /// <summary>
        /// Clears all configuration data.
        /// </summary>
        public void Clear()
        {
            _blockedUsers.Clear();
            _usersExcludedFromRateLimiting.Clear();
            _endpoints.Clear();
            _blockedUserAgents = null;
            _monitoredUserAgents = null;
            _userAgentDetails = new List<(string Key, Regex Pattern)>();
            _monitoredIPAddresses = new List<(string Key, IPRange List)>();
            _domains = new OutboundDomainRules();
            _enabledFeatures.Clear();
            _requestCountExclusions = null;
            _blockList = new BlockList();
            HeartbeatIntervalInMS = 0;
        }

        /// <summary>
        /// Checks if a user is blocked.
        /// </summary>
        /// <param name="userId">The user ID to check.</param>
        /// <returns>True if the user is blocked, false otherwise.</returns>
        public bool IsUserBlocked(string userId)
        {
            return _blockedUsers.ContainsKey(userId);
        }

        /// <summary>
        /// Checks if a user is excluded from rate limiting.
        /// </summary>
        /// <param name="userId">The user ID to check.</param>
        /// <returns>True if the user bypasses rate limiting, false otherwise.</returns>
        public bool IsUserExcludedFromRateLimiting(string userId)
        {
            return _usersExcludedFromRateLimiting.ContainsKey(userId);
        }

        /// <summary>
        /// Checks whether a server-provided feature flag is enabled.
        /// </summary>
        /// <param name="feature">The name of the feature.</param>
        /// <returns>True if the feature is enabled, false otherwise.</returns>
        public bool IsFeatureEnabled(string feature)
        {
            return _enabledFeatures.ContainsKey(feature);
        }

        internal bool IsExcludedFromRequestCount(string route)
        {
            var exclusions = _requestCountExclusions;
            if (exclusions == null || string.IsNullOrEmpty(route)) return false;
            if (exclusions.Exact.Contains(route)) return true;

            foreach (var suffix in exclusions.Suffix)
            {
                if (route.EndsWith(suffix, StringComparison.Ordinal)) return true;
            }
            return false;
        }

        /// <summary>
        /// Checks if a user agent is blocked.
        /// </summary>
        /// <param name="userAgent">The user agent string to check.</param>
        /// <returns>True if the user agent is blocked, false otherwise.</returns>
        public bool IsUserAgentBlocked(string userAgent)
        {
            if (string.IsNullOrWhiteSpace(userAgent))
                return false;

            return _blockedUserAgents?.IsMatch(userAgent) ?? false;
        }

        /// <summary>
        /// Checks whether a user agent matches monitored user-agent patterns.
        /// </summary>
        /// <param name="userAgent">The user-agent string to check.</param>
        /// <returns>True if the user-agent is monitored, false otherwise.</returns>
        public bool IsMonitoredUserAgent(string userAgent)
        {
            if (string.IsNullOrWhiteSpace(userAgent))
                return false;

            return _monitoredUserAgents?.IsMatch(userAgent) ?? false;
        }

        /// <summary>
        /// Gets all user-agent detail keys matching a specific user-agent value.
        /// </summary>
        /// <param name="userAgent">The user-agent string to check.</param>
        /// <returns>A list of matching keys.</returns>
        public IEnumerable<string> GetMatchingUserAgentKeys(string userAgent)
        {
            if (string.IsNullOrWhiteSpace(userAgent))
            {
                return Enumerable.Empty<string>();
            }

            List<(string Key, Regex Pattern)> detailsSnapshot;
            lock (_monitoringLock)
            {
                detailsSnapshot = _userAgentDetails.ToList();
            }

            return detailsSnapshot.Where(detail => detail.Pattern.IsMatch(userAgent))
                                  .Select(detail => detail.Key)
                                  .ToList();
        }

        /// <summary>
        /// Gets all monitored IP list keys matching the provided IP.
        /// </summary>
        /// <param name="ip">The IP address to check.</param>
        /// <returns>A list of matching monitored IP keys.</returns>
        public IEnumerable<string> GetMatchingMonitoredIPListKeys(string ip)
        {
            if (!IPHelper.IsValidIp(ip))
            {
                return Enumerable.Empty<string>();
            }

            List<(string Key, IPRange List)> monitoredSnapshot;
            lock (_monitoringLock)
            {
                monitoredSnapshot = _monitoredIPAddresses.ToList();
            }

            return monitoredSnapshot.Where(list => list.List.HasItems && list.List.IsIpInRange(ip))
                                    .Select(list => list.Key)
                                    .ToList();
        }

        /// <summary>
        /// Gets all blocked IP list keys matching the provided IP.
        /// </summary>
        /// <param name="ip">The IP address to check.</param>
        /// <returns>A list of matching blocked IP keys.</returns>
        public IEnumerable<string> GetMatchingBlockedIPListKeys(string ip)
        {
            return BlockList.GetMatchingBlockedIPListKeys(ip);
        }

        /// <summary>
        /// Updates the list of blocked users.
        /// </summary>
        /// <param name="users">The list of user IDs to block.</param>
        public void UpdateBlockedUsers(IEnumerable<string> users)
        {
            _blockedUsers.Clear();
            if (users != null)
            {
                foreach (var user in users)
                {
                    _blockedUsers.TryAdd(user, user);
                }
            }
        }

        /// <summary>
        /// Updates the list of users that bypass rate limiting.
        /// </summary>
        /// <param name="users">The list of user IDs to exclude from rate limiting.</param>
        public void UpdateUsersExcludedFromRateLimiting(IEnumerable<string> users)
        {
            _usersExcludedFromRateLimiting.Clear();
            if (users != null)
            {
                foreach (var user in users)
                {
                    _usersExcludedFromRateLimiting.TryAdd(user, user);
                }
            }
        }

        /// <summary>
        /// Updates the server-provided feature flags.
        /// </summary>
        /// <param name="features">The list of enabled feature names.</param>
        public void UpdateEnabledFeatures(IEnumerable<string> features)
        {
            _enabledFeatures.Clear();
            if (features != null)
            {
                foreach (var feature in features)
                {
                    if (feature != null)
                    {
                        _enabledFeatures.TryAdd(feature, feature);
                    }
                }
            }
        }

        /// <summary>
        /// Updates the list of rate-limited routes.
        /// </summary>
        /// <param name="endpoints">The list of endpoint configurations.</param>
        public void UpdateRatelimitedRoutes(IEnumerable<EndpointConfig> endpoints)
        {
            var newEndpoints = endpoints?.ToList() ?? new List<EndpointConfig>();
            lock (_endpointsLock)
            {
                _endpoints = newEndpoints;
            }
        }

        /// <summary>
        /// Checks whether protections should be skipped for the current request endpoint.
        /// </summary>
        /// <param name="context">The current request context.</param>
        /// <returns>True when the matching endpoint disables protection; otherwise, false.</returns>
        public bool IsProtectionDisabledForEndpoint(Context context)
        {
            if (context == null)
            {
                return false;
            }

            return RouteHelper.MatchEndpoints(context, Endpoints)
                .Any(endpoint => endpoint.ForceProtectionOff);
        }

        /// <summary>
        /// Updates the configuration based on the API response.
        /// </summary>
        /// <param name="response">The API response containing configuration updates.</param>
        public void UpdateConfig(ReportingAPIResponse response)
        {
            if (response == null) return;
            ConfigLastUpdated = response.ConfigUpdatedAt;

            if (response.Block.HasValue)
            {
                Environment.SetEnvironmentVariable("AIKIDO_BLOCK", response.Block.Value ? "true" : "false");
            }

            if (response.Endpoints != null)
            {
                UpdateBlockedUsers(response.BlockedUserIds ?? Enumerable.Empty<string>());
                BlockList.UpdateAllowedIpsPerEndpoint(response.Endpoints);
                BlockList.UpdateBypassedIps(response.BypassedIPAddresses ?? Enumerable.Empty<string>());
                UpdateRatelimitedRoutes(response.Endpoints);
            }

            if (response.ExcludedUserIdsFromRateLimiting != null)
            {
                UpdateUsersExcludedFromRateLimiting(response.ExcludedUserIdsFromRateLimiting);
            }

            if (response.HeartbeatIntervalInMS > 0)
            {
                HeartbeatIntervalInMS = response.HeartbeatIntervalInMS;
                Heartbeat.UpdateDefaultInterval(response.HeartbeatIntervalInMS);
            }

            if (response.BlockNewOutgoingRequests.HasValue && response.Domains != null)
            {
                UpdateOutboundDomains(response.BlockNewOutgoingRequests.Value, response.Domains);
            }

            if (response.EnabledFeatures != null)
            {
                UpdateEnabledFeatures(response.EnabledFeatures);
            }

            var exclusions = response.RequestCountExclusions;
            if (exclusions != null)
            {
                _requestCountExclusions = new RequestCountExclusions
                {
                    Exact = new HashSet<string>(exclusions.Exact ?? Enumerable.Empty<string>(), StringComparer.Ordinal),
                    Suffix = exclusions.Suffix?.Where(suffix => !string.IsNullOrEmpty(suffix)).ToArray() ?? Array.Empty<string>()
                };
            }
        }

        private sealed class OutboundDomainRules
        {
            public bool BlockNew { get; set; }
            public Dictionary<string, bool> Exact { get; } = new Dictionary<string, bool>();
            public Dictionary<string, bool> Wildcards { get; } = new Dictionary<string, bool>();
        }

        public void UpdateOutboundDomains(bool blockNewOutgoingRequests, IEnumerable<OutboundDomainConfig> domains)
        {
            var rules = new OutboundDomainRules { BlockNew = blockNewOutgoingRequests };

            foreach (var domain in domains ?? Enumerable.Empty<OutboundDomainConfig>())
            {
                if (domain == null || string.IsNullOrWhiteSpace(domain.Hostname) || string.IsNullOrWhiteSpace(domain.Mode))
                {
                    continue;
                }

                var hostname = domain.Hostname.Trim();
                var wildcard = hostname.StartsWith("*.", StringComparison.Ordinal);
                hostname = NormalizeOutboundHostname(wildcard ? hostname.Substring(2) : hostname);
                var mode = domain.Mode.Trim().ToLowerInvariant();
                if (string.IsNullOrEmpty(hostname) || hostname.Contains("*") || (mode != "allow" && mode != "block"))
                {
                    continue;
                }

                if (wildcard && (hostname.IndexOf('.') < 1 || Uri.CheckHostName(hostname) == UriHostNameType.Unknown))
                {
                    continue;
                }

                var entries = wildcard ? rules.Wildcards : rules.Exact;
                entries[hostname] = mode == "block";
            }

            _domains = rules;
        }

        public bool ShouldBlockOutgoingRequest(string hostname)
        {
            if (string.IsNullOrWhiteSpace(hostname))
            {
                return false;
            }

            var rules = _domains;
            if (rules.Exact.Count == 0 && rules.Wildcards.Count == 0)
            {
                return rules.BlockNew;
            }

            hostname = NormalizeOutboundHostname(hostname.Trim());
            if (rules.Exact.TryGetValue(hostname, out var block))
            {
                return block;
            }

            const int MaxDnsNameLength = 253;
            if (rules.Wildcards.Count == 0 || hostname.Length > MaxDnsNameLength || hostname.Contains(".."))
            {
                return rules.BlockNew;
            }

            for (var dot = hostname.IndexOf('.'); dot > 0; dot = hostname.IndexOf('.', dot + 1))
            {
                if (rules.Wildcards.TryGetValue(hostname.Substring(dot + 1), out block))
                {
                    return block;
                }
            }

            return rules.BlockNew;
        }

        private string NormalizeOutboundHostname(string hostname)
        {
            if (string.IsNullOrWhiteSpace(hostname))
            {
                return null;
            }

            var normalized = hostname.ToLowerInvariant();
            try
            {
                normalized = _idnMapping.GetAscii(normalized).ToLowerInvariant();
            }
            catch (ArgumentException)
            {
                // Keep the normalized value as-is for non-IDN-compatible hostnames.
            }

            return normalized.EndsWith(".", StringComparison.Ordinal)
                ? normalized.Substring(0, normalized.Length - 1)
                : normalized;
        }

        /// <summary>
        /// Updates firewall lists based on the API response.
        /// </summary>
        /// <param name="response">The API response containing firewall list updates.</param>
        public void UpdateFirewallLists(FirewallListsAPIResponse response)
        {
            if (response == null)
            {
                ClearFirewallLists();
                return;
            }
            UpdateBlockedIps(response.BlockedIPAddresses);
            UpdateAllowedIps(response.AllowedIPAddresses);
            UpdateBlockedUserAgents(response.BlockedUserAgents);
            UpdateMonitoredUserAgents(response.MonitoredUserAgents);
            UpdateMonitoredIPAddresses(response.MonitoredIPAddresses);
            UpdateUserAgentDetails(response.UserAgentDetails);
        }

        private void ClearFirewallLists()
        {
            UpdateBlockedIps(new List<FirewallListsAPIResponse.IPList>());
            UpdateAllowedIps(new List<FirewallListsAPIResponse.IPList>());
            UpdateBlockedUserAgents(null);
            UpdateMonitoredUserAgents(null);
            UpdateMonitoredIPAddresses(new List<FirewallListsAPIResponse.IPList>());
            UpdateUserAgentDetails(new List<FirewallListsAPIResponse.UserAgentDetail>());
        }

        /// <summary>
        /// Updates the blocked user agents regex pattern from a regex string.
        /// </summary>
        /// <param name="blockedUserAgents">The regex pattern string for blocked user agents.</param>
        public void UpdateBlockedUserAgents(string blockedUserAgents)
        {
            if (string.IsNullOrWhiteSpace(blockedUserAgents))
            {
                _blockedUserAgents = null;
                return;
            }

            try
            {
                _blockedUserAgents = new Regex(blockedUserAgents, RegexOptions.Compiled | RegexOptions.IgnoreCase);
            }
            catch (ArgumentException)
            {
                // Ignore invalid regex patterns from API input and treat as no pattern configured.
                _blockedUserAgents = null;
            }
        }

        /// <summary>
        /// Updates the monitored user agents regex pattern from a regex string.
        /// </summary>
        /// <param name="monitoredUserAgents">The regex pattern string for monitored user agents.</param>
        public void UpdateMonitoredUserAgents(string monitoredUserAgents)
        {
            if (string.IsNullOrWhiteSpace(monitoredUserAgents))
            {
                _monitoredUserAgents = null;
                return;
            }

            try
            {
                _monitoredUserAgents = new Regex(monitoredUserAgents, RegexOptions.Compiled | RegexOptions.IgnoreCase);
            }
            catch (ArgumentException)
            {
                // Ignore invalid regex patterns from API input and treat as no pattern configured.
                _monitoredUserAgents = null;
            }
        }

        /// <summary>
        /// Updates keyed user-agent patterns used for stats attribution.
        /// Invalid regex patterns are ignored.
        /// </summary>
        /// <param name="userAgentDetails">The keyed user-agent pattern list.</param>
        public void UpdateUserAgentDetails(IEnumerable<FirewallListsAPIResponse.UserAgentDetail> userAgentDetails)
        {
            var details = new List<(string Key, Regex Pattern)>();

            if (userAgentDetails != null)
            {
                foreach (var detail in userAgentDetails)
                {
                    if (detail == null || string.IsNullOrWhiteSpace(detail.Key) || string.IsNullOrWhiteSpace(detail.Pattern))
                    {
                        continue;
                    }

                    try
                    {
                        details.Add((detail.Key, new Regex(detail.Pattern, RegexOptions.Compiled | RegexOptions.IgnoreCase)));
                    }
                    catch (ArgumentException)
                    {
                        // Invalid regex from API should not crash config updates.
                    }
                }
            }

            lock (_monitoringLock)
            {
                _userAgentDetails = details;
            }
        }

        /// <summary>
        /// Updates monitored IP lists used for keyed monitoring stats.
        /// </summary>
        /// <param name="monitoredIPAddresses">The monitored IP lists from the API.</param>
        public void UpdateMonitoredIPAddresses(IEnumerable<FirewallListsAPIResponse.IPList> monitoredIPAddresses)
        {
            var monitored = new List<(string Key, IPRange List)>();

            if (monitoredIPAddresses != null)
            {
                foreach (var list in monitoredIPAddresses)
                {
                    if (list == null || string.IsNullOrWhiteSpace(list.Key))
                    {
                        continue;
                    }

                    var range = new IPRange();
                    var ips = list.Ips ?? Enumerable.Empty<string>();
                    foreach (var ip in ips)
                    {
                        foreach (var cidr in IPHelper.ToCidrString(ip))
                        {
                            range.InsertRange(cidr);
                        }
                    }

                    monitored.Add((list.Key, range));
                }
            }

            lock (_monitoringLock)
            {
                _monitoredIPAddresses = monitored;
            }
        }

        private void UpdateBlockedIps(IEnumerable<FirewallListsAPIResponse.IPList> blockedIPAddresses)
        {
            BlockList.UpdateBlockedIps((blockedIPAddresses ?? Enumerable.Empty<FirewallListsAPIResponse.IPList>())
                .Where(list => list != null)
                .Select(list => (list.Key, list.Ips ?? Enumerable.Empty<string>())));
        }

        private void UpdateAllowedIps(IEnumerable<FirewallListsAPIResponse.IPList> allowedIPAddresses)
        {
            BlockList.UpdateAllowedIps((allowedIPAddresses ?? Enumerable.Empty<FirewallListsAPIResponse.IPList>())
                .Where(list => list != null)
                .SelectMany(list => list.Ips ?? Enumerable.Empty<string>()));
        }

        // Properties
        public IEnumerable<EndpointConfig> Endpoints
        {
            get
            {
                lock (_endpointsLock)
                {
                    return _endpoints?.ToList() ?? new List<EndpointConfig>();
                }
            }
        }
        internal BlockList BlockList => _blockList;
        public Regex BlockedUserAgents => _blockedUserAgents;
    }
}
