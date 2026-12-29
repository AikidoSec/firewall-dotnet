using Aikido.Zen.Core;
using Aikido.Zen.Core.Api;
using Aikido.Zen.Core.Models;
namespace Aikido.Zen.Test
{
    public class AgentContextTests
    {
        private AgentContext _agentContext;

        [SetUp]
        public void Setup()
        {
            _agentContext = new AgentContext();
        }

        [Test]
        public void TrustProxyConfig_IsCapturedOnceAndPreservedWhenClearingMonitoringData()
        {
            var originalTrustProxy = Environment.GetEnvironmentVariable("AIKIDO_TRUST_PROXY");
            try
            {
                Environment.SetEnvironmentVariable("AIKIDO_TRUST_PROXY", "2");
                var context = new AgentContext();
                Environment.SetEnvironmentVariable("AIKIDO_TRUST_PROXY", "false");
                context.Clear();

                Assert.Multiple(() =>
                {
                    Assert.That(context.TrustProxyConfig.Enabled, Is.True);
                    Assert.That(context.TrustProxyConfig.HopCount, Is.EqualTo(2));
                    Assert.That(new AgentContext().TrustProxyConfig.Enabled, Is.False);
                });
            }
            finally
            {
                Environment.SetEnvironmentVariable("AIKIDO_TRUST_PROXY", originalTrustProxy);
            }
        }

        [Test]
        public void UpdateBlockedUsers_ShouldUpdateBlockedUsersList()
        {
            // Arrange
            var users = new[] { "user1", "user2", "user3" };

            // Act
            _agentContext.Config.UpdateBlockedUsers(users);

            // Assert
            Assert.That(_agentContext.Config.IsUserBlocked("user1"), Is.True);
            Assert.That(_agentContext.Config.IsUserBlocked("user2"), Is.True);
            Assert.That(_agentContext.Config.IsUserBlocked("user3"), Is.True);
            Assert.That(_agentContext.Config.IsUserBlocked("user4"), Is.False);
        }

        [Test]
        public void UpdateBlockedUsers_WithEmptyList_ShouldClearBlockedUsers()
        {
            // Arrange
            _agentContext.Config.UpdateBlockedUsers(new[] { "user1" });

            // Act
            _agentContext.Config.UpdateBlockedUsers(System.Array.Empty<string>());

            // Assert
            Assert.That(_agentContext.Config.IsUserBlocked("user1"), Is.False);
        }

        [Test]
        public void UpdateUsersExcludedFromRateLimiting_ShouldUpdateExcludedUsersList()
        {
            // Arrange
            var users = new[] { "user1", "user2", "user3" };

            // Act
            _agentContext.Config.UpdateUsersExcludedFromRateLimiting(users);

            // Assert
            Assert.That(_agentContext.Config.IsUserExcludedFromRateLimiting("user1"), Is.True);
            Assert.That(_agentContext.Config.IsUserExcludedFromRateLimiting("user2"), Is.True);
            Assert.That(_agentContext.Config.IsUserExcludedFromRateLimiting("user3"), Is.True);
            Assert.That(_agentContext.Config.IsUserExcludedFromRateLimiting("user4"), Is.False);
        }

        [Test]
        public void UpdateUsersExcludedFromRateLimiting_WithEmptyList_ShouldClearExcludedUsers()
        {
            // Arrange
            _agentContext.Config.UpdateUsersExcludedFromRateLimiting(new[] { "user1" });

            // Act
            _agentContext.Config.UpdateUsersExcludedFromRateLimiting(System.Array.Empty<string>());

            // Assert
            Assert.That(_agentContext.Config.IsUserExcludedFromRateLimiting("user1"), Is.False);
        }

        [Test]
        public void IsBlocked_ShouldCheckAllBlockingConditions()
        {
            // Arrange
            var user = new User("user1", "blocked");
            var ip = "8.8.8.100";  // Using public IP
            var url = "http://localhost:80/testUrl";
            var endpoints = new List<EndpointConfig> {
                new EndpointConfig {
                    Method = "GET",
                    Route = "testUrl",
                    AllowedIPAddresses = new[] { "9.9.9.0/24" }
                }
            };
            var blockedUserAgents = "googlebot|bingbot|yandexbot";

            _agentContext.Config.UpdateBlockedUsers(new[] { "user1" });
            _agentContext.Config.BlockList.UpdateBlockedIps(new[] { ("manual", (IEnumerable<string>)new[] { "8.8.8.101" }) });  // Using public IP
            _agentContext.Config.BlockList.UpdateAllowedIpsPerEndpoint(endpoints);
            _agentContext.Config.UpdateBlockedUserAgents(blockedUserAgents);

            // Act & Assert
            var context1 = new Context { User = user, RemoteAddress = "8.8.8.102", Method = "GET", Url = url, UserAgent = "useragent", Route = "testUrl" };
            var context2 = new Context { RemoteAddress = "8.8.8.101", Method = "GET", Url = url, UserAgent = "useragent", Route = "testUrl" };
            var context3 = new Context { RemoteAddress = ip, Method = "GET", Url = url, UserAgent = "useragent", Route = "testUrl" };
            var context4 = new Context { RemoteAddress = "9.9.9.1", Method = "GET", Url = url, UserAgent = "useragent", Route = "testUrl" };
            var context5 = new Context { RemoteAddress = "invalid.ip", Method = "GET", Url = url, UserAgent = "useragent", Route = "testUrl" };
            var context6 = new Context { User = new User("user2", "allowed"), RemoteAddress = "9.9.9.1", Method = "GET", Url = url, UserAgent = "useragent", Route = "testUrl" };
            var context7 = new Context { User = new User("user2", "allowed"), RemoteAddress = "8.8.8.101", Method = "GET", Url = url, UserAgent = "googlebot", Route = "testUrl" };

            Assert.That(_agentContext.IsBlocked(context1, out var reason1)); // Blocked user
            Assert.That(_agentContext.IsBlocked(context2, out var reason2)); // Blocked IP
            Assert.That(_agentContext.IsBlocked(context3, out var reason3)); // Not in allowed subnet
            Assert.That(_agentContext.IsBlocked(context4, out var reason4), Is.False); // In allowed subnet
            Assert.That(_agentContext.IsBlocked(context5, out var reason5), Is.False); // Invalid IP should not be blocked
            Assert.That(_agentContext.IsBlocked(context6, out var reason6), Is.False); // Non-blocked user in allowed subnet
            Assert.That(_agentContext.IsBlocked(context7, out var reason7), Is.True); // Blocked user agent
        }

        [Test]
        public void IsBlocked_WithMonitoredConfig_TracksIpAndUserAgentStats()
        {
            // Arrange
            var monitoredIpList = new FirewallListsAPIResponse.IPList
            {
                Key = "tor/exit_nodes",
                Ips = new[] { "9.9.9.0/24" }
            };
            var userAgentDetail = new FirewallListsAPIResponse.UserAgentDetail
            {
                Key = "googlebot",
                Pattern = "googlebot"
            };
            _agentContext.Config.UpdateFirewallLists(new FirewallListsAPIResponse
            {
                MonitoredIPAddresses = new[] { monitoredIpList },
                MonitoredUserAgents = "googlebot",
                UserAgentDetails = new[] { userAgentDetail }
            });

            var context = new Context
            {
                RemoteAddress = "9.9.9.9",
                UserAgent = "GoogleBot/2.1",
                Method = "GET",
                Url = "http://localhost/test",
                Route = "/test"
            };

            // Act
            var blocked = _agentContext.IsBlocked(context, out var reason);

            // Assert
            Assert.Multiple(() =>
            {
                Assert.That(blocked, Is.False);
                Assert.That(reason, Is.Null);
                Assert.That(_agentContext.Stats.IpAddresses.Breakdown["tor/exit_nodes"], Is.EqualTo(1));
                Assert.That(_agentContext.Stats.UserAgents.Breakdown["googlebot"], Is.EqualTo(1));
            });
        }

        [Test]
        public void IsBlocked_WhenRouteDenied_DoesNotTrackIpMatches()
        {
            // Arrange
            var monitoredIpList = new FirewallListsAPIResponse.IPList
            {
                Key = "tor/exit_nodes",
                Ips = new[] { "8.8.8.0/24" }
            };
            _agentContext.Config.UpdateFirewallLists(new FirewallListsAPIResponse
            {
                MonitoredIPAddresses = new[] { monitoredIpList }
            });

            _agentContext.Config.BlockList.UpdateAllowedIpsPerEndpoint(new[]
            {
                new EndpointConfig
                {
                    Method = "GET",
                    Route = "/test",
                    AllowedIPAddresses = new[] { "9.9.9.0/24" }
                }
            });

            var context = new Context
            {
                RemoteAddress = "8.8.8.8",
                Method = "GET",
                Url = "http://localhost/test",
                Route = "/test"
            };

            // Act
            var blocked = _agentContext.IsBlocked(context, out var reason);

            // Assert
            Assert.Multiple(() =>
            {
                Assert.That(blocked, Is.True);
                Assert.That(reason, Is.EqualTo("Your IP address is not allowed to access this resource."));
                Assert.That(_agentContext.Stats.IpAddresses.Breakdown.ContainsKey("tor/exit_nodes"), Is.False);
            });
        }

        [TestCase("known_threat_actors/public_scanners", "8.8.8.0/24")]
        [TestCase("playbook_blocklist/playbook", "8.8.8.8")]
        public void IsBlocked_WithBlockedIp_TracksMonitoredAndBlockedIpKeys(string key, string ip)
        {
            // Arrange
            var monitoredIpList = new FirewallListsAPIResponse.IPList
            {
                Key = "tor/exit_nodes",
                Ips = new[] { "8.8.8.0/24" }
            };
            _agentContext.Sidequest.ApplyConfig(new SidequestConfigResponse
            {
                UpdatedAt = 1, Enabled = true, SidequestIPs = new[] { "8.8.8.8" }
            });
            var blockedIpList = new FirewallListsAPIResponse.IPList
            {
                Key = key,
                Ips = new[] { ip }
            };
            _agentContext.Config.UpdateFirewallLists(new FirewallListsAPIResponse
            {
                MonitoredIPAddresses = new[] { monitoredIpList },
                BlockedIPAddresses = new[] { blockedIpList }
            });

            var context = new Context
            {
                RemoteAddress = "8.8.8.8",
                Method = "GET",
                Url = "http://localhost/test",
                Route = "/test"
            };

            // Act
            var blocked = _agentContext.IsBlocked(context, out var reason);

            // Assert
            Assert.Multiple(() =>
            {
                Assert.That(blocked, Is.True);
                Assert.That(reason, Is.EqualTo("IP is blocked"));
                Assert.That(_agentContext.Stats.IpAddresses.Breakdown["tor/exit_nodes"], Is.EqualTo(1));
                Assert.That(_agentContext.Stats.IpAddresses.Breakdown[key], Is.EqualTo(1));
            });
        }

        [Test]
        public void AddRequest_ShouldIncrementRequests()
        {
            // Act
            _agentContext.AddRequest();

            // Assert
            Assert.That(_agentContext.Requests, Is.EqualTo(1));
        }

        [Test]
        public void AddAbortedRequest_ShouldIncrementRequestsAborted()
        {
            // Act
            _agentContext.AddAbortedRequest();

            // Assert
            Assert.That(_agentContext.RequestsAborted, Is.EqualTo(1));
        }

        [Test]
        public void AddAttackDetected_ShouldIncrementAttacksDetected()
        {
            // Act
            _agentContext.AddAttackDetected();

            // Assert
            Assert.That(_agentContext.AttacksDetected, Is.EqualTo(1));
        }

        [Test]
        public void AddAttackDetectedAndBlocked_ShouldIncrementAttacksBlocked()
        {
            // Act
            _agentContext.AddAttackDetected(true);

            // Assert
            Assert.Multiple(() =>
            {
                Assert.That(_agentContext.AttacksDetected, Is.EqualTo(1));
                Assert.That(_agentContext.AttacksBlocked, Is.EqualTo(1));
            });
        }

        [Test]
        public void AddHostname_ShouldAddHostnameToDictionary()
        {
            // Arrange
            var hostname = "example.com:8080";

            // Act
            _agentContext.AddHostname(hostname);

            // Assert
            var host = _agentContext.Hostnames.FirstOrDefault(h => h.Hostname == "example.com");
            Assert.That(host == null, Is.False);
            Assert.That(host.Port, Is.EqualTo(8080));
        }

        [Test]
        public void AddHostname_WithInvalidHostname_DoesNotAddToHostnames()
        {
            // Arrange
            var hostname = "";

            // Act
            _agentContext.AddHostname(hostname);

            // Assert
            Assert.That(_agentContext.Hostnames, Is.Empty);
        }

        [Test]
        public void AddUser_ShouldHandleNullGracefully()
        {
            // Arrange
            User? user = null;
            var ipAddress = "192.168.1.1";

            // Act
            _agentContext.AddUser(user, ipAddress);

            // Assert
            Assert.That(_agentContext.Users, Is.Empty);
        }

        [Test]
        public void AddUser_ShouldAddUserToDictionary()
        {
            // Arrange
            var user = new User("user1", "User One");
            var ipAddress = "192.168.1.1";

            // Act
            _agentContext.AddUser(user, ipAddress);

            // Assert
            var userExtended = _agentContext.Users.FirstOrDefault(u => u.Id == "user1");
            Assert.That(userExtended == null, Is.False);
            Assert.That(userExtended.Name, Is.EqualTo("User One"));
            Assert.That(userExtended.LastIpAddress, Is.EqualTo(ipAddress));
        }

        [Test]
        public void AddRoute_ShouldAddRouteToDictionary()
        {
            // Arrange
            var context = new Context
            {
                Url = "http://example.com/api/test",
                Method = "GET",
                Route = "/api/test"
            };

            // Act
            _agentContext.AddRoute(context);

            // Assert
            var route = _agentContext.Routes.FirstOrDefault(r => r.Path == context.Route);
            Assert.That(route == null, Is.False);
            Assert.That(route.Method, Is.EqualTo(context.Method));
            Assert.That(route.Hits, Is.EqualTo(1));
        }

        [Test]
        public void AddRoute_WithNullContext_HandlesGracefully()
        {
            // Act
            _agentContext.AddRoute(null!);

            // Assert
            Assert.That(_agentContext.Routes, Is.Empty);
        }

        [Test]
        public void AddRoute_WithNullUrl_HandlesGracefully()
        {
            // Arrange
            var context = new Context
            {
                Method = "GET",
                Url = null
            };

            // Act
            _agentContext.AddRoute(context);

            // Assert
            Assert.That(_agentContext.Routes.Count() == 0);
        }

        [Test]
        public void AddRoute_WithInvalidContext_DoesNotAddToRoutes()
        {
            // Arrange
            Context? context = null;

            // Act
            _agentContext.AddRoute(context);

            // Assert
            Assert.That(_agentContext.Routes, Is.Empty);
        }

        [Test]
        public void AddRoute_ShouldIncrementHits_ForRoutesAndHosts()
        {
            // Arrange
            var context = new Context
            {
                Url = "http://example.com/api/repeated",
                Method = "GET",
                Route = "/api/repeated"
            };

            // Act
            _agentContext.Clear();
            _agentContext.AddRoute(context); // Hit 1 (TryAdd)
            _agentContext.AddRoute(context); // Hit 2 (TryGetValue -> Increment)
            _agentContext.AddRoute(context); // Hit 3 (TryGetValue -> Increment)

            _agentContext.AddHostname("example.com:8080"); // Hit 1 (TryAdd)
            _agentContext.AddHostname("example.com:8080"); // Hit 2 (TryGetValue -> Increment)
            _agentContext.AddHostname("example.com:8080"); // Hit 3 (TryGetValue -> Increment)
            _agentContext.AddHostname("example.com:8081"); // Hit 1 (TryAdd)

            // Assert
            Assert.That(_agentContext.Routes.Count(), Is.EqualTo(1), "Should only be one route entry.");
            var route = _agentContext.Routes.First();
            Assert.That(route.Path, Is.EqualTo(context.Route));
            Assert.That(route.Method, Is.EqualTo(context.Method));
            Assert.That(route.Hits, Is.EqualTo(3), "Hits should be incremented for the same route.");

            Assert.That(_agentContext.Hostnames.Count(), Is.EqualTo(2), "Should only be two hostnames entries.");
            var host = _agentContext.Hostnames.FirstOrDefault(x => x.Port == 8080);
            Assert.That(host.Hostname, Is.EqualTo("example.com"));
            Assert.That(host.Hits, Is.EqualTo(3));

            host = _agentContext.Hostnames.FirstOrDefault(x => x.Port == 8081);
            Assert.That(host.Hostname, Is.EqualTo("example.com"));
            Assert.That(host.Port, Is.EqualTo(8081));
            Assert.That(host.Hits, Is.EqualTo(1));
        }

        [Test]
        public void Clear_ShouldResetAllProperties()
        {
            // Arrange
            _agentContext.AddRequest();
            _agentContext.AddAbortedRequest();
            _agentContext.AddAttackDetected(true);
            _agentContext.AddHostname("example.com:8080");
            _agentContext.AddUser(new User("user1", "User One"), "192.168.1.1");
            _agentContext.AddRoute(new Context
            {
                Route = "/api/test",
                Method = "GET"
            });

            // Act
            _agentContext.Clear();

            // Assert
            Assert.That(_agentContext.Requests, Is.EqualTo(0));
            Assert.That(_agentContext.RequestsAborted, Is.EqualTo(0));
            Assert.That(_agentContext.AttacksDetected, Is.EqualTo(0));
            Assert.That(_agentContext.AttacksBlocked, Is.EqualTo(0));
            Assert.That(_agentContext.Hostnames, Is.Empty);
            Assert.That(_agentContext.Users, Is.Empty);
            Assert.That(_agentContext.Routes, Is.Empty);
        }

        [Test]
        public void IsBlocked_ShouldReturnTrue_WhenUserIsBlocked()
        {
            // Arrange
            _agentContext.Config.UpdateBlockedUsers(new[] { "user1" });
            var context = new Context { User = new User("user1", "Blocked User"), RemoteAddress = string.Empty, Method = string.Empty, Url = string.Empty, UserAgent = string.Empty };

            // Act
            bool isBlocked = _agentContext.IsBlocked(context, out var reason);

            // Assert
            Assert.That(isBlocked, Is.True);
            Assert.That(reason, Is.EqualTo("User is blocked"));
        }

        [Test]
        public void IsBlocked_ShouldReturnFalse_WhenUserIsNotBlocked()
        {
            // Arrange
            _agentContext.Config.UpdateBlockedUsers(new[] { "user1" });
            var context = new Context { User = new User("user2", "Not Blocked User"), RemoteAddress = string.Empty, Method = string.Empty, Url = string.Empty, UserAgent = string.Empty };

            // Act
            bool isBlocked = _agentContext.IsBlocked(context, out var reason);

            // Assert
            Assert.That(isBlocked, Is.False);
            Assert.That(reason, Is.Null);
        }

        [Test]
        public void UpdateRatelimitedRoutes_ShouldUpdateEndpointsList()
        {
            // Arrange
            var endpoints = new List<EndpointConfig> {
                new EndpointConfig {
                    Method = "GET",
                    Route = "/api/test1",
                    RateLimiting = new RateLimitingConfig { MaxRequests = 30, WindowSizeInMS = 2000 }
                },
                new EndpointConfig {
                    Method = "POST",
                    Route = "/api/test2",
                    RateLimiting = new RateLimitingConfig { MaxRequests = 60 }
                }
            };

            // Act
            _agentContext.Config.UpdateRatelimitedRoutes(endpoints);

            // Assert
            var endpointsList = _agentContext.Config.Endpoints.ToList();
            Assert.That(endpointsList.Count, Is.EqualTo(2));

            var endpoint1 = endpointsList.FirstOrDefault(e => e.Method == "GET" && e.Route == "/api/test1");
            var endpoint2 = endpointsList.FirstOrDefault(e => e.Method == "POST" && e.Route == "/api/test2");

            Assert.That(endpoint1, Is.Not.Null);
            Assert.That(endpoint1.RateLimiting.MaxRequests, Is.EqualTo(30));
            Assert.That(endpoint1.RateLimiting.WindowSizeInMS, Is.EqualTo(2000));

            Assert.That(endpoint2, Is.Not.Null);
            Assert.That(endpoint2.RateLimiting.MaxRequests, Is.EqualTo(60));
        }

        [Test]
        public void UpdateRatelimitedRoutes_ShouldReplaceExistingEndpoints()
        {
            // Arrange
            var initialEndpoints = new List<EndpointConfig> {
                new EndpointConfig {
                    Method = "GET",
                    Route = "/api/old",
                    RateLimiting = new RateLimitingConfig { MaxRequests = 100 }
                }
            };
            _agentContext.Config.UpdateRatelimitedRoutes(initialEndpoints);

            var newEndpoints = new List<EndpointConfig> {
                new EndpointConfig {
                    Method = "GET",
                    Route = "/api/new",
                    RateLimiting = new RateLimitingConfig { MaxRequests = 30 }
                }
            };

            // Act
            _agentContext.Config.UpdateRatelimitedRoutes(newEndpoints);

            // Assert
            var endpointsList = _agentContext.Config.Endpoints.ToList();
            Assert.That(endpointsList.Count, Is.EqualTo(1));
            Assert.That(endpointsList.Any(e => e.Method == "GET" && e.Route == "/api/new"), Is.True);
            Assert.That(endpointsList.Any(e => e.Method == "GET" && e.Route == "/api/old"), Is.False);
        }

        [Test]
        public void IsProtectionDisabledForEndpoint_ShouldReturnTrue_WhenMatchingEndpointDisablesProtection()
        {
            _agentContext.Config.UpdateRatelimitedRoutes(new[]
            {
                new EndpointConfig
                {
                    Method = "POST",
                    Route = "/api/stored_ssrf",
                    ForceProtectionOff = true
                }
            });

            var context = new Context
            {
                Method = "POST",
                Route = "/api/stored_ssrf",
                Path = "/api/stored_ssrf",
                Url = "https://app.local/api/stored_ssrf"
            };

            Assert.That(_agentContext.Config.IsProtectionDisabledForEndpoint(context), Is.True);
        }

        [Test]
        public void UpdateConfig_ShouldUpdateAllConfigurationAspects()
        {
            // Arrange
            var block = true;
            var blockedUsers = new[] { "user1", "user2" };
            var endpoints = new[]
            {
                new EndpointConfig
                {
                    Method = "GET",
                    Route = "/test",
                    AllowedIPAddresses = new[] { "192.168.1.0/24" },
                    RateLimiting = new RateLimitingConfig { MaxRequests = 60 }

                }
            };
            var configVersion = 123L;

            var response = new ReportingAPIResponse
            {
                Block = block,
                BlockedUserIds = blockedUsers,
                Endpoints = endpoints,
                ConfigUpdatedAt = configVersion
            };

            // Act
            _agentContext.Config.UpdateConfig(response);

            // Assert
            Assert.Multiple(() =>
            {
                Assert.That(Environment.GetEnvironmentVariable("AIKIDO_BLOCK"), Is.EqualTo("true"));
                Assert.That(_agentContext.Config.IsUserBlocked("user1"), Is.True);
                Assert.That(_agentContext.Config.IsUserBlocked("user2"), Is.True);

                var endpointsList = _agentContext.Config.Endpoints.ToList();
                var endpoint = endpointsList.FirstOrDefault(e => e.Method == "GET" && e.Route == "/test");
                Assert.That(endpoint, Is.Not.Null);
                Assert.That(endpoint.RateLimiting.MaxRequests, Is.EqualTo(60));

                Assert.That(_agentContext.Config.ConfigLastUpdated, Is.EqualTo(configVersion));
            });
        }

        [Test]
        public void UpdateBlockedIps_ShouldUpdateBlockedSubnets()
        {
            // Arrange
            var blockedIPs = new[] { "192.168.1.0/24", "10.0.0.1" };
            var blockedIPList = new FirewallListsAPIResponse.IPList
            {
                Ips = blockedIPs,
                Description = "Test"
            };
            var firewallAPiResponse = new FirewallListsAPIResponse { BlockedIPAddresses = new[] { blockedIPList } };

            // Act
            _agentContext.Config.UpdateFirewallLists(firewallAPiResponse);

            // Assert
            Assert.Multiple(() =>
            {
                Assert.That(_agentContext.Config.BlockList.IsIPBlocked("192.168.1.100"), Is.True);
                Assert.That(_agentContext.Config.BlockList.IsIPBlocked("10.0.0.1"), Is.True);
                Assert.That(_agentContext.Config.BlockList.IsIPBlocked("172.16.0.1"), Is.False);
            });
        }

        [Test]
        public void UpdateBlockedIps_WithNullInput_ShouldHandleGracefully()
        {
            // Arrange
            var ips = new[] { "192.168.1.1" };
            var ipList = new FirewallListsAPIResponse.IPList
            {
                Ips = ips,
                Description = "Test"
            };

            var firewallListsAPIResponse = new FirewallListsAPIResponse { BlockedIPAddresses = new[] { ipList } };
            _agentContext.Config.UpdateFirewallLists(firewallListsAPIResponse);

            // Act
            _agentContext.Config.UpdateFirewallLists((FirewallListsAPIResponse?)null);

            // Assert
            Assert.That(_agentContext.Config.BlockList.IsIPBlocked("192.168.1.1"), Is.False);
        }

        [Test]
        public void UpdateBlockedIps_WithInvalidIPs_ShouldSkipInvalidOnes()
        {
            // Arrange
            var blockedIPs = new[] { "invalid-ip", "192.168.1.1", "not-an-ip" };
            var blockedIpList = new FirewallListsAPIResponse.IPList
            {
                Ips = blockedIPs,
                Description = "Test"
            };
            var firewallAPiResponse = new FirewallListsAPIResponse { BlockedIPAddresses = new[] { blockedIpList } };

            // Act
            _agentContext.Config.UpdateFirewallLists(firewallAPiResponse);

            // Assert
            Assert.Multiple(() =>
            {
                Assert.That(_agentContext.Config.BlockList.IsIPBlocked("192.168.1.1"), Is.True);
                Assert.That(_agentContext.Config.BlockList.IsIPBlocked("invalid-ip"), Is.False);
                Assert.That(_agentContext.Config.BlockList.IsIPBlocked("not-an-ip"), Is.False);
            });
        }

        [Test]
        public void UpdateBlockedUserAgents_ShouldUpdateBlockedUserAgentsList()
        {
            // Arrange
            var userAgents = "googlebot|bingbot|yandexbot";

            // Act
            _agentContext.Config.UpdateBlockedUserAgents(userAgents);

            // Assert
            Assert.That(_agentContext.Config.IsUserAgentBlocked("googlebot"), Is.True);
            Assert.That(_agentContext.Config.IsUserAgentBlocked("bingbot"), Is.True);
            Assert.That(_agentContext.Config.IsUserAgentBlocked("yandexbot"), Is.True);
            Assert.That(_agentContext.Config.IsUserAgentBlocked("Opera/9.80"), Is.False);
        }

        [Test]
        public void UpdateBlockedUserAgents_WithEmptyList_ShouldClearBlockedUserAgents()
        {
            // Arrange
            _agentContext.Config.UpdateBlockedUserAgents("Mozilla/5.0");

            // Act
            _agentContext.Config.UpdateBlockedUserAgents(null);

            // Assert
            Assert.That(_agentContext.Config.IsUserAgentBlocked("Mozilla/5.0"), Is.False);
        }

        [Test]
        public void IsUserAgentBlocked_ShouldReturnTrue_WhenUserAgentIsBlocked()
        {
            // Arrange
            var userAgent = "Mozilla/5.0";
            _agentContext.Config.UpdateBlockedUserAgents(userAgent);

            // Act
            var isBlocked = _agentContext.Config.IsUserAgentBlocked(userAgent);

            // Assert
            Assert.That(isBlocked, Is.True);
        }

        [Test]
        public void IsUserAgentBlocked_ShouldReturnFalse_WhenUserAgentIsNotBlocked()
        {
            // Arrange
            var userAgent = "Mozilla/5.0";

            // Act
            var isBlocked = _agentContext.Config.IsUserAgentBlocked(userAgent);

            // Assert
            Assert.That(isBlocked, Is.False);
        }

        [Test]
        public void AddHostname_ShouldEvictLeastFrequentlyUsed_WhenMaxReached()
        {
            // Arrange
            const int MaxHostnames = 2000; // Use a smaller number for faster testing maybe?
            var firstHostname = "host0.com:80";
            _agentContext.Clear();

            // Act
            // Add the first hostname (Hits = 1)
            _agentContext.AddHostname(firstHostname);

            // Add MaxHostnames more hostnames, ensuring they all end up with Hits = 2
            for (int i = 1; i <= MaxHostnames; i++)
            {
                var hostname = $"host{i}.com:80";
                // AddHostname calls AddOrUpdate internally.
                // When adding host[MaxHostnames], Size >= MaxHostnames triggers eviction *before* add.
                // LFU is host0 (Hits=1). host0 is evicted.
                _agentContext.AddHostname(hostname); // Adds host{i}(1). Size reaches MaxHostnames.
                _agentContext.AddHostname(hostname); // Updates host{i}(2). Size remains MaxHostnames.
            }
            // Final state: host1..host[MaxHostnames] (all Hits=2). Size = MaxHostnames. host0 was evicted.

            // Assert
            Assert.Multiple(() =>
            {
                Assert.That(_agentContext.Hostnames.Count(), Is.EqualTo(MaxHostnames), "Dictionary size should be at max capacity.");
                // host0 (Hits=1) should have been evicted when host[MaxHostnames] was added.
                Assert.That(_agentContext.Hostnames.Any(h => h.Hostname == "host0.com"), Is.False, "First hostname (host0) should be evicted as LFU.");
                // Verify one of the later added hostnames (host1) is still present.
                Assert.That(_agentContext.Hostnames.Any(h => h.Hostname == "host1.com"), Is.True, "A hostname with higher hits (host1) should remain.");
                // Verify the last hostname added (host[MaxHostnames]) is present.
                Assert.That(_agentContext.Hostnames.Any(h => h.Hostname == $"host{MaxHostnames}.com"), Is.True, "The last hostname added should remain.");
            });
        }

        [Test]
        public void AddUser_ShouldEvictLeastFrequentlyUsed_WhenMaxReached()
        {
            // Arrange
            const int MaxUsers = 2000;
            var firstUser = new User("user0", "User 0");
            var ipAddress = "192.168.0.1";
            _agentContext.Clear();

            // Act
            // Add the first user (Hits = 1)
            _agentContext.AddUser(firstUser, ipAddress);

            // Add MaxUsers more users, ensuring they all end up with Hits = 2
            for (int i = 1; i <= MaxUsers; i++)
            {
                var user = new User($"user{i}", $"User {i}");
                // AddUser calls AddOrUpdate internally.
                // When adding user[MaxUsers], Size >= MaxUsers triggers eviction *before* add.
                // LFU is user0 (Hits=1). user0 is evicted.
                _agentContext.AddUser(user, ipAddress); // Adds user{i}(1). Size reaches MaxUsers.
                _agentContext.AddUser(user, ipAddress); // Updates user{i}(2). Size remains MaxUsers.
            }
            // Final state: user1..user[MaxUsers] (all Hits=2). Size = MaxUsers. user0 was evicted.

            // Assert
            Assert.Multiple(() =>
            {
                Assert.That(_agentContext.Users.Count(), Is.EqualTo(MaxUsers), "Dictionary size should be at max capacity.");
                // user0 (Hits=1) should have been evicted when user[MaxUsers] was added.
                Assert.That(_agentContext.Users.Any(u => u.Id == "user0"), Is.False, "First user (user0) should be evicted as LFU.");
                // Verify one of the later added users (user1) is still present.
                Assert.That(_agentContext.Users.Any(u => u.Id == "user1"), Is.True, "A user with higher hits (user1) should remain.");
                // Verify the last user added (user[MaxUsers]) is present.
                Assert.That(_agentContext.Users.Any(u => u.Id == $"user{MaxUsers}"), Is.True, "The last user added should remain.");
            });
        }

        [Test]
        public void AddRoute_ShouldEvictLeastFrequentlyUsed_WhenMaxReached()
        {
            // Arrange
            const int MaxRoutes = 5000;
            var firstRouteContext = new Context { Url = "http://example.com/route0", Method = "GET", Route = "/route0" };
            _agentContext.Clear();

            // Act
            // Add the first route (Hits = 1)
            _agentContext.AddRoute(firstRouteContext);

            // Add MaxRoutes more routes, ensuring they all end up with Hits = 2
            for (int i = 1; i <= MaxRoutes; i++)
            {
                var routeContext = new Context { Url = $"http://example.com/route{i}", Method = "GET", Route = $"/route{i}" };
                // AddRoute calls AddOrUpdate internally.
                // When adding route[MaxRoutes], Size >= MaxRoutes triggers eviction *before* add.
                // LFU is route0 (Hits=1). route0 is evicted.
                _agentContext.AddRoute(routeContext); // Adds route{i}(1). Size reaches MaxRoutes.
                _agentContext.AddRoute(routeContext); // Updates route{i}(2). Size remains MaxRoutes.
            }
            // Final state: route1..route[MaxRoutes] (all Hits=2). Size = MaxRoutes. route0 was evicted.

            // Assert
            Assert.Multiple(() =>
            {
                Assert.That(_agentContext.Routes.Count(), Is.EqualTo(MaxRoutes), "Dictionary size should be at max capacity.");
                // route0 (Hits=1) should have been evicted when route[MaxRoutes] was added.
                Assert.That(_agentContext.Routes.Any(r => r.Path == "/route0"), Is.False, "First route (route0) should be evicted as LFU.");
                // Verify one of the later added routes (route1) is still present.
                Assert.That(_agentContext.Routes.Any(r => r.Path == "/route1"), Is.True, "A route with higher hits (/route1) should remain.");
                // Verify the last route added (route[MaxRoutes]) is present.
                Assert.That(_agentContext.Routes.Any(r => r.Path == $"/route{MaxRoutes}"), Is.True, "The last route added should remain.");
            });
        }
    }
}
