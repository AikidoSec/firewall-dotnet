using Aikido.Zen.Core.Api;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace Aikido.Zen.Test.End2End;

internal static class MockZenApiExtensions
{
    internal static void UseMockZenApi(this IWebHostBuilder builder, HttpClient mockServerClient)
    {
        builder.ConfigureTestServices(services =>
        {
            services.AddTransient<IReportingAPIClient>(_ => new ReportingAPIClient(mockServerClient));
            services.AddTransient<IRuntimeAPIClient>(_ => new RuntimeAPIClient(mockServerClient));
        });
    }
}
