using Aikido.Zen.Core.Api;
using System;
using System.Linq;
using System.Net.Http;

namespace Aikido.Zen.Test
{
    public class ApiClientHttpClientFactoryTests
    {
        [Test]
        public void Create_AddsCompressionHeaders()
        {
            using var httpClient = ApiClientHttpClientFactory.Create();

            var encodings = httpClient.DefaultRequestHeaders.AcceptEncoding.Select(header => header.Value).ToArray();

            Assert.That(encodings, Does.Contain("gzip"));
            Assert.That(encodings, Does.Contain("deflate"));
        }

        [Test]
        public void Create_Uses60SecondDefaultTimeout()
        {
            using var httpClient = ApiClientHttpClientFactory.Create();

            Assert.That(httpClient.Timeout, Is.EqualTo(TimeSpan.FromMilliseconds(60000)));
        }

        [Test]
        public void Create_SetsTimeout()
        {
            using var httpClient = ApiClientHttpClientFactory.Create(1234);

            Assert.That(httpClient.Timeout, Is.EqualTo(TimeSpan.FromMilliseconds(1234)));
        }

        [Test]
        public void ReportingApiClient_Constructor_WithNullHttpClient_ThrowsArgumentNullException()
        {
            var ex = Assert.Throws<ArgumentNullException>(() => new ReportingAPIClient(null!));

            Assert.That(ex!.ParamName, Is.EqualTo("httpClient"));
        }

        [Test]
        public void RuntimeApiClient_Constructor_WithNullHttpClient_ThrowsArgumentNullException()
        {
            var ex = Assert.Throws<ArgumentNullException>(() => new RuntimeAPIClient(null!));

            Assert.That(ex!.ParamName, Is.EqualTo("httpClient"));
        }

        [Test]
        public void RuntimeApiClient_Constructor_WithNullSidequestTransport_ThrowsArgumentNullException()
        {
            using var httpClient = new HttpClient();
            var ex = Assert.Throws<ArgumentNullException>(() => new RuntimeAPIClient(httpClient, null!));

            Assert.That(ex!.ParamName, Is.EqualTo("sidequestTransport"));
        }
    }
}
