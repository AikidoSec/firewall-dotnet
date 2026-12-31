using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Reflection;
using System.Text;
using System.Threading;
using Aikido.Zen.Core;
using Aikido.Zen.Core.Api;
using Aikido.Zen.Core.Exceptions;
using Aikido.Zen.Core.Models;
using Aikido.Zen.Core.Models.Events;
using Aikido.Zen.Core.Sinks;
using Aikido.Zen.Tests.Mocks;
using Moq;

namespace Aikido.Zen.Test
{
    [TestFixture]
    [NonParallelizable]
    public class OutboundRequestSinkPublicTests
    {
        private Mock<IReportingAPIClient> _reportingApiMock;
        private Mock<IRuntimeAPIClient> _runtimeApiMock;
        private Agent _agent;
        private Context? _activeContext;

        [SetUp]
        public void Setup()
        {
            Environment.SetEnvironmentVariable("AIKIDO_TOKEN", "test-token");
            Environment.SetEnvironmentVariable("AIKIDO_TRUST_PROXY", "true");
            Environment.SetEnvironmentVariable("AIKIDO_ENDPOINT", "http://localhost:3000");
            Environment.SetEnvironmentVariable("AIKIDO_BLOCK", null);

            _reportingApiMock = new Mock<IReportingAPIClient>();
            _reportingApiMock
                .Setup(r => r.ReportAsync(It.IsAny<string>(), It.IsAny<object>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(new ReportingAPIResponse { Success = true });
            _reportingApiMock
                .Setup(r => r.GetFirewallLists(It.IsAny<string>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(new FirewallListsAPIResponse { Success = true });

            _runtimeApiMock = new Mock<IRuntimeAPIClient>();
            _runtimeApiMock
                .Setup(r => r.GetConfig(It.IsAny<string>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(new ReportingAPIResponse { Success = true });
            _runtimeApiMock
                .Setup(r => r.GetConfigLastUpdated(It.IsAny<string>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(new ConfigLastUpdatedAPIResponse { Success = true });

            _agent = Agent.NewInstance(ZenApiMock.CreateMock(_reportingApiMock.Object, _runtimeApiMock.Object).Object);
            _agent.ClearContext();
            Patcher.Unpatch();
            Patcher.PatchSinks(() => _activeContext!);
        }

        [TearDown]
        public void TearDown()
        {
            Patcher.Unpatch();
            Environment.SetEnvironmentVariable("AIKIDO_BLOCK", null);
            _agent?.Dispose();
        }

        [TestCase("true")]
        [TestCase("false")]
        public void OnRequest_WhenDomainRuleBlocks_CapturesHostnameWithoutAttack(string block)
        {
            // Arrange
            Environment.SetEnvironmentVariable("AIKIDO_BLOCK", block);
            _agent.Context.Config.UpdateOutboundDomains(false, new[]
            {
                new OutboundDomainConfig { Hostname = "blocked.example", Mode = "block" }
            });

            // Act / Assert
            var exception = Assert.Throws<AikidoException>(() => OnRequest(
                new Uri("https://blocked.example/path"),
                GetHttpClientSendAsyncMethod(),
                CreateContext()));

            Assert.That(exception?.Message, Does.Contain("blocked.example"));
            Assert.That(_agent.Context.AttacksDetected, Is.EqualTo(0));
            Assert.That(_agent.Context.Hostnames.Any(h => h.Hostname == "blocked.example" && h.Port == 443), Is.True);
        }

        [Test]
        public void OnRequest_WhenDryModeAndBlockNewOutgoingRequests_OnlyAllowsListedDomains()
        {
            Environment.SetEnvironmentVariable("AIKIDO_BLOCK", "false");
            _agent.Context.Config.UpdateOutboundDomains(true, new[]
            {
                new OutboundDomainConfig { Hostname = "allowed.example", Mode = "allow" }
            });

            var method = GetHttpClientSendAsyncMethod();
            var context = CreateContext();
            Assert.That(OnRequest(new Uri("https://allowed.example/path"), method, context), Is.True);
            var exception = Assert.Throws<AikidoException>(() => OnRequest(
                new Uri("https://unknown.example/path"), method, context));

            Assert.That(exception?.Message, Does.Contain("unknown.example"));
            Assert.That(_agent.Context.AttacksDetected, Is.Zero);
        }

        [TestCase("true")]
        [TestCase("false")]
        public async Task BlockNewOutgoingRequests_AllowsOnlyAgentRequestsOnSameClient(string block)
        {
            Environment.SetEnvironmentVariable("AIKIDO_BLOCK", block);
            _agent.Context.Config.UpdateOutboundDomains(true, Array.Empty<OutboundDomainConfig>());
            using var server = new KeepAliveServer();
            var endpoint = $"http://127.0.0.1:{server.Port}";
            var previousEndpoint = Environment.GetEnvironmentVariable("AIKIDO_ENDPOINT");
            Environment.SetEnvironmentVariable("AIKIDO_ENDPOINT", endpoint);
            try
            {
                using var client = ApiClientHttpClientFactory.Create(3000);
                var reporting = new ReportingAPIClient(client);
                var runtime = new RuntimeAPIClient(client);
                Assert.That((await reporting.GetFirewallLists("token", CancellationToken.None)).Success, Is.True);
                Assert.That((await runtime.GetConfigLastUpdated("token", CancellationToken.None)).Success, Is.True);
                Assert.That(_agent.Context.Hostnames.Any(h => h.Hostname == "127.0.0.1" && h.Port == server.Port), Is.True);

                Assert.ThrowsAsync<AikidoException>(() => client.GetAsync(endpoint + "/config"));
            }
            finally
            {
                Environment.SetEnvironmentVariable("AIKIDO_ENDPOINT", previousEndpoint);
            }
        }

        [Test]
        public void OnRequest_WhenForceProtectionOffRoute_SkipsDomainBlocking()
        {
            // Arrange
            _agent.Context.Config.UpdateOutboundDomains(true, new[]
            {
                new OutboundDomainConfig { Hostname = "allowed.example", Mode = "allow" }
            });
            _agent.Context.Config.UpdateRatelimitedRoutes(new[]
            {
                new EndpointConfig
                {
                    Method = "GET",
                    Route = "/outbound",
                    ForceProtectionOff = true
                }
            });

            var context = new Context
            {
                Method = "GET",
                Route = "/outbound",
                Url = "https://app.local/outbound",
                RemoteAddress = "203.0.113.10"
            };

            // Act
            var result = OnRequest(
                new Uri("https://blocked.example/path"),
                GetHttpClientSendAsyncMethod(),
                context);

            // Assert
            Assert.That(result, Is.True);
            Assert.That(_agent.Context.Hostnames.Any(h => h.Hostname == "blocked.example" && h.Port == 443), Is.False);
        }

        [Test]
        public void OnRequest_WhenForceProtectionOffRouteHasNoDomainBlock_SkipsSink()
        {
            // Arrange
            _agent.Context.Config.UpdateOutboundDomains(false, Array.Empty<OutboundDomainConfig>());
            _agent.Context.Config.UpdateRatelimitedRoutes(new[]
            {
                new EndpointConfig
                {
                    Method = "GET",
                    Route = "/outbound",
                    ForceProtectionOff = true
                }
            });

            var context = CreateContext();

            // Act
            var result = OnRequest(
                new Uri("https://safe.example/path"),
                GetHttpClientSendAsyncMethod(),
                context);

            // Assert
            Assert.That(result, Is.True);
            Assert.That(_agent.Context.Hostnames.Any(h => h.Hostname == "safe.example" && h.Port == 443), Is.False);
        }

        [Test]
        public void OnRequest_WhenAikidoCoreHostAllowedByRules_DoesNotBlock()
        {
            // Arrange
            _agent.Context.Config.UpdateOutboundDomains(true, new[]
            {
                new OutboundDomainConfig { Hostname = "localhost", Mode = "allow" }
            });

            // Act
            var result = OnRequest(
                new Uri("http://localhost:3000/api/runtime/events"),
                GetHttpClientSendAsyncMethod(),
                null);

            // Assert
            Assert.That(result, Is.True);
            Assert.That(_agent.Context.Hostnames.Any(h => h.Hostname == "localhost" && h.Port == 3000), Is.True);
        }

        [Test]
        public void OnRequest_WhenAikidoRealtimeHostAllowedByRules_DoesNotBlock()
        {
            // Arrange
            _agent.Context.Config.UpdateOutboundDomains(true, new[]
            {
                new OutboundDomainConfig { Hostname = "localhost", Mode = "allow" }
            });

            // Act
            var result = OnRequest(
                new Uri("http://localhost:3001/config"),
                GetHttpClientSendAsyncMethod(),
                null);

            // Assert
            Assert.That(result, Is.True);
            Assert.That(_agent.Context.Hostnames.Any(h => h.Hostname == "localhost" && h.Port == 3001), Is.True);
        }

        [Test]
        public void OnRequest_WhenAikidoHostIsNotAllowedByRules_Blocks()
        {
            // Arrange
            Environment.SetEnvironmentVariable("AIKIDO_BLOCK", "true");
            _agent.Context.Config.UpdateOutboundDomains(true, new[]
            {
                new OutboundDomainConfig { Hostname = "safe.example", Mode = "allow" }
            });

            // Act / Assert
            var exception = Assert.Throws<AikidoException>(() => OnRequest(
                new Uri("http://localhost:3002/api/runtime/events"),
                GetHttpClientSendAsyncMethod(),
                null));

            Assert.That(exception?.Message, Does.Contain("localhost"));
        }

        [Test]
        public void OnRequest_WhenContextIsBypassed_SkipsSink()
        {
            // Arrange
            _agent.Context.Config.UpdateConfig(new ReportingAPIResponse
            {
                ConfigUpdatedAt = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
                Block = true,
                Endpoints = new EndpointConfig[0],
                BlockedUserIds = new string[0],
                BypassedIPAddresses = new[] { "1.2.3.4" }
            });
            _agent.Context.Config.UpdateOutboundDomains(false, new[]
            {
                new OutboundDomainConfig { Hostname = "domain1.example.com", Mode = "block" }
            });

            var context = new Context
            {
                Bypassed = true,
                RemoteAddress = "1.2.3.4",
                Method = "POST",
                Route = "/api/request",
                Url = "http://app.local/api/request"
            };

            // Act
            var result = OnRequest(
                new Uri("http://domain1.example.com/test"),
                GetHttpClientSendAsyncMethod(),
                context);

            // Assert
            Assert.That(result, Is.True);
            Assert.That(_agent.Context.Hostnames.Any(h => h.Hostname == "domain1.example.com" && h.Port == 80), Is.False);
        }

        [Test]
        public void OnRequest_WhenDomainRuleBlocks_ThrowsOutboundBlockedException()
        {
            // Arrange
            Environment.SetEnvironmentVariable("AIKIDO_BLOCK", "true");
            _agent.Context.Config.UpdateOutboundDomains(false, new[]
            {
                new OutboundDomainConfig { Hostname = "blocked.example", Mode = "block" }
            });

            // Act / Assert
            var exception = Assert.Throws<AikidoException>(() => OnRequest(
                new Uri("https://blocked.example/path"),
                GetHttpClientSendAsyncMethod(),
                CreateContext()));

            Assert.That(exception?.Message, Does.Contain("blocked.example"));
        }

        [Test]
        public void OnRequest_WithAbsoluteHttpClientRequest_CapturesRequestUri()
        {
            // Arrange
            // Act
            var result = OnRequest(
                new Uri("https://absolute.example/path"),
                GetHttpClientSendAsyncMethod(),
                CreateContext());

            // Assert
            Assert.That(result, Is.True);
            Assert.That(_agent.Context.Hostnames.Any(h => h.Hostname == "absolute.example" && h.Port == 443), Is.True);
        }

        [Test]
        public void OnRequest_WithBaseAddressAndNoRequest_CapturesBaseAddress()
        {
            // Act
            using var httpClient = new HttpClient { BaseAddress = new Uri("https://base-only.example") };
            var result = OnHttpClientRequest(
                null,
                httpClient,
                GetHttpClientSendAsyncMethod(),
                CreateContext());

            // Assert
            Assert.That(result, Is.True);
            Assert.That(_agent.Context.Hostnames.Any(h => h.Hostname == "base-only.example" && h.Port == 443), Is.True);
        }

        [Test]
        public void OnRequest_WithBaseAddressAndRelativeRequest_CapturesResolvedHost()
        {
            using var httpClient = new HttpClient { BaseAddress = new Uri("https://base.example") };
            using var request = new HttpRequestMessage(HttpMethod.Get, "/relative");

            var result = OnHttpClientRequest(
                request,
                httpClient,
                GetHttpClientSendAsyncMethod(),
                CreateContext());

            Assert.That(result, Is.True);
            Assert.That(_agent.Context.Hostnames.Any(h => h.Hostname == "base.example" && h.Port == 443), Is.True);
        }

        [Test]
        public void OnRequest_WithRelativeRequestAndNoBaseAddress_ReturnsTrue()
        {
            using var httpClient = new HttpClient();
            using var request = new HttpRequestMessage(HttpMethod.Get, "/relative");

            var result = OnHttpClientRequest(
                request,
                httpClient,
                GetHttpClientSendAsyncMethod(),
                CreateContext());

            Assert.Multiple(() =>
            {
                Assert.That(result, Is.True);
                Assert.That(OutboundRequestStateStore.TryGetHttpRequestState(request, out _), Is.False);
            });
        }

        [Test]
        public void OnRequest_WithRequestAndNoHttpClient_CapturesRequestUri()
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, "https://request-only.example/path");

            var result = OnHttpClientRequest(
                request,
                null,
                GetHttpClientSendAsyncMethod(),
                CreateContext());

            Assert.That(result, Is.True);
            Assert.That(_agent.Context.Hostnames.Any(h => h.Hostname == "request-only.example" && h.Port == 443), Is.True);
        }

        [Test]
        public void OnRequest_WithWebRequest_CapturesRequestUri()
        {
#pragma warning disable SYSLIB0014
            var webRequest = WebRequest.Create("https://webrequest.example/path");
#pragma warning restore SYSLIB0014

            var result = OnWebRequest(
                webRequest,
                GetMethod(typeof(WebRequest), nameof(WebRequest.GetResponse)),
                CreateContext());

            Assert.That(result, Is.True);
            Assert.That(_agent.Context.Hostnames.Any(h => h.Hostname == "webrequest.example" && h.Port == 443), Is.True);
        }

        [Test]
        public void OnHttpClientWebRequestCreated_AssociatesFrameworkRequestWithHttpClientState()
        {
            using var httpClient = new HttpClient();
            using var httpRequest = new HttpRequestMessage(HttpMethod.Get, "https://httpclient.example/path");
#pragma warning disable SYSLIB0014
            var webRequest = (HttpWebRequest)WebRequest.Create("https://framework.example/path");
#pragma warning restore SYSLIB0014

            var result = OnHttpClientRequest(
                httpRequest,
                httpClient,
                GetHttpClientSendAsyncMethod(),
                CreateContext());

            OutboundRequestSink.OnHttpClientWebRequestCreated(httpRequest, webRequest);
            var hasHttpState = OutboundRequestStateStore.TryGetHttpRequestState(httpRequest, out var httpState);
            var hasWebState = OutboundRequestStateStore.TryGetWebRequestState(webRequest, out var webState);

            Assert.Multiple(() =>
            {
                Assert.That(result, Is.True);
                Assert.That(hasHttpState, Is.True);
                Assert.That(hasWebState, Is.True);
                Assert.That(webState, Is.SameAs(httpState));
                Assert.That(webState.TargetUri.Host, Is.EqualTo("httpclient.example"));
            });
        }

        [Test]
        public void OnHttpClientWebRequestCreated_WhenWebRequestIsNull_DoesNotAssociate()
        {
            using var httpClient = new HttpClient();
            using var httpRequest = new HttpRequestMessage(HttpMethod.Get, "https://httpclient.example/path");

            var result = OnHttpClientRequest(
                httpRequest,
                httpClient,
                GetHttpClientSendAsyncMethod(),
                CreateContext());

            Assert.DoesNotThrow(() => OutboundRequestSink.OnHttpClientWebRequestCreated(httpRequest, null!));
            Assert.That(result, Is.True);
        }

        [Test]
        public void OnHttpClientWebRequestCreated_WhenHttpRequestHasNoState_DoesNotAssociate()
        {
            using var httpRequest = new HttpRequestMessage(HttpMethod.Get, "https://httpclient.example/path");
#pragma warning disable SYSLIB0014
            var webRequest = (HttpWebRequest)WebRequest.Create("https://framework.example/path");
#pragma warning restore SYSLIB0014

            OutboundRequestSink.OnHttpClientWebRequestCreated(httpRequest, webRequest);

            Assert.That(OutboundRequestStateStore.TryGetWebRequestState(webRequest, out _), Is.False);
        }

        [Test]
        public void SetHttpRequestState_WhenRequestAlreadyHasState_DoesNotThrow()
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, "https://httpclient.example/path");
            var originalState = new OutboundRequestState(request.RequestUri!, CreateContext());
            var duplicateState = new OutboundRequestState(new Uri("https://duplicate.example/path"), CreateContext());

            OutboundRequestStateStore.SetHttpRequestState(request, originalState);

            Assert.DoesNotThrow(() => OutboundRequestStateStore.SetHttpRequestState(request, duplicateState));
            Assert.That(OutboundRequestStateStore.TryGetHttpRequestState(request, out var storedState), Is.True);
            Assert.That(storedState, Is.SameAs(originalState));
        }

        [Test]
        public void SetWebRequestState_WhenRequestAlreadyHasState_DoesNotThrow()
        {
#pragma warning disable SYSLIB0014
            var request = (HttpWebRequest)WebRequest.Create("https://framework.example/path");
#pragma warning restore SYSLIB0014
            var originalState = new OutboundRequestState(request.RequestUri, CreateContext());
            var duplicateState = new OutboundRequestState(new Uri("https://duplicate.example/path"), CreateContext());

            OutboundRequestStateStore.SetWebRequestState(request, originalState);

            Assert.DoesNotThrow(() => OutboundRequestStateStore.SetWebRequestState(request, duplicateState));
            Assert.That(OutboundRequestStateStore.TryGetWebRequestState(request, out var storedState), Is.True);
            Assert.That(storedState, Is.SameAs(originalState));
        }

        [Test]
        public void OnRequest_WithNoWebRequest_ReturnsTrue()
        {
            var result = OnWebRequest(
                null,
                GetMethod(typeof(WebRequest), nameof(WebRequest.GetResponse)),
                CreateContext());

            Assert.That(result, Is.True);
        }

        [Test]
        public void OnRequest_WithHttpClientAndNoRequestOrBaseAddress_ReturnsTrue()
        {
            // Act
            var result = OnRequest(
                null,
                GetHttpClientSendAsyncMethod(),
                CreateContext());

            // Assert
            Assert.That(result, Is.True);
        }

        [Test]
        public async Task HttpClientRequest_WhenDirectPrivateIpMatchesUserInput_ReportsAndBlocksSsrf()
        {
            Environment.SetEnvironmentVariable("AIKIDO_BLOCK", "true");
            using var server = new KeepAliveServer();
            using var handler = new SocketsHttpHandler { UseProxy = false };
            using var httpClient = new HttpClient(handler);
            var url = $"http://127.0.0.1:{server.Port}/admin";

            var context = CreateContext();
            context.ParsedUserInput = new List<UserInput>
            {
                new UserInput("query.url", url)
            };
            _activeContext = context;
            DetectedAttack? reportedAttack = null;
            _reportingApiMock
                .Setup(r => r.ReportAsync(It.IsAny<string>(), It.IsAny<object>(), It.IsAny<CancellationToken>()))
                .Callback<string, object, CancellationToken>((_, evt, _) => reportedAttack = evt as DetectedAttack)
                .ReturnsAsync(new ReportingAPIResponse { Success = true });

            var exception = Assert.ThrowsAsync<AikidoException>(() => httpClient.GetAsync(url));

            Assert.Multiple(() =>
            {
                Assert.That(exception?.Message, Does.Contain("server-side request forgery"));
                Assert.That(exception?.Message, Does.Contain("query.url"));
                Assert.That(context.AttackDetected, Is.True);
                Assert.That(server.RequestCount, Is.EqualTo(0));
            });

            await WaitForEventProcessing();

            Assert.That(reportedAttack, Is.Not.Null);
            Assert.Multiple(() =>
            {
                Assert.That(reportedAttack!.Attack.Kind, Is.EqualTo("ssrf"));
                Assert.That(reportedAttack.Attack.Source, Is.EqualTo("query"));
                Assert.That(reportedAttack.Attack.Path, Is.EqualTo(".url"));
                Assert.That(reportedAttack.Attack.Payload, Is.EqualTo(url));
                Assert.That(reportedAttack.Attack.Metadata["hostname"], Is.EqualTo("127.0.0.1"));
                Assert.That(reportedAttack.Attack.Metadata["port"], Is.EqualTo(server.Port.ToString()));
                Assert.That(reportedAttack.Attack.Metadata["privateIP"], Is.EqualTo("127.0.0.1"));
            });
        }

        [Test]
        public void HttpClientSend_WhenDirectPrivateIpMatchesUserInput_BlocksSsrf()
        {
            Environment.SetEnvironmentVariable("AIKIDO_BLOCK", "true");
            using var server = new KeepAliveServer();
            using var handler = new SocketsHttpHandler { UseProxy = false };
            using var httpClient = new HttpClient(handler);
            var url = $"http://127.0.0.1:{server.Port}/admin";
            using var request = new HttpRequestMessage(HttpMethod.Get, url);

            var context = CreateContext();
            context.ParsedUserInput = new List<UserInput>
            {
                new UserInput("query.url", url)
            };
            _activeContext = context;

            var exception = Assert.Throws<AikidoException>(() => httpClient.Send(request));

            Assert.Multiple(() =>
            {
                Assert.That(exception?.Message, Does.Contain("server-side request forgery"));
                Assert.That(exception?.Message, Does.Contain("query.url"));
                Assert.That(context.AttackDetected, Is.True);
                Assert.That(server.RequestCount, Is.EqualTo(0));
            });
        }

        [Test]
        public async Task HttpClientRequest_WhenDryModeSsrf_DoesNotBlockButReports()
        {
            Environment.SetEnvironmentVariable("AIKIDO_BLOCK", "false");
            using var server = new KeepAliveServer();
            using var handler = new SocketsHttpHandler { UseProxy = false };
            using var httpClient = new HttpClient(handler);
            var url = $"http://127.0.0.1:{server.Port}/admin";

            var context = CreateContext();
            context.ParsedUserInput = new List<UserInput>
            {
                new UserInput("body.url", url)
            };
            _activeContext = context;

            using var response = await httpClient.GetAsync(url);
            response.EnsureSuccessStatusCode();

            Assert.Multiple(() =>
            {
                Assert.That(context.AttackDetected, Is.True);
                Assert.That(server.RequestCount, Is.EqualTo(1));
            });

            await WaitForEventProcessing();

            _reportingApiMock.Verify(
                r => r.ReportAsync(
                    It.IsAny<string>(),
                    It.Is<object>(evt =>
                        evt is DetectedAttack &&
                        ((DetectedAttack)evt).Attack.Kind == "ssrf" &&
                        ((DetectedAttack)evt).Attack.Blocked == false),
                    It.IsAny<CancellationToken>()),
                Times.Once);
        }

        [Test]
        public async Task OnHttpClientRequestFinalized_WhenResponseTaskSucceeds_ReturnsResponse()
        {
            using var httpClient = new HttpClient();
            using var request = new HttpRequestMessage(HttpMethod.Get, "http://public.example/");

            var result = OnHttpClientRequest(
                request,
                httpClient,
                GetHttpClientSendAsyncMethod(),
                CreateContext());

            Assert.That(result, Is.True);
            Assert.That(OutboundRequestStateStore.TryGetHttpRequestState(request, out _), Is.True);

            var response = new HttpResponseMessage(HttpStatusCode.NoContent);
            var responseTask = new TaskCompletionSource<HttpResponseMessage>();
            var finalizerResult = responseTask.Task;
            var finalException = OutboundRequestSink.OnHttpClientRequestFinalized(request, ref finalizerResult, null!);

            responseTask.SetResult(response);
            var finalResponse = await finalizerResult;

            Assert.Multiple(() =>
            {
                Assert.That(finalException, Is.Null);
                Assert.That(finalResponse, Is.SameAs(response));
            });
        }

        [Test]
        public async Task OnHttpClientRequestFinalized_WhenResponseTaskAlreadyCompleted_ReturnsSameTask()
        {
            using var httpClient = new HttpClient();
            using var request = new HttpRequestMessage(HttpMethod.Get, "http://public.example/");

            var result = OnHttpClientRequest(
                request,
                httpClient,
                GetHttpClientSendAsyncMethod(),
                CreateContext());

            Assert.That(result, Is.True);
            Assert.That(OutboundRequestStateStore.TryGetHttpRequestState(request, out _), Is.True);

            var response = new HttpResponseMessage(HttpStatusCode.NoContent);
            var originalTask = Task.FromResult(response);
            var finalizerResult = originalTask;
            var finalException = OutboundRequestSink.OnHttpClientRequestFinalized(request, ref finalizerResult, null!);
            var finalResponse = await finalizerResult;

            Assert.Multiple(() =>
            {
                Assert.That(finalException, Is.Null);
                Assert.That(finalizerResult, Is.SameAs(originalTask));
                Assert.That(finalResponse, Is.SameAs(response));
            });
        }

        [Test]
        public async Task OnWebRequestFinalized_WhenWebResponseTaskFailsWithDetectedException_ThrowsDetectedException()
        {
#pragma warning disable SYSLIB0014
            var webRequest = (HttpWebRequest)WebRequest.Create("http://webrequest.example/path");
#pragma warning restore SYSLIB0014

            var result = OnWebRequest(
                webRequest,
                GetMethod(typeof(WebRequest), nameof(WebRequest.GetResponseAsync)),
                CreateContext());

            Assert.That(result, Is.True);
            Assert.That(OutboundRequestStateStore.TryGetWebRequestState(webRequest, out var state), Is.True);

            var detectedException = new AikidoException("blocked web response");
            state.DetectedException = detectedException;

            var finalizerResult = Task.FromException<WebResponse>(new WebException("raw failure"));
            var finalException = OutboundRequestSink.OnWebRequestFinalized(webRequest, ref finalizerResult, null!);
            var exception = Assert.ThrowsAsync<AikidoException>(async () => await finalizerResult);

            Assert.Multiple(() =>
            {
                Assert.That(finalException, Is.Null);
                Assert.That(exception, Is.SameAs(detectedException));
            });
        }

        [Test]
        public void OnWebRequestFinalized_WhenRequestIsNull_LeavesResponseTaskUnchanged()
        {
            var originalTask = Task.FromException<WebResponse>(new WebException("raw failure"));
            var finalizerResult = originalTask;

            var finalException = OutboundRequestSink.OnWebRequestFinalized(null!, ref finalizerResult, null!);

            Assert.Multiple(() =>
            {
                Assert.That(finalException, Is.Null);
                Assert.That(finalizerResult, Is.SameAs(originalTask));
            });
        }

        [Test]
        public async Task HttpClientRequest_WhenPrivateConnectionIsReused_BlocksSecondRequest()
        {
            Environment.SetEnvironmentVariable("AIKIDO_BLOCK", "true");
            using var server = new KeepAliveServer();
            using var handler = new SocketsHttpHandler
            {
                UseProxy = false,
                MaxConnectionsPerServer = 1
            };
            using var httpClient = new HttpClient(handler);

            var url = $"http://127.0.0.1:{server.Port}/admin";

            _activeContext = CreateContext();
            _activeContext.ParsedUserInput = new List<UserInput>();
            using (var warmupResponse = await httpClient.GetAsync(url))
            {
                warmupResponse.EnsureSuccessStatusCode();
            }

            var context = CreateContext();
            context.ParsedUserInput = new List<UserInput>
            {
                new UserInput("query.url", url)
            };
            _activeContext = context;

            var exception = Assert.ThrowsAsync<AikidoException>(() => httpClient.GetAsync(url));

            Assert.Multiple(() =>
            {
                Assert.That(exception?.Message, Does.Contain("server-side request forgery"));
                Assert.That(context.AttackDetected, Is.True);
                Assert.That(server.AcceptedConnections, Is.EqualTo(1));
                Assert.That(server.RequestCount, Is.EqualTo(1));
            });
        }

        private static void PatchAiCapture(string? flag, Context? context = null)
        {
            const string feature = "AIKIDO_FEATURE_AI_NETWORK_CAPTURE";
            var previous = Environment.GetEnvironmentVariable(feature);
            Patcher.Unpatch();
            try
            {
                Environment.SetEnvironmentVariable(feature, flag);
                Patcher.PatchSinks(() => context!);
            }
            finally
            {
                Environment.SetEnvironmentVariable(feature, previous);
            }
        }

        [TestCase(null, "/v1/responses", HttpCompletionOption.ResponseContentRead, 0)]
        [TestCase("false", "/v1/responses", HttpCompletionOption.ResponseContentRead, 0)]
        [TestCase("true", "/proxy/v1/responses?key=hidden", HttpCompletionOption.ResponseContentRead, 1)]
        [TestCase("1", "/v1/responses", HttpCompletionOption.ResponseContentRead, 1)]
        [TestCase("true", "/v1/responses", HttpCompletionOption.ResponseContentRead, 1, true, TestName = "HttpClient_CapturesChunkedAiResponseWithoutContentLength")]
        [TestCase("true", "/v1/responses", HttpCompletionOption.ResponseHeadersRead, 0)]
        [TestCase("true", "/v1/chat/completions", HttpCompletionOption.ResponseContentRead, 0)]
        [TestCase("true", "/foo?path=/v1/responses", HttpCompletionOption.ResponseContentRead, 0)]
        public async Task HttpClient_CapturesBufferedAiResponsesOnlyWhenEnabled(string? flag, string path, HttpCompletionOption option, int calls, bool chunked = false)
        {
            PatchAiCapture(flag);
            const string body = """{"model":"demo","usage":{"input_tokens":8,"output_tokens":4,"total_tokens":999}}""";
            using var server = new KeepAliveServer(body, chunked);
            using var client = new HttpClient(new SocketsHttpHandler { UseProxy = false });
            var origin = $"http://127.0.0.1:{server.Port}";
            using var request = new HttpRequestMessage(HttpMethod.Post, origin + path);
            using var response = await client.SendAsync(request, option);
            var results = _agent.ConstructHeartbeat().Ai.ToList();
            if (chunked)
            {
                Assert.That(response.Headers.TransferEncodingChunked, Is.True);
                Assert.That(response.Content.Headers.Contains("Content-Length"), Is.False);
            }
            Assert.That(await response.Content.ReadAsStringAsync(), Is.EqualTo(body));
            Assert.That(results.Count, Is.EqualTo(calls));
            if (calls > 0)
            {
                var usage = results.Single();
                Assert.That(usage.Provider, Is.EqualTo(origin));
                Assert.That(usage.Calls, Is.EqualTo(1));
                Assert.That(usage.Model, Is.EqualTo("demo"));
                Assert.That(usage.Tokens.Total, Is.EqualTo(12));
            }
        }

        [TestCase(2 * 1024 * 1024, 1)]
        [TestCase(2 * 1024 * 1024 + 1, 0)]
        public async Task HttpClient_LimitsAiCaptureByDecompressedSize(int size, int calls)
        {
            PatchAiCapture("true");
            var body = """{"model":"demo"}""".PadRight(size);
            using var server = new KeepAliveServer(body, gzip: true);
            using var client = new HttpClient(new SocketsHttpHandler { UseProxy = false, AutomaticDecompression = DecompressionMethods.GZip });
            using var response = await client.PostAsync($"http://127.0.0.1:{server.Port}/v1/responses", null);

            Assert.That(response.Content.Headers.Contains("Content-Length"), Is.False);
            Assert.That(await response.Content.ReadAsStringAsync(), Is.EqualTo(body));
            Assert.That(_agent.ConstructHeartbeat().Ai.Count(), Is.EqualTo(calls));
        }

        [Test]
        public async Task AiResponseSink_SkipsOversizedBufferedResponseWithoutCopyingIt()
        {
            const int size = 4 * 1024 * 1024;
            using var request = new HttpRequestMessage(HttpMethod.Post, "https://api.example/v1/responses");
            OutboundRequestStateStore.SetHttpRequestState(request, new OutboundRequestState(request.RequestUri!, null!));
            using var response = new HttpResponseMessage
            {
                Content = new StringContent("""{"model":"demo"}""".PadRight(size), Encoding.UTF8, "application/json")
            };
            response.Content.Headers.ContentLength = null;
            await response.Content.LoadIntoBufferAsync();
            var task = Task.FromResult(response);

            var before = GC.GetAllocatedBytesForCurrentThread();
            AiResponseSink.OnBufferedResponse(request, HttpCompletionOption.ResponseContentRead, ref task);
            var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

            Assert.That(allocated, Is.LessThan(size));
            Assert.That(await task, Is.SameAs(response));
            Assert.That(_agent.ConstructHeartbeat().Ai, Is.Empty);
        }

        [TestCase("POST", 200, "application/vnd.api+JSON", 1)]
        [TestCase("GET", 200, "application/json", 0)]
        [TestCase("POST", 400, "application/json", 0)]
        [TestCase("POST", 200, "text/plain", 0)]
        [TestCase("POST", 200, "application/json", 1, 256)]
        [TestCase("POST", 200, "application/json", 0, 257)]
        public async Task AiResponseSink_OnlyCountsSuccessfulJsonPosts(string method, int status, string mediaType, int calls, int modelLength = 4)
        {
            using var request = new HttpRequestMessage(new HttpMethod(method), "https://api.example/v1/responses");
            OutboundRequestStateStore.SetHttpRequestState(request, new OutboundRequestState(request.RequestUri!, null!));
            var model = new string('x', modelLength);
            using var response = new HttpResponseMessage((HttpStatusCode)status)
            {
                Content = new StringContent($$"""{"model":"{{model}}"}""", Encoding.UTF8, mediaType)
            };
            var task = Task.FromResult(response);
            AiResponseSink.OnBufferedResponse(request, HttpCompletionOption.ResponseContentRead, ref task);

            Assert.That(await task, Is.SameAs(response));
            Assert.That(_agent.ConstructHeartbeat().Ai.Count(), Is.EqualTo(calls));
        }

        [TestCase(false, 1)]
        [TestCase(true, 0)]
        public async Task HttpClient_CountsAiUsageOnProtectionOffRoutesUnlessBypassed(bool bypassed, int calls)
        {
            var context = CreateContext();
            context.Bypassed = bypassed;
            _agent.Context.Config.UpdateRatelimitedRoutes(new[]
            {
                new EndpointConfig { Method = context.Method, Route = context.Route, ForceProtectionOff = true }
            });
            PatchAiCapture("true", context);
            using var server = new KeepAliveServer("""{"model":"demo"}""");
            using var client = new HttpClient(new SocketsHttpHandler { UseProxy = false });
            using var response = await client.PostAsync($"http://127.0.0.1:{server.Port}/v1/responses", null);

            Assert.That(_agent.ConstructHeartbeat().Ai.Count(), Is.EqualTo(calls));
        }

        private static MethodInfo GetHttpClientSendAsyncMethod()
        {
            return typeof(HttpClient).GetMethod(
                nameof(HttpClient.SendAsync),
                new[] { typeof(HttpRequestMessage), typeof(CancellationToken) })!;
        }

        private static Context CreateContext()
        {
            return new Context
            {
                Method = "GET",
                Route = "/outbound",
                Url = "https://app.local/outbound",
                RemoteAddress = "203.0.113.10"
            };
        }

        private bool OnRequest(Uri? targetUri, MethodInfo methodInfo, Context? context)
        {
            using var httpClient = new HttpClient();
            using var request = targetUri == null
                ? null
                : new HttpRequestMessage(HttpMethod.Get, targetUri);

            return OnHttpClientRequest(request, httpClient, methodInfo, context);
        }

        private bool OnHttpClientRequest(HttpRequestMessage? request, HttpClient? httpClient, MethodInfo methodInfo, Context? context)
        {
            _activeContext = context;
            return OutboundRequestSink.OnHttpClientRequest(request!, httpClient!, methodInfo);
        }

        private bool OnWebRequest(WebRequest? request, MethodInfo methodInfo, Context? context)
        {
            _activeContext = context;
            return OutboundRequestSink.OnWebRequest(request!, methodInfo);
        }

        private static MethodInfo GetMethod(Type type, string methodName, params Type[] parameterTypes)
        {
            var method = type.GetMethod(
                methodName,
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static,
                null,
                parameterTypes,
                null);
            Assert.That(method, Is.Not.Null, $"{type.FullName}.{methodName} should exist.");
            return method;
        }

        private static Task WaitForEventProcessing()
        {
            return Task.Delay(300);
        }

        private sealed class KeepAliveServer : IDisposable
        {
            private readonly CancellationTokenSource _cancellation = new CancellationTokenSource();
            private readonly TcpListener _listener;
            private readonly Task _task;
            private TcpClient? _client;

            internal KeepAliveServer(string? json = null, bool chunked = false, bool gzip = false)
            {
                _listener = new TcpListener(IPAddress.Loopback, 0);
                _listener.Start();
                Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
                _task = Run(json, chunked, gzip);
            }

            internal int Port { get; }
            internal int AcceptedConnections { get; private set; }
            internal int RequestCount { get; private set; }

            public void Dispose()
            {
                _cancellation.Cancel();
                _client?.Close();
                _listener.Stop();

                try
                {
                    _task.Wait(TimeSpan.FromSeconds(1));
                }
                catch
                {
                }

                _cancellation.Dispose();
            }

            private async Task Run(string? json, bool chunked, bool gzip)
            {
                try
                {
                    _client = await _listener.AcceptTcpClientAsync();
                    AcceptedConnections++;
                    using var stream = _client.GetStream();
                    var body = Encoding.ASCII.GetBytes(json ?? "{}");
                    if (gzip)
                    {
                        using var compressed = new MemoryStream();
                        using (var encoder = new GZipStream(compressed, CompressionLevel.Fastest))
                            encoder.Write(body);
                        body = compressed.ToArray();
                    }
                    var headers = Encoding.ASCII.GetBytes(
                        "HTTP/1.1 200 OK\r\n" +
                        (chunked ? "Transfer-Encoding: chunked\r\n" : $"Content-Length: {body.Length}\r\n") +
                        (gzip ? "Content-Encoding: gzip\r\n" : "") +
                        (json == null ? "" : "Content-Type: application/json\r\n") +
                        "Connection: keep-alive\r\n\r\n" +
                        (chunked ? $"{body.Length:X}\r\n" : ""));

                    while (!_cancellation.IsCancellationRequested)
                    {
                        if (!await TryReadHeaders(stream, _cancellation.Token))
                        {
                            return;
                        }

                        RequestCount++;
                        await stream.WriteAsync(headers, _cancellation.Token);
                        await stream.WriteAsync(body, _cancellation.Token);
                        if (chunked) await stream.WriteAsync("\r\n0\r\n\r\n"u8.ToArray(), _cancellation.Token);
                    }
                }
                catch (ObjectDisposedException)
                {
                }
                catch (SocketException)
                {
                }
                catch (OperationCanceledException)
                {
                }
                catch (IOException)
                {
                }
            }

            private static async Task<bool> TryReadHeaders(NetworkStream stream, CancellationToken cancellationToken)
            {
                var buffer = new byte[4096];
                var builder = new StringBuilder();

                while (!builder.ToString().Contains("\r\n\r\n"))
                {
                    var read = await stream.ReadAsync(buffer, 0, buffer.Length, cancellationToken);
                    if (read == 0)
                    {
                        return false;
                    }

                    builder.Append(Encoding.ASCII.GetString(buffer, 0, read));
                }

                return true;
            }
        }

    }
}
