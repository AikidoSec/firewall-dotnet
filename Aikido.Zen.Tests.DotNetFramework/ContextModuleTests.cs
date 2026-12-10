using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Principal;
using System.Text;
using System.Threading.Tasks;
using System.Web;
using System.Web.Hosting;
using System.Web.Routing;
using Aikido.Zen.Core;
using Aikido.Zen.Core.Api;
using Aikido.Zen.Core.Helpers;
using Aikido.Zen.Core.Models;
using Aikido.Zen.DotNetFramework.HttpModules;
using Moq;
using NUnit.Framework;


namespace Aikido.Zen.Tests.DotNetFramework
{
    public class ContextModuleTests
    {
        private HttpContext _mockHttpContext;
        private ContextModule _contextModule;

        [SetUp]
        public void Setup()
        {
            RouteTable.Routes.Clear();
            _contextModule = new ContextModule();
        }

        [TestCase("true", null, "8.8.8.8")]
        [TestCase("TRUE", null, "8.8.8.8")]
        [TestCase("YeS", "Connecting-IP", "8.8.8.8")]
        [TestCase(null, null, "8.8.8.8")]
        [TestCase("false", null, "9.9.9.9")]
        [TestCase("1", null, "9.9.9.9")]
        [TestCase("2", null, "10.42.0.10")]
        [TestCase("3", null, "8.8.8.8")]
        [TestCase("4", null, "9.9.9.9")]
        [TestCase("5", null, "7.7.7.7")]
        [TestCase("2", "Connecting-IP", "10.42.0.10")]
        [TestCase("false", "Connecting-IP", "9.9.9.9")]
        [TestCase("9.9.9.0/24", null, "8.8.8.8")]
        [TestCase("9.9.9.0/24,8.8.8.8", null, "7.7.7.7")]
        [TestCase("10.0.0.0/8", null, "9.9.9.9")]
        [TestCase("9.9.9.9", "Connecting-IP", "8.8.8.8")]
        [TestCase("0.0.0.0/0", null, "9.9.9.9")]
        [TestCase("9.9.9.9/33", null, "9.9.9.9")]
        public void GetClientIp_UsesConfiguredProxyPolicy_ForCombinedHeader(
            string trustProxy, string headerName, string expectedIp)
        {
            var originalTrust = Environment.GetEnvironmentVariable("AIKIDO_TRUST_PROXY");
            var originalHeader = Environment.GetEnvironmentVariable("AIKIDO_CLIENT_IP_HEADER");
            try
            {
                Environment.SetEnvironmentVariable("AIKIDO_TRUST_PROXY", trustProxy);
                Environment.SetEnvironmentVariable("AIKIDO_CLIENT_IP_HEADER", headerName);
                var name = headerName ?? "X-Forwarded-For";
                var request = new Mock<SimpleWorkerRequest>("/", Path.GetTempPath(), "api/test", "", new StringWriter())
                {
                    CallBase = true
                };
                request.Setup(r => r.GetRemoteAddress()).Returns("9.9.9.9");
                request.Setup(r => r.GetUnknownRequestHeaders()).Returns(new[]
                {
                    new[] { name, "7.7.7.7,,8.8.8.8,10.42.0.10," }
                });
                var context = new HttpContext(request.Object);
                var getClientIp = typeof(ContextModule).GetMethod("GetClientIp", BindingFlags.NonPublic | BindingFlags.Static);
                var trustProxyConfig = TrustProxyConfig.Parse(trustProxy);

                Assert.That(getClientIp.Invoke(null, new object[]
                {
                    context,
                    trustProxyConfig,
                    false
                }), Is.EqualTo(expectedIp));
            }
            finally
            {
                Environment.SetEnvironmentVariable("AIKIDO_TRUST_PROXY", originalTrust);
                Environment.SetEnvironmentVariable("AIKIDO_CLIENT_IP_HEADER", originalHeader);
            }
        }

        [TestCase("fe80::1%eth0", "fe80::1")]
        [TestCase("fe80::2", "fe80::2%eth0")]
        public void AllowlistedForwardedHop_MatchesRegardlessOfIPv6Zone(string forwardedIp, string allowedIp)
        {
            var allowedIps = new IPRange();
            allowedIps.InsertRange(allowedIp);

            var clientIp = IPHeaderHelper.GetClientIpFromHeader(
                $"{forwardedIp}, 192.0.2.1", TrustProxyConfig.Parse("2"));

            Assert.That(allowedIps.IsIpInRange(clientIp), Is.True);
        }

        [TestCase("10.1.2.3", "8.8.8.8", true)]
        [TestCase("9.9.9.9", "9.9.9.9", false)]
        public async Task BeginRequest_CapturesProxyTrust(string connectionIp, string expectedClientIp, bool expectedTrust)
        {
            var originalHttpContext = HttpContext.Current;
            var originalDisable = Environment.GetEnvironmentVariable("AIKIDO_DISABLE");
            var originalTrust = Environment.GetEnvironmentVariable("AIKIDO_TRUST_PROXY");
            Environment.SetEnvironmentVariable("AIKIDO_DISABLE", "false");
            Environment.SetEnvironmentVariable("AIKIDO_TRUST_PROXY", "10.0.0.0/8");
            var agent = Agent.NewInstance(new ZenApi(Mock.Of<IReportingAPIClient>(), Mock.Of<IRuntimeAPIClient>()));
            try
            {
                var request = new Mock<SimpleWorkerRequest>("/", Path.GetTempPath(), "api/test", "", new StringWriter())
                {
                    CallBase = true
                };
                request.Setup(r => r.GetRemoteAddress()).Returns(connectionIp);
                request.Setup(r => r.GetUnknownRequestHeaders()).Returns(new[]
                {
                    new[] { "X-Forwarded-For", "8.8.8.8" }
                });
                var httpContext = new HttpContext(request.Object);
                HttpContext.Current = httpContext;
                var application = new HttpApplication();
                typeof(HttpApplication).GetField("_context", BindingFlags.NonPublic | BindingFlags.Instance)
                    .SetValue(application, httpContext);

                await (Task)typeof(ContextModule).GetMethod("Context_BeginRequestAsync", BindingFlags.NonPublic | BindingFlags.Instance)
                    .Invoke(_contextModule, new object[] { application, EventArgs.Empty });

                var context = Aikido.Zen.DotNetFramework.Zen.GetContext();
                Assert.That(context, Is.Not.Null);
                Assert.Multiple(() =>
                {
                    Assert.That(context.RemoteAddress, Is.EqualTo(expectedClientIp));
                    Assert.That(context.IsBehindTrustedProxy, Is.EqualTo(expectedTrust));
                });
            }
            finally
            {
                Aikido.Zen.DotNetFramework.Zen.ClearCurrentContext();
                agent.Dispose();
                HttpContext.Current = originalHttpContext;
                Environment.SetEnvironmentVariable("AIKIDO_DISABLE", originalDisable);
                Environment.SetEnvironmentVariable("AIKIDO_TRUST_PROXY", originalTrust);
            }
        }

        [TestCase("session=first", 1)]
        [TestCase("session=first; session=second", 1)]
        [TestCase("session=first; session=second; session=third", 1)]
        [TestCase("session=first; other=second; session=third", 2)]
        public async Task BeginRequest_CapturesRequestWithRepeatedCookieNames(string cookieHeader, int expectedCookieCount)
        {
            var originalHttpContext = HttpContext.Current;
            var originalDisable = Environment.GetEnvironmentVariable("AIKIDO_DISABLE");
            var agent = Agent.NewInstance(new ZenApi(Mock.Of<IReportingAPIClient>(), Mock.Of<IRuntimeAPIClient>()));
            try
            {
                Environment.SetEnvironmentVariable("AIKIDO_DISABLE", "false");
                var httpContext = new HttpContext(new CookieWorkerRequest(cookieHeader));
                HttpContext.Current = httpContext;
                var application = new HttpApplication();
                typeof(HttpApplication).GetField("_context", BindingFlags.NonPublic | BindingFlags.Instance)
                    .SetValue(application, httpContext);

                await (Task)typeof(ContextModule).GetMethod("Context_BeginRequestAsync", BindingFlags.NonPublic | BindingFlags.Instance)
                    .Invoke(_contextModule, new object[] { application, EventArgs.Empty });

                var context = Aikido.Zen.DotNetFramework.Zen.GetContext();
                Assert.That(context, Is.Not.Null);
                Assert.Multiple(() =>
                {
                    Assert.That(context.Cookies.Count, Is.EqualTo(expectedCookieCount));
                    Assert.That(context.Cookies["session"], Is.EqualTo("first"));
                    Assert.That(context.ParsedUserInput.Single(input => input.Location == "cookies.session").Value, Is.EqualTo("first"));
                    Assert.That(context.ParsedUserInput.Single(input => input.Location == "query.q").Value, Is.EqualTo("needle"));
                });
            }
            finally
            {
                Aikido.Zen.DotNetFramework.Zen.ClearCurrentContext();
                HttpContext.Current = originalHttpContext;
                Environment.SetEnvironmentVariable("AIKIDO_DISABLE", originalDisable);
                agent.Dispose();
            }
        }

        [TestCase(1024)]
        [TestCase(1025)]
        [TestCase(10000)]
        [TestCase(10001)]
        public async Task BeginRequest_FormInspectionLimit_DoesNotChangeApplicationBody(int count)
        {
            var originalHttpContext = HttpContext.Current;
            var originalDisable = Environment.GetEnvironmentVariable("AIKIDO_DISABLE");
            var agent = Agent.NewInstance(new ZenApi(Mock.Of<IReportingAPIClient>(), Mock.Of<IRuntimeAPIClient>()));
            try
            {
                Environment.SetEnvironmentVariable("AIKIDO_DISABLE", "false");
                var body = string.Join("&", Enumerable.Repeat("f=v", count));
                var httpContext = new HttpContext(new FormWorkerRequest(body));
                HttpContext.Current = httpContext;
                var application = new HttpApplication();
                typeof(HttpApplication).GetField("_context", BindingFlags.NonPublic | BindingFlags.Instance)
                    .SetValue(application, httpContext);

                await (Task)typeof(ContextModule).GetMethod("Context_BeginRequestAsync", BindingFlags.NonPublic | BindingFlags.Instance)
                    .Invoke(_contextModule, new object[] { application, EventArgs.Empty });

                var captured = httpContext.Items[Aikido.Zen.DotNetFramework.Zen.ContextItemKey] as Context;
                Assert.That(captured, Is.Not.Null);
                Assert.That(captured.ParsedUserInput.Count(input => input.Location == "body.f"), Is.EqualTo(count > 10000 ? 0 : count + 1));
                Assert.That(httpContext.Response.StatusCode, Is.EqualTo(200));
                Assert.That(httpContext.Request.InputStream.Position, Is.Zero);
                using (var reader = new StreamReader(httpContext.Request.InputStream))
                {
                    Assert.That(reader.ReadToEnd(), Is.EqualTo(body));
                }
            }
            finally
            {
                Aikido.Zen.DotNetFramework.Zen.ClearCurrentContext();
                HttpContext.Current = originalHttpContext;
                Environment.SetEnvironmentVariable("AIKIDO_DISABLE", originalDisable);
                agent.Dispose();
            }
        }

        [Test]
        public async Task BeginRequest_Utf16JsonBody_IsInspectedWithTheRequestCharset()
        {
            var originalHttpContext = HttpContext.Current;
            var originalDisable = Environment.GetEnvironmentVariable("AIKIDO_DISABLE");
            var agent = Agent.NewInstance(new ZenApi(Mock.Of<IReportingAPIClient>(), Mock.Of<IRuntimeAPIClient>()));
            try
            {
                Environment.SetEnvironmentVariable("AIKIDO_DISABLE", "false");
                var body = Encoding.Unicode.GetBytes("{\"name\":\"' OR 1=1 --\"}");
                var httpContext = new HttpContext(new FormWorkerRequest(body, "application/json; charset=utf-16"));
                HttpContext.Current = httpContext;
                var application = new HttpApplication();
                typeof(HttpApplication).GetField("_context", BindingFlags.NonPublic | BindingFlags.Instance)
                    .SetValue(application, httpContext);

                await (Task)typeof(ContextModule).GetMethod("Context_BeginRequestAsync", BindingFlags.NonPublic | BindingFlags.Instance)
                    .Invoke(_contextModule, new object[] { application, EventArgs.Empty });

                var captured = httpContext.Items[Aikido.Zen.DotNetFramework.Zen.ContextItemKey] as Context;
                Assert.That(captured, Is.Not.Null);
                Assert.That(captured.ParsedUserInput.Any(input => input.Value == "' OR 1=1 --"), Is.True);
            }
            finally
            {
                Aikido.Zen.DotNetFramework.Zen.ClearCurrentContext();
                HttpContext.Current = originalHttpContext;
                Environment.SetEnvironmentVariable("AIKIDO_DISABLE", originalDisable);
                agent.Dispose();
            }
        }

        private class FormWorkerRequest : SimpleWorkerRequest
        {
            private readonly byte[] _body;
            private readonly string _contentType;

            public FormWorkerRequest(string body)
                : this(Encoding.UTF8.GetBytes(body), "application/x-www-form-urlencoded")
            {
            }

            public FormWorkerRequest(byte[] body, string contentType)
                : base("/", Path.GetTempPath(), "api/test", "", new StringWriter())
            {
                _body = body;
                _contentType = contentType;
            }

            public override string GetHttpVerbName() => "POST";
            public override byte[] GetPreloadedEntityBody() => _body;
            public override bool IsEntireEntityBodyIsPreloaded() => true;
            public override int GetTotalEntityBodyLength() => _body.Length;

            public override string GetKnownRequestHeader(int index)
            {
                if (index == HeaderContentType)
                {
                    return _contentType;
                }
                if (index == HeaderContentLength)
                {
                    return _body.Length.ToString();
                }
                return base.GetKnownRequestHeader(index);
            }
        }

        private class CookieWorkerRequest : SimpleWorkerRequest
        {
            private readonly string _cookieHeader;

            public CookieWorkerRequest(string cookieHeader)
                : base("/", Path.GetTempPath(), "api/test", "q=needle", new StringWriter())
            {
                _cookieHeader = cookieHeader;
            }

            public override string GetKnownRequestHeader(int index)
            {
                return index == HeaderCookie ? _cookieHeader : base.GetKnownRequestHeader(index);
            }
        }

        [TestCase(true, 200)]
        [TestCase(true, 302)]
        [TestCase(false, 200)]
        public void EndRequest_ReportsDiscoveredRoutesAndRequestTotal(bool forceProtectionOff, int statusCode)
        {
            var originalHttpContext = HttpContext.Current;
            try
            {
                Agent.Instance.Context.Config.Clear();
                Agent.Instance.ClearContext();
                Agent.Instance.Context.Config.UpdateConfig(new ReportingAPIResponse
                {
                    Endpoints = new[] { new EndpointConfig { Route = "/orders", Method = "GET", ForceProtectionOff = forceProtectionOff } },
                    RequestCountExclusions = new RequestCountExclusions
                    {
                        Exact = new HashSet<string> { "/status" },
                        Suffix = new[] { "/healthz" }
                    }
                });
                var paths = new[] { "/status", "/api/healthz", "/orders" };
                foreach (var path in paths)
                {
                    EndGetRequest(path, statusCode);
                }
                EndGetRequest("/decoy", 200, servedSidequest: true);

                var heartbeat = Aikido.Zen.Core.Models.Events.Heartbeat.Create(Agent.Instance.Context);
                var expectedRoutes = forceProtectionOff ? new[] { "/status", "/api/healthz" } : paths;
                Assert.Multiple(() =>
                {
                    Assert.That(heartbeat.Stats.Requests.Total, Is.EqualTo(forceProtectionOff ? 0 : 1));
                    Assert.That(heartbeat.Routes.Select(route => route.Path), Is.EquivalentTo(expectedRoutes));
                    Assert.That(Aikido.Zen.DotNetFramework.Zen.GetContext(), Is.Null);
                });
            }
            finally
            {
                Aikido.Zen.DotNetFramework.Zen.ClearCurrentContext();
                HttpContext.Current = originalHttpContext;
                Agent.Instance.ClearContext();
                Agent.Instance.Context.Config.Clear();
            }
        }

        private void EndGetRequest(string path, int statusCode, bool servedSidequest = false)
        {
            var url = "http://test.local" + path;
            var httpContext = new HttpContext(new HttpRequest(string.Empty, url, string.Empty), new HttpResponse(new StringWriter()));
            httpContext.Response.StatusCode = statusCode;
            HttpContext.Current = httpContext;
            Aikido.Zen.DotNetFramework.Zen.SetCurrentContext(new Context { Route = path, Path = path, Method = "GET", Url = url, ServedSidequest = servedSidequest });
            var application = new HttpApplication();
            typeof(HttpApplication).GetField("_context", BindingFlags.NonPublic | BindingFlags.Instance)
                .SetValue(application, httpContext);
            typeof(ContextModule).GetMethod("Context_EndRequest", BindingFlags.NonPublic | BindingFlags.Instance)
                .Invoke(_contextModule, new object[] { application, EventArgs.Empty });
        }

        [Test]
        public void GetParametrizedRoute_ReturnsCorrectRoutePattern_ForStaticFiles()
        {
            // Arrange
            RouteTable.Routes.Add(new System.Web.Routing.Route("static/file.js", new StopRoutingHandler()));
            _mockHttpContext = new HttpContext(new HttpRequest(string.Empty, "http://test.local/static/file.js", string.Empty), new HttpResponse(null));

            // Act
            var route = _contextModule.GetParametrizedRoute(_mockHttpContext);

            // Assert
            Assert.That("/static/file.js", Is.EqualTo(route));
        }

        [Test]
        public void GetParametrizedRoute_ReturnsCorrectRoutePattern_ForRouteParameters()
        {
            // Arrange
            RouteTable.Routes.Add(new System.Web.Routing.Route("api/items/{id}", new StopRoutingHandler()));
            _mockHttpContext = new HttpContext(new HttpRequest(string.Empty, "http://test.local/api/items/123", string.Empty), new HttpResponse(null));

            // Act
            var route = _contextModule.GetParametrizedRoute(_mockHttpContext);

            // Assert
            Assert.That("/api/items/{id}", Is.EqualTo(route));
        }

        [Test]
        public void GetParametrizedRoute_ReturnsCorrectRoutePattern()
        {
            // Arrange
            RouteTable.Routes.Add(new System.Web.Routing.Route("api/test", new StopRoutingHandler()));
            _mockHttpContext = new HttpContext(new HttpRequest(string.Empty, "http://test.local/api/test", string.Empty), new HttpResponse(null));

            // Act
            var route = _contextModule.GetParametrizedRoute(_mockHttpContext);

            // Assert
            Assert.That("/api/test", Is.EqualTo(route));
        }

        [Test]
        public void GetParametrizedRoute_ReturnsMostSpecificRoutePattern_WhenMultipleRoutesMatch()
        {
            // Arrange
            RouteTable.Routes.Add(new System.Web.Routing.Route("api/items/{id}", new StopRoutingHandler()));
            RouteTable.Routes.Add(new System.Web.Routing.Route("api/items/special/{id}", new StopRoutingHandler()));
            _mockHttpContext = new HttpContext(new HttpRequest(string.Empty, "http://test.local/api/items/special/123", string.Empty), new HttpResponse(null));

            // Act
            var route = _contextModule.GetParametrizedRoute(_mockHttpContext);

            // Assert
            Assert.That("/api/items/special/{id}", Is.EqualTo(route));
        }

        [Test]
        public void GetParametrizedRoute_ReturnsMostSpecificRoutePattern_WhenMultipleRoutesWithAndWithoutParametersMatch()
        {
            // Arrange
            RouteTable.Routes.Add(new System.Web.Routing.Route("api/items/{id}", new System.Web.Routing.StopRoutingHandler()));
            RouteTable.Routes.Add(new System.Web.Routing.Route("api/items/special", new StopRoutingHandler()));
            _mockHttpContext = new HttpContext(new HttpRequest(string.Empty, "http://test.local/api/items/special", string.Empty), new HttpResponse(null));

            // Act
            var route = _contextModule.GetParametrizedRoute(_mockHttpContext);

            // Assert
            Assert.That("/api/items/special", Is.EqualTo(route));
        }

        [Test]
        public void GetParametrizedRoute_ReturnsMostSpecificRoutePattern_WhenMultipleRoutesWithDifferentDepthsMatch()
        {
            // Arrange
            RouteTable.Routes.Add(new System.Web.Routing.Route("api/{version}/items/{id}", new StopRoutingHandler()));
            RouteTable.Routes.Add(new System.Web.Routing.Route("api/v1/items/{id}", new StopRoutingHandler()));
            _mockHttpContext = new HttpContext(new HttpRequest(string.Empty, "http://test.local/api/v1/items/123", string.Empty), new HttpResponse(null));

            // Act
            var route = _contextModule.GetParametrizedRoute(_mockHttpContext);

            // Assert
            Assert.That("/api/v1/items/{id}", Is.EqualTo(route));
        }

        [Test]
        public void GetParametrizedRoute_ReturnsParameterizedRoute_WhenNoRouteFound()
        {
            // Arrange
            _mockHttpContext = new HttpContext(
                new HttpRequest(string.Empty, "http://test.local/api/users/123/posts/abc123dEf456", string.Empty),
                new HttpResponse(null));

            // Act
            var route = _contextModule.GetParametrizedRoute(_mockHttpContext);

            // Assert
            Assert.That(route, Is.EqualTo("/api/users/:number/posts/:secret"));
        }

        [Test]
        public void GetParametrizedRoute_ReturnsParameterizedRoute_ForEmailAddress()
        {
            // Arrange
            _mockHttpContext = new HttpContext(
                new HttpRequest(string.Empty, "http://test.local/api/users/john.doe@example.com", string.Empty),
                new HttpResponse(null));

            // Act
            var route = _contextModule.GetParametrizedRoute(_mockHttpContext);

            // Assert
            Assert.That(route, Is.EqualTo("/api/users/:email"));
        }

        [Test]
        public void GetParametrizedRoute_ReturnsParameterizedRoute_ForUUID()
        {
            // Arrange
            _mockHttpContext = new HttpContext(
                new HttpRequest(string.Empty, "http://test.local/api/users/109156be-c4fb-41ea-b1b4-efe1671c5836", string.Empty),
                new HttpResponse(null));

            // Act
            var route = _contextModule.GetParametrizedRoute(_mockHttpContext);

            // Assert
            Assert.That(route, Is.EqualTo("/api/users/:uuid"));
        }

        [Test]
        public void GetParametrizedRoute_ReturnsOriginalUrl_WhenPathIsSingleSegment()
        {
            // Arrange
            // Add a generic slug route to simulate a catch-all scenario
            RouteTable.Routes.Add(new System.Web.Routing.Route("{slug}", new StopRoutingHandler()));

            // Test case where the path segment *is* a parameter type recognized by BuildRouteFromUrl (like UUID)
            _mockHttpContext = new HttpContext(
                new HttpRequest(string.Empty, "http://test.local/this-is-a-potential-slug", string.Empty),
                new HttpResponse(null));

            // Act
            var route = _contextModule.GetParametrizedRoute(_mockHttpContext);

            // Assert
            _mockHttpContext = new HttpContext(
                new HttpRequest(string.Empty, "http://test.local/109156be-c4fb-41ea-b1b4-efe1671c5836", string.Empty),
                new HttpResponse(null));
            route = _contextModule.GetParametrizedRoute(_mockHttpContext);

            Assert.That(route, Is.EqualTo("/109156be-c4fb-41ea-b1b4-efe1671c5836")); // PathIsSingleSegment would return true for /:uuid
            _mockHttpContext = new HttpContext(
               new HttpRequest(string.Empty, "http://test.local/simple-slug", string.Empty),
               new HttpResponse(null));
            route = _contextModule.GetParametrizedRoute(_mockHttpContext);
            Assert.That(route, Is.EqualTo("/simple-slug")); // PathIsSingleSegment would return false for /simple-slug

            // Test case where PathIsSingleSegment would be false (multiple segments)
            _mockHttpContext = new HttpContext(
                new HttpRequest(string.Empty, "http://test.local/users/123/profile", string.Empty),
                new HttpResponse(null));
            route = _contextModule.GetParametrizedRoute(_mockHttpContext);
            Assert.That(route, Is.EqualTo("/users/:number/profile")); // PathIsSingleSegment would return false for /users/:number/profile
        }

        [Test]
        public void FlattenQueryParameters_FlattensSingleParameter()
        {
            // Arrange
            var queryString = new System.Collections.Specialized.NameValueCollection();
            queryString.Add("param1", "value1");
            queryString.Add(null, "#fragment");

            // Act
            var method = typeof(ContextModule).GetMethod("FlattenQueryParameters", BindingFlags.NonPublic | BindingFlags.Static);
            var result = (IDictionary<string, string>)method.Invoke(null, new object[] { queryString });

            // Assert
            Assert.That(result, Is.Not.Null);
            Assert.That(result.ContainsKey("param1"), Is.True);
            Assert.That(result["param1"], Is.EqualTo("value1"));
            Assert.That(result[string.Empty], Is.EqualTo("#fragment"));
        }

        [Test]
        public void FlattenQueryParameters_FlattensMultipleParameters()
        {
            // Arrange
            var queryString = new System.Collections.Specialized.NameValueCollection();
            queryString.Add("param1", "value1");
            queryString.Add("param1", "value2");
            queryString.Add("param1", "value3");

            // Act
            var method = typeof(ContextModule).GetMethod("FlattenQueryParameters", BindingFlags.NonPublic | BindingFlags.Static);
            var result = (IDictionary<string, string>)method.Invoke(null, new object[] { queryString });

            // Assert
            Assert.That(result, Is.Not.Null);
            Assert.That(result.ContainsKey("param1"), Is.True);
            Assert.That(result["param1"], Is.EqualTo("value1"));
            Assert.That(result.ContainsKey("param1[1]"), Is.True);
            Assert.That(result["param1[1]"], Is.EqualTo("value2"));
            Assert.That(result.ContainsKey("param1[2]"), Is.True);
            Assert.That(result["param1[2]"], Is.EqualTo("value3"));
        }

        [Test]
        public void FlattenHeaders_FlattensSingleHeader()
        {
            // Arrange
            var headers = new System.Collections.Specialized.NameValueCollection();
            headers.Add("X-Custom-Header", "custom-value");

            // Act
            var method = typeof(ContextModule).GetMethod("FlattenHeaders", BindingFlags.NonPublic | BindingFlags.Static);
            var result = (IDictionary<string, string>)method.Invoke(null, new object[] { headers });

            // Assert
            Assert.That(result, Is.Not.Null);
            Assert.That(result.ContainsKey("X-Custom-Header"), Is.True);
            Assert.That(result["X-Custom-Header"], Is.EqualTo("custom-value"));
        }

        [Test]
        public void FlattenHeaders_FlattensMultipleHeaders()
        {
            // Arrange
            var headers = new System.Collections.Specialized.NameValueCollection();
            headers.Add("Accept", "text/html");
            headers.Add("Accept", "application/json");
            headers.Add("Accept", "application/xml");

            // Act
            var method = typeof(ContextModule).GetMethod("FlattenHeaders", BindingFlags.NonPublic | BindingFlags.Static);
            var result = (IDictionary<string, string>)method.Invoke(null, new object[] { headers });

            // Assert
            Assert.That(result, Is.Not.Null);
            Assert.That(result.ContainsKey("Accept"), Is.True);
            Assert.That(result["Accept"], Is.EqualTo("text/html"));
            Assert.That(result.ContainsKey("Accept[1]"), Is.True);
            Assert.That(result["Accept[1]"], Is.EqualTo("application/json"));
            Assert.That(result.ContainsKey("Accept[2]"), Is.True);
            Assert.That(result["Accept[2]"], Is.EqualTo("application/xml"));
        }

        [Test]
        public void SetUserAction_DoesNotTrackAuthenticatedPrincipalByDefault()
        {
            var httpContext = new HttpContext(
                new HttpRequest(string.Empty, "http://test.local/api/test", string.Empty),
                new HttpResponse(new StringWriter()))
            {
                User = new GenericPrincipal(new GenericIdentity("authenticated-user"), Array.Empty<string>())
            };

            var user = Aikido.Zen.DotNetFramework.Zen.SetUserAction(httpContext);

            Assert.That(user, Is.Null);
        }

        [Test]
        public void PopulateAuthenticatedUser_UpdatesExistingContextUser_AndCapturesUser()
        {
            Agent.Instance.ClearContext();
            var originalSetUserAction = Aikido.Zen.DotNetFramework.Zen.SetUserAction;

            try
            {
                var user = new User("context-user", "Context User");
                var httpContext = new HttpContext(
                    new HttpRequest(string.Empty, "http://test.local/api/test", string.Empty),
                    new HttpResponse(new StringWriter()));
                HttpContext.Current = httpContext;
                var aikidoContext = new Context
                {
                    Url = "http://test.local/api/test",
                    Path = "/api/test",
                    Method = "GET",
                    Route = "/api/test",
                    RemoteAddress = "127.0.0.1"
                };
                Aikido.Zen.DotNetFramework.Zen.SetCurrentContext(aikidoContext);
                Aikido.Zen.DotNetFramework.Zen.SetUserAction = _ => user;

                ContextModule.PopulateAuthenticatedUser(httpContext);

                var capturedUser = Agent.Instance.Context.Users.SingleOrDefault(u => u.Id == user.Id);

                Assert.Multiple(() =>
                {
                    Assert.That(aikidoContext.User, Is.SameAs(user));
                    Assert.That(capturedUser, Is.Not.Null);
                    Assert.That(capturedUser.Name, Is.EqualTo(user.Name));
                    Assert.That(capturedUser.LastIpAddress, Is.EqualTo(aikidoContext.RemoteAddress));
                });
            }
            finally
            {
                Aikido.Zen.DotNetFramework.Zen.ClearCurrentContext();
                HttpContext.Current = null;
                Aikido.Zen.DotNetFramework.Zen.SetUserAction = originalSetUserAction;
                Agent.Instance.ClearContext();
            }
        }

        [Test]
        public async Task PopulateAuthenticatedUser_ThenHandleBlocking_CapturesUserOnce()
        {
            Agent.Instance.ClearContext();
            Agent.Instance.Context.Config.UpdateBlockedUsers(new[] { "blocked-user" });
            var originalSetUserAction = Aikido.Zen.DotNetFramework.Zen.SetUserAction;

            try
            {
                var user = new User("blocked-user", "Blocked User");
                var httpContext = new HttpContext(
                    new HttpRequest(string.Empty, "http://test.local/api/test", string.Empty),
                    new HttpResponse(new StringWriter()));
                HttpContext.Current = httpContext;
                var aikidoContext = new Context
                {
                    Url = "http://test.local/api/test",
                    Path = "/api/test",
                    Method = "GET",
                    Route = "/api/test",
                    RemoteAddress = "127.0.0.1"
                };
                Aikido.Zen.DotNetFramework.Zen.SetCurrentContext(aikidoContext);
                Aikido.Zen.DotNetFramework.Zen.SetUserAction = _ => user;

                ContextModule.PopulateAuthenticatedUser(httpContext);
                await BlockingModule.HandleBlockingAsync(httpContext, () => { });

                var capturedUser = Agent.Instance.Context.Users.Single(u => u.Id == user.Id);

                Assert.Multiple(() =>
                {
                    Assert.That(capturedUser.Hits, Is.EqualTo(1));
                    Assert.That(httpContext.Response.StatusCode, Is.EqualTo(403));
                });
            }
            finally
            {
                Aikido.Zen.DotNetFramework.Zen.ClearCurrentContext();
                HttpContext.Current = null;
                Aikido.Zen.DotNetFramework.Zen.SetUserAction = originalSetUserAction;
                Agent.Instance.ClearContext();
                Agent.Instance.Context.Config.UpdateBlockedUsers(Array.Empty<string>());
            }
        }

        [Test]
        public void PopulateRateLimitGroup_UpdatesExistingContextGroup()
        {
            var originalHttpContext = HttpContext.Current;
            var originalSetRateLimitGroupAction = Aikido.Zen.DotNetFramework.Zen.SetRateLimitGroupAction;

            try
            {
                var httpContext = new HttpContext(
                    new HttpRequest(string.Empty, "http://test.local/api/test", string.Empty),
                    new HttpResponse(new StringWriter()));
                HttpContext.Current = httpContext;
                var aikidoContext = new Context();
                Aikido.Zen.DotNetFramework.Zen.SetCurrentContext(aikidoContext);
                Aikido.Zen.DotNetFramework.Zen.SetRateLimitGroupAction = _ => "configured-group";

                ContextModule.PopulateRateLimitGroup(httpContext);

                Assert.That(aikidoContext.RateLimitGroup, Is.EqualTo("configured-group"));
            }
            finally
            {
                Aikido.Zen.DotNetFramework.Zen.ClearCurrentContext();
                HttpContext.Current = originalHttpContext;
                Aikido.Zen.DotNetFramework.Zen.SetRateLimitGroupAction = originalSetRateLimitGroupAction;
            }
        }

        [Test]
        public void PopulateRateLimitGroup_DoesNothingWithoutContext()
        {
            var originalSetRateLimitGroupAction = Aikido.Zen.DotNetFramework.Zen.SetRateLimitGroupAction;

            try
            {
                var httpContext = new HttpContext(
                    new HttpRequest(string.Empty, "http://test.local/api/test", string.Empty),
                    new HttpResponse(new StringWriter()));
                Aikido.Zen.DotNetFramework.Zen.SetRateLimitGroupAction = _ => "configured-group";

                Assert.DoesNotThrow(() => ContextModule.PopulateRateLimitGroup(httpContext));
            }
            finally
            {
                Aikido.Zen.DotNetFramework.Zen.ClearCurrentContext();
                Aikido.Zen.DotNetFramework.Zen.SetRateLimitGroupAction = originalSetRateLimitGroupAction;
            }
        }

        [Test]
        public void PopulateRateLimitGroup_DoesNotOverwriteContextGroupWhenConfiguredGroupIsEmpty()
        {
            var originalSetRateLimitGroupAction = Aikido.Zen.DotNetFramework.Zen.SetRateLimitGroupAction;

            try
            {
                var httpContext = new HttpContext(
                    new HttpRequest(string.Empty, "http://test.local/api/test", string.Empty),
                    new HttpResponse(new StringWriter()));
                var aikidoContext = new Context { RateLimitGroup = "existing-group" };
                Aikido.Zen.DotNetFramework.Zen.SetCurrentContext(aikidoContext);
                Aikido.Zen.DotNetFramework.Zen.SetRateLimitGroupAction = _ => string.Empty;

                ContextModule.PopulateRateLimitGroup(httpContext);

                Assert.That(aikidoContext.RateLimitGroup, Is.EqualTo("existing-group"));
            }
            finally
            {
                Aikido.Zen.DotNetFramework.Zen.ClearCurrentContext();
                Aikido.Zen.DotNetFramework.Zen.SetRateLimitGroupAction = originalSetRateLimitGroupAction;
            }
        }

    }
}
