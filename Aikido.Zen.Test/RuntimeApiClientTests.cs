using Aikido.Zen.Core.Api;
using Aikido.Zen.Core.Helpers;
using Moq;
using Moq.Protected;
using NUnit.Framework;
using System;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace Aikido.Zen.Test
{
    public class RuntimeApiClientTests
    {
        private Mock<HttpMessageHandler> _handlerMock;
        private RuntimeAPIClient _runtimeApiClient;

        [SetUp]
        public void Setup()
        {
            _handlerMock = new Mock<HttpMessageHandler>();
            var httpClient = new HttpClient(_handlerMock.Object);
            httpClient.Timeout = TimeSpan.FromMilliseconds(5000);
            _runtimeApiClient = new RuntimeAPIClient(httpClient);
        }

        [Test]
        public async Task GetConfigLastUpdated_ShouldReturnSuccess()
        {
            // Arrange
            var response = new HttpResponseMessage
            {
                StatusCode = HttpStatusCode.OK,
                Content = new StringContent("{\"success\":true}")
            };

            _handlerMock
                .Protected()
                .Setup<Task<HttpResponseMessage>>(
                    "SendAsync",
                    ItExpr.IsAny<HttpRequestMessage>(),
                    ItExpr.IsAny<CancellationToken>()
                )
                .ReturnsAsync(response);

            // Act
            var result = await _runtimeApiClient.GetConfigLastUpdated("token", CancellationToken.None);
            await Task.Delay(100);

            // Assert
            Assert.That(result.Success);
            _handlerMock.Protected().Verify(
                "SendAsync",
                Times.Once(),
                ItExpr.Is<HttpRequestMessage>(req =>
                    req.Method == HttpMethod.Get &&
                    req.RequestUri.PathAndQuery.Contains("config")),
                ItExpr.IsAny<CancellationToken>()
            );
        }

        [Test]
        public void GetConfigLastUpdated_ShouldNotThrowExceptionOnError()
        {
            // Arrange
            _handlerMock
                .Protected()
                .Setup<Task<HttpResponseMessage>>(
                    "SendAsync",
                    ItExpr.IsAny<HttpRequestMessage>(),
                    ItExpr.IsAny<CancellationToken>()
                )
                .ThrowsAsync(new Exception("An error occurred while getting config version"));

            // Act & Assert
            Assert.DoesNotThrowAsync(async () => await _runtimeApiClient.GetConfigLastUpdated("token", CancellationToken.None));
        }

        [Test]
        public async Task GetConfigLastUpdated_ShouldContinueOnTimeoutTaskCanceledException()
        {
            // Arrange
            _handlerMock
                .Protected()
                .Setup<Task<HttpResponseMessage>>(
                    "SendAsync",
                    ItExpr.IsAny<HttpRequestMessage>(),
                    ItExpr.IsAny<CancellationToken>()
                )
                .ThrowsAsync(new TaskCanceledException("Timed out", new TimeoutException()));

            ConfigLastUpdatedAPIResponse result = new();

            // Act

            Assert.DoesNotThrowAsync(async () => result = await _runtimeApiClient.GetConfigLastUpdated("token", CancellationToken.None), "Failed: Task timed out, but the exception propagated.");

            // Assert
            Assert.That(result!.Success, Is.False);
            Assert.That(result.Error, Is.EqualTo("timeout"));
        }

        [Test]
        public async Task GetConfig_ShouldReturnSuccess()
        {
            // Arrange
            var response = new HttpResponseMessage
            {
                StatusCode = HttpStatusCode.OK,
                Content = new StringContent("{\"success\":true}")
            };

            _handlerMock
                .Protected()
                .Setup<Task<HttpResponseMessage>>(
                    "SendAsync",
                    ItExpr.IsAny<HttpRequestMessage>(),
                    ItExpr.IsAny<CancellationToken>()
                )
                .ReturnsAsync(response);

            // Act
            var result = await _runtimeApiClient.GetConfig("token", CancellationToken.None);
            await Task.Delay(100);

            // Assert
            Assert.That(result.Success);
            _handlerMock.Protected().Verify(
                "SendAsync",
                Times.Once(),
                ItExpr.Is<HttpRequestMessage>(req =>
                    req.Method == HttpMethod.Get &&
                    req.RequestUri.PathAndQuery.Contains("/api/runtime/config")),
                ItExpr.IsAny<CancellationToken>()
            );
        }

        [Test]
        public async Task GetConfig_ShouldReturnUnknownErrorOnError()
        {
            // Arrange
            _handlerMock
                .Protected()
                .Setup<Task<HttpResponseMessage>>(
                    "SendAsync",
                    ItExpr.IsAny<HttpRequestMessage>(),
                    ItExpr.IsAny<CancellationToken>()
                )
                .ThrowsAsync(new Exception("An error occurred while getting config"));

            ReportingAPIResponse result = new();

            // Act
            Assert.DoesNotThrowAsync(async () => result = await _runtimeApiClient.GetConfig("token", CancellationToken.None));

            // Assert
            Assert.That(result.Success, Is.False);
            Assert.That(result.Error, Is.EqualTo("unknown_error"));
        }

        [Test]
        public async Task GetConfig_ShouldReturnTimeoutOnTimeoutTaskCanceledException()
        {
            // Arrange
            _handlerMock
                .Protected()
                .Setup<Task<HttpResponseMessage>>(
                    "SendAsync",
                    ItExpr.IsAny<HttpRequestMessage>(),
                    ItExpr.IsAny<CancellationToken>()
                )
                .ThrowsAsync(new TaskCanceledException("Timed out", new TimeoutException()));

            ReportingAPIResponse result = new();

            // Act
            Assert.DoesNotThrowAsync(async () => result = await _runtimeApiClient.GetConfig("token", CancellationToken.None));

            // Assert
            Assert.That(result.Success, Is.False);
            Assert.That(result.Error, Is.EqualTo("timeout"));
        }

        [Test]
        public async Task GetSidequestConfig_ReadsAuthenticatedSnapshot()
        {
            _handlerMock.Protected().Setup<Task<HttpResponseMessage>>(
                "SendAsync",
                ItExpr.Is<HttpRequestMessage>(r => r.Method == HttpMethod.Get &&
                    r.RequestUri!.AbsolutePath == "/api/runtime/sidequest/config" &&
                    r.Headers.Authorization!.Scheme == "test-token" && r.Headers.Contains("X-Agent-Version")),
                ItExpr.IsAny<CancellationToken>())
                .ReturnsAsync(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("""
                        {"updatedAt":1700000000000,"enabled":true,"sidequestIPs":["192.0.2.1"],
                         "responseTimeoutMs":25,"maxBodySizeBytes":1024,"maxInflightRequests":3}
                        """)
                });

            var config = await _runtimeApiClient.GetSidequestConfig("test-token", CancellationToken.None);
            Assert.That(config.UpdatedAt, Is.EqualTo(1700000000000L));
            Assert.That(config.Enabled, Is.True);
            Assert.That(config.SidequestIPs, Is.EqualTo(new[] { "192.0.2.1" }));
            Assert.That(config.ResponseTimeoutMs, Is.EqualTo(25));
            Assert.That(config.MaxBodySizeBytes, Is.EqualTo(1024));
            Assert.That(config.MaxInflightRequests, Is.EqualTo(3));
        }

        [Test]
        public async Task SubscribeToConfigUpdates_ShouldReadConfigUpdatedEvents()
        {
            var response = new HttpResponseMessage
            {
                StatusCode = HttpStatusCode.OK,
                Content = new StringContent(
                    "\uFEFF: ping\r\n\r\n" +
                    "retry\r\n" +
                    "event: sidequest-ips-changed\r\n" +
                    "data: invalid\r\n\r\n" +
                    "event: sidequest-ips-changed\r\n" +
                    "data: {\"updatedAt\":1700000000001,\"added\":[\"::1\"],\"removed\":[]}\r\n\r\n" +
                    "event: config-updated\r\n" +
                    "data: {\r\n" +
                    "data: \"configUpdatedAt\": 123\r\n" +
                    "data: }\r\n\r\n",
                    Encoding.UTF8,
                    "text/event-stream")
            };

            _handlerMock
                .Protected()
                .Setup<Task<HttpResponseMessage>>(
                    "SendAsync",
                    ItExpr.IsAny<HttpRequestMessage>(),
                    ItExpr.IsAny<CancellationToken>())
                .ReturnsAsync(response);

            long configUpdatedAt = 0;
            SidequestIpChanges? ipChanges = null;
            using var cancellationSource = new CancellationTokenSource();

            var statusCode = await _runtimeApiClient.SubscribeToConfigUpdates(
                "test-token",
                value =>
                {
                    configUpdatedAt = value;
                    cancellationSource.Cancel();
                    return Task.CompletedTask;
                },
                changes => ipChanges = changes,
                cancellationSource.Token);

            Assert.That(statusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(configUpdatedAt, Is.EqualTo(123L));
            Assert.That(ipChanges?.UpdatedAt, Is.EqualTo(1700000000001L));
            Assert.That(ipChanges?.Added, Is.EqualTo(new[] { "::1" }));
            Assert.That(ipChanges?.Removed, Is.Empty);
            _handlerMock.Protected().Verify(
                "SendAsync",
                Times.Once(),
                ItExpr.Is<HttpRequestMessage>(request =>
                    request.Method == HttpMethod.Get &&
                    request.RequestUri!.AbsolutePath == "/api/runtime/stream" &&
                    request.Headers.Authorization!.Scheme == "test-token" &&
                    request.Headers.Accept.ToString() == "text/event-stream" &&
                    !request.Headers.AcceptEncoding.Any() &&
                    request.Headers.CacheControl!.NoCache &&
                    request.Headers.GetValues("X-Agent-Platform").Single() == "dotnet" &&
                    request.Headers.GetValues("X-Agent-Library").Single() == "firewall-dotnet" &&
                    request.Headers.GetValues("X-Agent-Hostname").Count() == 1 &&
                    request.Headers.GetValues("X-Agent-IP-Address").Count() == 1 &&
                    request.Headers.GetValues("X-Agent-Session-Id").Count() == 1 &&
                    request.Headers.GetValues("X-Agent-Version").Single() == AgentInfoHelper.ZenVersion),
                ItExpr.IsAny<CancellationToken>());
        }

        [Test]
        public async Task SubscribeToConfigUpdates_ShouldIgnoreInvalidPayloads()
        {
            var response = new HttpResponseMessage
            {
                StatusCode = HttpStatusCode.OK,
                Content = new StringContent(
                    "event: config-updated\n" +
                    "data: not-json\n\n" +
                    "event: config-updated\n" +
                    "data: {\"configUpdatedAt\":456}\n\n",
                    Encoding.UTF8,
                    "text/event-stream")
            };

            _handlerMock
                .Protected()
                .Setup<Task<HttpResponseMessage>>(
                    "SendAsync",
                    ItExpr.IsAny<HttpRequestMessage>(),
                    ItExpr.IsAny<CancellationToken>())
                .ReturnsAsync(response);

            long configUpdatedAt = 0;

            var statusCode = await _runtimeApiClient.SubscribeToConfigUpdates(
                "test-token",
                value =>
                {
                    configUpdatedAt = value;
                    return Task.CompletedTask;
                },
                _ => { },
                CancellationToken.None);

            Assert.That(statusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(configUpdatedAt, Is.EqualTo(456L));
        }

        [TestCase("demo-user")]
        [TestCase(null)]
        public async Task SidequestLookupSendsRequestFieldsAndDecodesDecoyBody(string? userId)
        {
            string? json = null;
            _handlerMock.Protected().Setup<Task<HttpResponseMessage>>("SendAsync",
                ItExpr.Is<HttpRequestMessage>(r => r.Method == HttpMethod.Post &&
                    r.RequestUri!.AbsolutePath == "/api/runtime/sidequest/response"),
                ItExpr.IsAny<CancellationToken>())
                .Returns<HttpRequestMessage, CancellationToken>(async (request, _) =>
                {
                    json = await request.Content!.ReadAsStringAsync();
                    return new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = new StringContent("""{"kind":"decoy","status":200,"headers":{},"bodyBase64":"AAH/"}""")
                    };
                });
            var response = await _runtimeApiClient.GetSidequestResponse("test-token", "192.0.2.1", userId,
                "PATCH", "/a%2fb", CancellationToken.None);
            var expected = new Dictionary<string, string> { ["ipAddress"] = "192.0.2.1", ["method"] = "PATCH", ["path"] = "/a%2fb" };
            if (userId != null) expected.Add("userId", userId);
            Assert.That(JsonSerializer.Deserialize<Dictionary<string, string>>(json!), Is.EqualTo(expected));
            Assert.That(response, Is.TypeOf<SidequestDecoy>());
            Assert.That(((SidequestDecoy)response).Body, Is.EqualTo(new byte[] { 0, 1, 255 }));
        }

        [TestCase(HttpStatusCode.NoContent, "")]
        [TestCase(HttpStatusCode.OK, "{")]
        [TestCase(HttpStatusCode.OK, """{"kind":"unknown"}""")]
        [TestCase(HttpStatusCode.OK, """{"kind":"decoy","status":200,"headers":{},"bodyBase64":"%%%"}""")]
        [TestCase(HttpStatusCode.OK, """{"kind":"decoy","status":204,"headers":{},"bodyBase64":"YQ=="}""")]
        [TestCase(HttpStatusCode.OK, """{"kind":"decoy","status":200,"headers":{"invalid name":"test"}}""")]
        [TestCase(HttpStatusCode.OK, """{"kind":"form","continuationId":"example","bodyFields":[null]}""")]
        public async Task SidequestLookupReturnsNullOnAMissOrInvalidReply(HttpStatusCode status, string json)
        {
            _handlerMock.Protected().Setup<Task<HttpResponseMessage>>("SendAsync",
                ItExpr.IsAny<HttpRequestMessage>(), ItExpr.IsAny<CancellationToken>())
                .ReturnsAsync(new HttpResponseMessage(status) { Content = new StringContent(json) });
            var action = await _runtimeApiClient.GetSidequestResponse("test-token", "192.0.2.1", null, "GET", "/demo", CancellationToken.None);
            Assert.That(action, Is.Null);
        }

        [TestCase(0, true)]
        [TestCase(0, false)]
        [TestCase(1, true)]
        [TestCase(1, false)]
        public async Task SidequestLookupAndSubmitAcceptAtMostTwoMiB(int extraBytes, bool sendContentLength)
        {
            const int limit = 2 * 1024 * 1024;
            var json = """{"kind":"decoy","status":200,"headers":{}}""".PadRight(limit + extraBytes);
            var bytes = Encoding.UTF8.GetBytes(json);
            _handlerMock.Protected().Setup<Task<HttpResponseMessage>>("SendAsync",
                ItExpr.IsAny<HttpRequestMessage>(), ItExpr.IsAny<CancellationToken>())
                .ReturnsAsync(() =>
                {
                    var content = new ByteArrayContent(bytes);
                    content.Headers.ContentLength = sendContentLength ? bytes.Length : null;
                    return new HttpResponseMessage(HttpStatusCode.OK) { Content = content };
                });
            using var client = new HttpClient(_handlerMock.Object) { MaxResponseContentBufferSize = 1024 };
            var runtime = new RuntimeAPIClient(client);

            var lookup = await runtime.GetSidequestResponse("test-token", "192.0.2.1", null, "GET", "/demo", CancellationToken.None);
            var submit = await runtime.SubmitSidequestForm("test-token", "192.0.2.1", "form", new Dictionary<string, object>(), CancellationToken.None);

            var expectedType = extraBytes == 0 ? typeof(SidequestDecoy) : null;
            Assert.That(lookup?.GetType(), Is.EqualTo(expectedType));
            Assert.That(submit?.GetType(), Is.EqualTo(expectedType));
        }

        [Test]
        public async Task FormContinuationIsAnActionOnlyOnLookup()
        {
            const string json = """{"kind":"form","continuationId":"example","bodyFields":["answer"],"bodyBase64":"unused"}""";
            _handlerMock.Protected().Setup<Task<HttpResponseMessage>>("SendAsync",
                ItExpr.IsAny<HttpRequestMessage>(), ItExpr.IsAny<CancellationToken>())
                .ReturnsAsync(() => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json) });

            var action = await _runtimeApiClient.GetSidequestResponse("test-token", "192.0.2.1", null, "POST", "/form", CancellationToken.None);
            Assert.That(action, Is.TypeOf<SidequestFormContinuation>());
            var form = (SidequestFormContinuation)action;
            Assert.That(form.ContinuationId, Is.EqualTo("example"));
            Assert.That(form.BodyFields, Is.EqualTo(new[] { "answer" }));
            var decoy = await _runtimeApiClient.SubmitSidequestForm("test-token", "192.0.2.1", form.ContinuationId,
                new Dictionary<string, object>(), CancellationToken.None);
            Assert.That(decoy, Is.Null);
        }

        [TestCase(HttpStatusCode.Unauthorized)]
        [TestCase(HttpStatusCode.Forbidden)]
        public async Task SubscribeToConfigUpdates_ShouldReturnRejectedStatus(HttpStatusCode statusCode)
        {
            _handlerMock
                .Protected()
                .Setup<Task<HttpResponseMessage>>(
                    "SendAsync",
                    ItExpr.IsAny<HttpRequestMessage>(),
                    ItExpr.IsAny<CancellationToken>())
                .ReturnsAsync(new HttpResponseMessage { StatusCode = statusCode });

            var result = await _runtimeApiClient.SubscribeToConfigUpdates(
                "test-token",
                _ => Task.CompletedTask,
                _ => { },
                CancellationToken.None);

            Assert.That(result, Is.EqualTo(statusCode));
        }

        [Test]
        public void WaitForLineOrTimeout_ShouldStopWhenCancelled()
        {
            var readTask = new TaskCompletionSource<string>(
                TaskCreationOptions.RunContinuationsAsynchronously);
            using var cancellationSource = new CancellationTokenSource();
            cancellationSource.Cancel();

            Assert.ThrowsAsync<OperationCanceledException>(() =>
                RuntimeAPIClient.WaitForLineOrTimeout(
                    readTask.Task,
                    cancellationSource.Token,
                    TimeSpan.FromSeconds(1)));
        }

        [Test]
        public void WaitForLineOrTimeout_ShouldThrowAfterTimeout()
        {
            var readTask = new TaskCompletionSource<string>(
                TaskCreationOptions.RunContinuationsAsynchronously);

            Assert.ThrowsAsync<TimeoutException>(() =>
                RuntimeAPIClient.WaitForLineOrTimeout(
                    readTask.Task,
                    CancellationToken.None,
                    TimeSpan.Zero));
        }

    }
}
