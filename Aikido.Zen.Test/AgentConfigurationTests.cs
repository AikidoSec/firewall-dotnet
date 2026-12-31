
using Aikido.Zen.Core;
using Aikido.Zen.Core.Api;
using Aikido.Zen.Core.Models;
using Aikido.Zen.Core.Models.Events;
using System.Text.Json;

namespace Aikido.Zen.Test
{
    [TestFixture]
    public class AgentConfigurationTests
    {
        private AgentConfiguration _config;

        [SetUp]
        public void Setup()
        {
            _config = new AgentConfiguration();
        }

        [Test]
        public void Clear_ClearsAllCollections()
        {
            // Arrange
            _config.UpdateBlockedUserAgents("bot");
            _config.UpdateConfig(new ReportingAPIResponse
            {
                Block = true,
                BlockedUserIds = new List<string> { "123" },
                ExcludedUserIdsFromRateLimiting = new List<string> { "excluded-user" },
                Endpoints = [ new EndpointConfig {
                    AllowedIPAddresses = ["234.234.234.234"],
                    Route = "/test",
                }],
                BypassedIPAddresses = ["123.123.123.123"],
                EnabledFeatures = new List<string> { "realtime_updates" },
                RequestCountExclusions = new RequestCountExclusions { Exact = ["/test"] },
                ConfigUpdatedAt = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
            });
            var context = new Context
            {
                Method = "GET",
                Route = "/test",
                Url = "http://example.com/test",
                RemoteAddress = "234.234.234.234"
            };

            // Act
            _config.Clear();

            // Assert
            Assert.That(_config.IsUserBlocked("123"), Is.False);
            Assert.That(_config.IsUserExcludedFromRateLimiting("excluded-user"), Is.False);
            Assert.That(_config.BlockedUserAgents, Is.Null);
            Assert.That(_config.Endpoints, Is.Empty);
            Assert.That(_config.BlockList.IsIPBypassed("123.123.123.123"), Is.False);
            Assert.That(_config.BlockList.IsEmpty(), Is.True);
            Assert.That(_config.IsFeatureEnabled("realtime_updates"), Is.False);
            Assert.That(_config.IsExcludedFromRequestCount("/test"), Is.False);
        }

        [Test]
        public void IsUserBlocked_WithBlockedUser_ReturnsTrue()
        {
            // Arrange
            var userId = "123";
            _config.UpdateBlockedUsers(new List<string> { userId });

            // Act & Assert
            Assert.That(_config.IsUserBlocked(userId), Is.True);
        }

        [Test]
        public void IsUserBlocked_WithNonBlockedUser_ReturnsFalse()
        {
            // Arrange
            var userId = "123";
            _config.UpdateBlockedUsers(new List<string> { "456" });

            // Act & Assert
            Assert.That(_config.IsUserBlocked(userId), Is.False);
        }

        [Test]
        public void IsFeatureEnabled_WithNoFeaturesSet_ReturnsFalse()
        {
            // Act & Assert
            Assert.That(_config.IsFeatureEnabled("realtime_updates"), Is.False);
        }

        [Test]
        public void UpdateEnabledFeatures_WithFeature_EnablesOnlyThatFeature()
        {
            // Act
            _config.UpdateEnabledFeatures(new List<string> { "realtime_updates" });

            // Assert
            Assert.That(_config.IsFeatureEnabled("realtime_updates"), Is.True);
            Assert.That(_config.IsFeatureEnabled("some_other_feature"), Is.False);
        }

        [Test]
        public void UpdateEnabledFeatures_ReplacesPreviouslyEnabledFeatures()
        {
            // Arrange
            _config.UpdateEnabledFeatures(new List<string> { "realtime_updates" });

            // Act
            _config.UpdateEnabledFeatures(new List<string>());

            // Assert
            Assert.That(_config.IsFeatureEnabled("realtime_updates"), Is.False);
        }

        [Test]
        public void UpdateEnabledFeatures_WithNullEntry_IgnoresInvalidFeature()
        {
            // Act
            Assert.DoesNotThrow(() => _config.UpdateEnabledFeatures(new[]
            {
                null!,
                "realtime_updates"
            }));

            // Assert
            Assert.That(_config.IsFeatureEnabled("realtime_updates"), Is.True);
        }

        [Test]
        public void UpdateConfig_WithEnabledFeatures_UpdatesFeatureFlags()
        {
            // Arrange
            var response = new ReportingAPIResponse
            {
                EnabledFeatures = new List<string> { "realtime_updates" },
                ConfigUpdatedAt = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()
            };

            // Act
            _config.UpdateConfig(response);

            // Assert
            Assert.That(_config.IsFeatureEnabled("realtime_updates"), Is.True);
        }

        [Test]
        public void UpdateConfig_WithOmittedEnabledFeatures_PreservesExistingValues()
        {
            // Arrange
            _config.UpdateEnabledFeatures(new List<string> { "realtime_updates" });

            // Act
            _config.UpdateConfig(new ReportingAPIResponse { Success = true });

            // Assert
            Assert.That(_config.IsFeatureEnabled("realtime_updates"), Is.True);
        }

        [TestCase("/status", true)]
        [TestCase("/status/details", false)]
        [TestCase("/STATUS", false)]
        [TestCase("/healthz", true)]
        [TestCase("/api/healthz", true)]
        [TestCase("/api/HEALTHZ", false)]
        [TestCase("/api/healthz/live", false)]
        [TestCase("/", false)]
        [TestCase("", false)]
        [TestCase(null, false)]
        public void RequestCountExclusions_MatchExactRoutesAndSuffixes(string? route, bool expected)
        {
            var response = JsonSerializer.Deserialize<ReportingAPIResponse>(
                """{"requestCountExclusions":{"exact":["/status"],"suffix":["/healthz","",null]}}""", ZenApi.JsonSerializerOptions);
            _config.UpdateConfig(response);

            Assert.That(_config.IsExcludedFromRequestCount(route), Is.EqualTo(expected));
        }

        [TestCase("{}", true, true)]
        [TestCase("""{"requestCountExclusions":null}""", true, true)]
        [TestCase("""{"requestCountExclusions":{"exact":["/status"]}}""", true, false)]
        [TestCase("""{"requestCountExclusions":{"exact":null,"suffix":["/healthz"]}}""", false, true)]
        [TestCase("""{"requestCountExclusions":{"exact":[],"suffix":[]}}""", false, false)]
        [TestCase("""{"requestCountExclusions":{}}""", false, false)]
        public void UpdateConfig_AppliesRequestCountExclusionUpdates(string update, bool exact, bool suffix)
        {
            var initial = JsonSerializer.Deserialize<ReportingAPIResponse>(
                """{"requestCountExclusions":{"exact":["/status"],"suffix":["/healthz"]}}""", ZenApi.JsonSerializerOptions);
            _config.UpdateConfig(initial);
            _config.UpdateConfig(JsonSerializer.Deserialize<ReportingAPIResponse>(update, ZenApi.JsonSerializerOptions));

            Assert.That(_config.IsExcludedFromRequestCount("/status"), Is.EqualTo(exact));
            Assert.That(_config.IsExcludedFromRequestCount("/api/healthz"), Is.EqualTo(suffix));
        }

        [Test]
        public void IsUserAgentBlocked_WithBlockedUserAgent_ReturnsTrue()
        {
            // Arrange
            _config.UpdateBlockedUserAgents("bot");

            // Act & Assert
            Assert.That(_config.IsUserAgentBlocked("Mozilla/5.0 (compatible; Bot/1.0)"), Is.True);
        }

        [Test]
        public void IsUserAgentBlocked_WithNonBlockedUserAgent_ReturnsFalse()
        {
            // Arrange
            _config.UpdateBlockedUserAgents("bot");

            // Act & Assert
            Assert.That(_config.IsUserAgentBlocked("Mozilla/5.0 (Windows NT 10.0; Win64; x64)"), Is.False);
        }

        [Test]
        public void UpdateConfig_WithValidResponse_UpdatesConfiguration()
        {
            // Arrange
            var response = new ReportingAPIResponse
            {
                Block = true,
                BlockedUserIds = new List<string> { "123" },
                ExcludedUserIdsFromRateLimiting = new List<string> { "excluded-user" },
                Endpoints = new List<EndpointConfig>(),
                BypassedIPAddresses = new List<string>(),
                ConfigUpdatedAt = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()
            };

            // Act
            _config.UpdateConfig(response);

            // Assert
            Assert.That(_config.ConfigLastUpdated, Is.EqualTo(response.ConfigUpdatedAt));
            Assert.That(_config.IsUserBlocked("123"), Is.True);
            Assert.That(_config.IsUserExcludedFromRateLimiting("excluded-user"), Is.True);
        }

        [Test]
        public void UpdateConfig_WithOmittedFields_PreservesExistingValues()
        {
            // Arrange
            _config.UpdateBlockedUsers(new[] { "existing-user" });

            // Act
            _config.UpdateConfig(new ReportingAPIResponse { Success = true });

            // Assert
            Assert.Multiple(() =>
            {
                Assert.That(_config.IsUserBlocked("existing-user"), Is.True);
                Assert.That(_config.ConfigLastUpdated, Is.Zero);
            });
        }

        [Test]
        public void UpdateConfig_WithOmittedEndpoints_UpdatesConfigLastUpdated()
        {
            // Arrange
            _config.UpdateConfig(new ReportingAPIResponse
            {
                BlockedUserIds = new[] { "existing-user" },
                Endpoints = new[]
                {
                    new EndpointConfig
                    {
                        Method = "GET",
                        Route = "/existing"
                    }
                },
                ConfigUpdatedAt = 100
            });

            // Act
            _config.UpdateConfig(new ReportingAPIResponse
            {
                Success = true,
                ConfigUpdatedAt = 200
            });

            // Assert
            Assert.Multiple(() =>
            {
                Assert.That(_config.ConfigLastUpdated, Is.EqualTo(200));
                Assert.That(_config.IsUserBlocked("existing-user"), Is.True);
                Assert.That(_config.Endpoints.Single().Route, Is.EqualTo("/existing"));
            });
        }

        [Test]
        public void UpdateConfig_WithOmittedEndpointLists_UsesEmptyLists()
        {
            // Arrange
            _config.UpdateBlockedUsers(new[] { "existing-user" });
            _config.BlockList.UpdateBypassedIps(new[] { "203.0.113.10" });

            // Act
            _config.UpdateConfig(new ReportingAPIResponse
            {
                Endpoints = new[]
                {
                    new EndpointConfig
                    {
                        Method = "GET",
                        Route = "/without-lists"
                    }
                },
                ConfigUpdatedAt = 300
            });

            // Assert
            Assert.Multiple(() =>
            {
                Assert.That(_config.IsUserBlocked("existing-user"), Is.False);
                Assert.That(_config.BlockList.IsIPBypassed("203.0.113.10"), Is.False);
                Assert.That(_config.Endpoints.Single().Route, Is.EqualTo("/without-lists"));
            });
        }

        [Test]
        public void UpdateConfig_WithHeartbeatInterval_UpdatesHeartbeatInterval()
        {
            // Arrange
            const int heartbeatIntervalInMs = 10 * 60 * 1000;

            // Act
            _config.UpdateConfig(new ReportingAPIResponse
            {
                HeartbeatIntervalInMS = heartbeatIntervalInMs
            });

            // Assert
            Assert.Multiple(() =>
            {
                Assert.That(_config.HeartbeatIntervalInMS, Is.EqualTo(heartbeatIntervalInMs));
                Assert.That(Heartbeat.DefaultInterval, Is.EqualTo(TimeSpan.FromMilliseconds(heartbeatIntervalInMs)));
            });
        }

        [Test]
        public void ShouldBlockOutgoingRequest_WithExplicitRules_MatchesNodeSemantics()
        {
            // Arrange
            _config.UpdateOutboundDomains(false, new[]
            {
                new OutboundDomainConfig { Hostname = "blocked.example", Mode = "block" },
                new OutboundDomainConfig { Hostname = "allowed.example", Mode = "allow" },
            });

            // Assert
            Assert.That(_config.ShouldBlockOutgoingRequest("blocked.example"), Is.True);
            Assert.That(_config.ShouldBlockOutgoingRequest("allowed.example"), Is.False);
            Assert.That(_config.ShouldBlockOutgoingRequest("unknown.example"), Is.False);
        }

        [Test]
        public void ShouldBlockOutgoingRequest_WhenBlockingUnknownDomains_OnlyAllowsConfiguredAllowEntries()
        {
            // Arrange
            _config.UpdateOutboundDomains(true, new[]
            {
                new OutboundDomainConfig { Hostname = "allowed.example", Mode = "allow" },
                new OutboundDomainConfig { Hostname = "blocked.example", Mode = "block" },
            });

            // Assert
            Assert.That(_config.ShouldBlockOutgoingRequest("allowed.example"), Is.False);
            Assert.That(_config.ShouldBlockOutgoingRequest("blocked.example"), Is.True);
            Assert.That(_config.ShouldBlockOutgoingRequest("unknown.example"), Is.True);
        }

        [TestCase("api.example.com", false)]
        [TestCase("a.b.example.com", false)]
        [TestCase("example.com", true)]
        [TestCase("otherexample.com", true)]
        [TestCase("api.example.com.other.org", true)]
        [TestCase("blocked.example.com", true)]
        [TestCase("internal.example.com", false)]
        [TestCase("jobs.internal.example.com", true)]
        [TestCase("api.internal.example.com", false)]
        [TestCase("API.INTERNAL.EXAMPLE.COM.", false)]
        [TestCase("api.xn--mnchen-3ya.de", false)]
        [TestCase("site.co.uk", false)]
        [TestCase("127.0.0.1", false)]
        [TestCase("api..example.com", true)]
        [TestCase(".example.com", true)]
        public void ShouldBlockOutgoingRequest_PrefersExactThenMostSpecificWildcard(string hostname, bool blocked)
        {
            _config.UpdateOutboundDomains(true, new[]
            {
                new OutboundDomainConfig { Hostname = "api.internal.example.com", Mode = "allow" },
                new OutboundDomainConfig { Hostname = "*.internal.example.com", Mode = "block" },
                new OutboundDomainConfig { Hostname = "*.example.com", Mode = "allow" },
                new OutboundDomainConfig { Hostname = "blocked.example.com", Mode = "block" },
                new OutboundDomainConfig { Hostname = "*.münchen.de", Mode = "allow" },
                new OutboundDomainConfig { Hostname = "*.co.uk", Mode = "allow" },
                new OutboundDomainConfig { Hostname = "*.0.1", Mode = "allow" },
            });

            Assert.That(_config.ShouldBlockOutgoingRequest(hostname), Is.EqualTo(blocked));
        }

        [Test]
        public void UpdateOutboundDomains_ReplacesWildcardRules()
        {
            _config.UpdateOutboundDomains(false, new[]
            {
                new OutboundDomainConfig { Hostname = "*.example.com", Mode = "block" }
            });
            Assert.That(_config.ShouldBlockOutgoingRequest("api.example.com"), Is.True);

            _config.UpdateOutboundDomains(false, Array.Empty<OutboundDomainConfig>());
            Assert.That(_config.ShouldBlockOutgoingRequest("api.example.com"), Is.False);
        }

        [Test]
        public void UpdateOutboundDomains_IgnoresInvalidEntries()
        {
            // Arrange
            _config.UpdateOutboundDomains(false, new[]
            {
                new OutboundDomainConfig { Hostname = "valid.example", Mode = "block" },
                new OutboundDomainConfig { Hostname = "", Mode = "block" },
                new OutboundDomainConfig { Hostname = "other.example", Mode = "invalid" },
                new OutboundDomainConfig { Hostname = "*.com", Mode = "block" },
                new OutboundDomainConfig { Hostname = "*.com.", Mode = "block" },
                new OutboundDomainConfig { Hostname = "*. example.com", Mode = "block" },
                new OutboundDomainConfig { Hostname = ".example.com", Mode = "block" },
                new OutboundDomainConfig { Hostname = "*.other.com", Mode = "block" },
                new OutboundDomainConfig { Hostname = "api*.example.com", Mode = "block" },
                new OutboundDomainConfig { Hostname = "*.*.example.com", Mode = "block" },
                null,
            });

            // Assert
            Assert.That(_config.ShouldBlockOutgoingRequest("valid.example"), Is.True);
            Assert.That(_config.ShouldBlockOutgoingRequest("api.other.com"), Is.True);
            Assert.That(_config.ShouldBlockOutgoingRequest("other.example"), Is.False);
            Assert.That(_config.ShouldBlockOutgoingRequest("example.com"), Is.False);
            Assert.That(_config.ShouldBlockOutgoingRequest("api1.example.com"), Is.False);
            Assert.That(_config.ShouldBlockOutgoingRequest("a.b.example.com"), Is.False);
        }

        [Test]
        public void ShouldBlockOutgoingRequest_WithUnicodeAndPunycodeHostnames_TreatsAsSameDomain()
        {
            // Arrange
            _config.UpdateOutboundDomains(true, new[]
            {
                new OutboundDomainConfig { Hostname = "xn--mnchen-allowed-gsb.example.com", Mode = "allow" },
                new OutboundDomainConfig { Hostname = "münchen-blocked.example.com", Mode = "block" },
            });

            // Assert
            Assert.That(_config.ShouldBlockOutgoingRequest("xn--mnchen-allowed-gsb.example.com"), Is.False);
            Assert.That(_config.ShouldBlockOutgoingRequest("münchen-allowed.example.com"), Is.False);
            Assert.That(_config.ShouldBlockOutgoingRequest("xn--mnchen-blocked-gsb.example.com"), Is.True);
            Assert.That(_config.ShouldBlockOutgoingRequest("münchen-blocked.example.com"), Is.True);
        }

        [Test]
        public void UpdateConfig_WhenOutboundFieldsMissing_PreservesExistingOutboundConfig()
        {
            // Arrange
            _config.UpdateOutboundDomains(true, new[]
            {
                new OutboundDomainConfig { Hostname = "allowed.example", Mode = "allow" },
            });

            // Act
            _config.UpdateConfig(new ReportingAPIResponse
            {
                Block = true,
                ConfigUpdatedAt = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
                Endpoints = new List<EndpointConfig>(),
                BlockedUserIds = new List<string>(),
                BypassedIPAddresses = new List<string>(),
                Domains = null,
                BlockNewOutgoingRequests = null
            });

            // Assert
            Assert.That(_config.ShouldBlockOutgoingRequest("allowed.example"), Is.False);
            Assert.That(_config.ShouldBlockOutgoingRequest("unknown.example"), Is.True);
        }

        [Test]
        public void UpdateFirewallLists_WithValidResponse_UpdatesFirewallLists()
        {
            // Arrange
            var blockedIpList = new FirewallListsAPIResponse.IPList
            {
                Source = "test",
                Description = "Test blocked IPs",
                Ips = new List<string> { "192.168.1.1" }
            };
            var allowedIpList = new FirewallListsAPIResponse.IPList
            {
                Source = "test",
                Description = "Test allowed IPs",
                Ips = new List<string> { "10.0.0.1" }
            };
            var response = new FirewallListsAPIResponse
            {
                BlockedIPAddresses = new[] { blockedIpList },
                AllowedIPAddresses = new[] { allowedIpList },
                BlockedUserAgents = "bot"
            };

            // Act
            _config.UpdateFirewallLists(response);

            // Assert
            Assert.That(_config.BlockedUserAgents, Is.Not.Null);
            Assert.That(_config.IsUserAgentBlocked("Mozilla/5.0 (compatible; Bot/1.0)"), Is.True);
        }

        [Test]
        public void UpdateFirewallLists_WithNullResponse_ClearsFirewallLists()
        {
            // Arrange
            var blockedIpList = new FirewallListsAPIResponse.IPList
            {
                Source = "test",
                Description = "Test blocked IPs",
                Ips = new List<string> { "192.168.1.1" }
            };
            var allowedIpList = new FirewallListsAPIResponse.IPList
            {
                Source = "test",
                Description = "Test allowed IPs",
                Ips = new List<string> { "10.0.0.1" }
            };
            var initialResponse = new FirewallListsAPIResponse
            {
                BlockedIPAddresses = new[] { blockedIpList },
                AllowedIPAddresses = new[] { allowedIpList },
                BlockedUserAgents = "bot"
            };
            _config.UpdateFirewallLists(initialResponse);

            // Act
            _config.UpdateFirewallLists(null);

            // Assert
            Assert.That(_config.BlockedUserAgents, Is.Null);
            Assert.That(_config.IsUserAgentBlocked("Mozilla/5.0 (compatible; Bot/1.0)"), Is.False);
        }

        [Test]
        public void UpdateFirewallLists_WithMonitoredConfig_UpdatesMonitoredMatchers()
        {
            // Arrange
            var monitoredIpList = new FirewallListsAPIResponse.IPList
            {
                Key = "tor/exit_nodes",
                Ips = new List<string> { "9.9.9.0/24" }
            };
            var userAgentDetail = new FirewallListsAPIResponse.UserAgentDetail
            {
                Key = "googlebot",
                Pattern = "googlebot"
            };
            var response = new FirewallListsAPIResponse
            {
                MonitoredIPAddresses = new[] { monitoredIpList },
                MonitoredUserAgents = "googlebot|bingbot",
                UserAgentDetails = new[] { userAgentDetail }
            };

            // Act
            _config.UpdateFirewallLists(response);

            // Assert
            Assert.That(_config.GetMatchingMonitoredIPListKeys("9.9.9.9"), Is.EquivalentTo(new[] { "tor/exit_nodes" }));
            Assert.That(_config.GetMatchingMonitoredIPListKeys("::ffff:9.9.9.9"), Is.EquivalentTo(new[] { "tor/exit_nodes" }));
            Assert.That(_config.IsMonitoredUserAgent("GoogleBot/2.1"), Is.True);
            Assert.That(_config.GetMatchingUserAgentKeys("GoogleBot/2.1"), Is.EquivalentTo(new[] { "googlebot" }));
        }

        [Test]
        public void UpdateFirewallLists_WithBlockedIpListKeys_UpdatesBlockedIpMatchers()
        {
            // Arrange
            var blockedIpList = new FirewallListsAPIResponse.IPList
            {
                Key = "known_threat_actors/public_scanners",
                Ips = new List<string> { "8.8.8.0/24" }
            };
            var response = new FirewallListsAPIResponse
            {
                BlockedIPAddresses = new[] { blockedIpList }
            };

            // Act
            _config.UpdateFirewallLists(response);

            // Assert
            Assert.That(_config.GetMatchingBlockedIPListKeys("8.8.8.8"), Is.EquivalentTo(new[] { "known_threat_actors/public_scanners" }));
            Assert.That(_config.GetMatchingBlockedIPListKeys("::ffff:8.8.8.8"), Is.EquivalentTo(new[] { "known_threat_actors/public_scanners" }));
        }

        [Test]
        public void UpdateFirewallLists_WithInvalidUserAgentRegex_DoesNotThrowAndDisablesRegexMatching()
        {
            // Arrange
            var response = new FirewallListsAPIResponse
            {
                BlockedUserAgents = "(",
                MonitoredUserAgents = "["
            };

            // Act + Assert
            Assert.DoesNotThrow(() => _config.UpdateFirewallLists(response));
            Assert.That(_config.BlockedUserAgents, Is.Null);
            Assert.That(_config.IsUserAgentBlocked("GoogleBot/2.1"), Is.False);
            Assert.That(_config.IsMonitoredUserAgent("GoogleBot/2.1"), Is.False);
        }

        [Test]
        public void UpdateFirewallLists_WithNullAndEmptyIpLists_UsesValidIpsOnly()
        {
            // Arrange
            var response = new FirewallListsAPIResponse
            {
                BlockedIPAddresses = new FirewallListsAPIResponse.IPList[]
                {
                    null,
                    new FirewallListsAPIResponse.IPList { Ips = null },
                    new FirewallListsAPIResponse.IPList { Ips = new[] { "203.0.113.10" } }
                },
                AllowedIPAddresses = new FirewallListsAPIResponse.IPList[]
                {
                    null,
                    new FirewallListsAPIResponse.IPList { Ips = null },
                    new FirewallListsAPIResponse.IPList { Ips = new[] { "198.51.100.10" } }
                }
            };

            // Act + Assert
            Assert.DoesNotThrow(() => _config.UpdateFirewallLists(response));
            Assert.That(_config.BlockList.IsIPBlocked("203.0.113.10"), Is.True);
            Assert.That(_config.BlockList.IsIPAllowed("198.51.100.10"), Is.True);
        }
    }
}
