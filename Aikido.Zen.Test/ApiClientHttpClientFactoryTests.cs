using Aikido.Zen.Core.Api;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using System;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading.Tasks;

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
        public async Task Create_DoesNotFollowRedirects()
        {
            await using var server = WebApplication.CreateSlimBuilder().Build();
            server.Urls.Add("http://127.0.0.1:0");
            var destinationRequested = false;
            server.MapGet("/config", () => Results.Redirect("/destination"));
            server.MapGet("/destination", () =>
            {
                destinationRequested = true;
                return Results.Ok();
            });
            await server.StartAsync();

            using var httpClient = ApiClientHttpClientFactory.Create();
            using var response = await httpClient.GetAsync($"{server.Urls.Single()}/config");

            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Redirect));
            Assert.That(destinationRequested, Is.False);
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
    }
}
