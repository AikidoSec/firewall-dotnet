using System;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;

namespace Aikido.Zen.Core.Api
{
    internal static class ApiClientHttpClientFactory
    {
        internal static HttpClient Create(int timeoutInMS = 60000)
        {
            var handler = new HttpClientHandler
            {
                AllowAutoRedirect = false,
                AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate
            };

            var httpClient = new HttpClient(handler);
            httpClient.Timeout = TimeSpan.FromMilliseconds(timeoutInMS);
            httpClient.DefaultRequestHeaders.AcceptEncoding.Add(new StringWithQualityHeaderValue("gzip"));
            httpClient.DefaultRequestHeaders.AcceptEncoding.Add(new StringWithQualityHeaderValue("deflate"));

            return httpClient;
        }
    }
}
