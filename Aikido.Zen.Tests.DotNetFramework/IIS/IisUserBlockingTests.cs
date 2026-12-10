using System;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Threading.Tasks;
using System.Xml;
using NUnit.Framework;

namespace Aikido.Zen.Tests.DotNetFramework
{
    public class IisUserBlockingTests
    {
        [TestCase("Classic")]
        [TestCase("Integrated")]
        public async Task BlocksConfiguredUser(string pipeline)
        {
            var site = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "zen-iis-" + Guid.NewGuid()));
            try
            {
                CopyTestSite(site);
                using (var server = StartIis(site.FullName, pipeline, out var port))
                using (var client = new HttpClient(new HttpClientHandler { UseProxy = false, AllowAutoRedirect = false }))
                {
                    client.BaseAddress = new Uri($"http://localhost:{port}/");
                    client.Timeout = TimeSpan.FromSeconds(30);
                    try
                    {
                        using (var allowed = await GetAllowedUserWhenReady(client, server))
                        {
                            var body = await allowed.Content.ReadAsStringAsync();
                            Assert.That(allowed.StatusCode, Is.EqualTo(HttpStatusCode.OK), body);
                            Assert.That(body.Trim(), Is.EqualTo(pipeline));
                        }
                        using (var blocked = await client.GetAsync("default.aspx?user=blocked"))
                        {
                            var body = await blocked.Content.ReadAsStringAsync();
                            Assert.That(blocked.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden), body);
                            Assert.That(body, Does.Contain("User is blocked"));
                        }
                    }
                    finally
                    {
                        if (!server.HasExited) server.Kill();
                        server.WaitForExit();
                    }
                }
            }
            finally
            {
                site.Delete(true);
            }
        }

        private static void CopyTestSite(DirectoryInfo site)
        {
            var output = TestContext.CurrentContext.TestDirectory;
            foreach (var file in Directory.GetFiles(Path.Combine(output, "IIS", "site")))
            {
                File.Copy(file, Path.Combine(site.FullName, Path.GetFileName(file)));
            }
            var bin = site.CreateSubdirectory("bin");
            foreach (var dll in new[] { "Aikido.Zen.DotNetFramework.dll", "Aikido.Zen.Core.dll", "zen_internals.dll" })
            {
                File.Copy(Path.Combine(output, dll), Path.Combine(bin.FullName, dll));
            }
        }

        private static Process StartIis(string site, string pipeline, out int port)
        {
            var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            port = ((IPEndPoint)listener.LocalEndpoint).Port;
            listener.Stop();

            var iis = Path.Combine(Environment.GetEnvironmentVariable("ProgramW6432") ??
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "IIS Express");
            var config = new XmlDocument();
            config.Load(Path.Combine(iis, @"config\templates\PersonalWebServer\applicationhost.config"));
            var website = config.SelectSingleNode("//sites/site[@name='WebSite1']");
            ((XmlElement)website.SelectSingleNode("application")).SetAttribute("applicationPool", $"Clr4{pipeline}AppPool");
            website.SelectSingleNode("application/virtualDirectory/@physicalPath").Value = site;
            website.SelectSingleNode("bindings/binding/@bindingInformation").Value = $":{port}:localhost";
            var configFile = Path.Combine(site, "applicationhost.config");
            config.Save(configFile);
            return Process.Start(new ProcessStartInfo(Path.Combine(iis, "iisexpress.exe"), $"/config:\"{configFile}\" /site:WebSite1")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                EnvironmentVariables = { ["AIKIDO_DISABLE"] = "false" }
            });
        }

        private static async Task<HttpResponseMessage> GetAllowedUserWhenReady(HttpClient client, Process server)
        {
            var elapsed = Stopwatch.StartNew();
            while (true)
            {
                if (server.HasExited) Assert.Fail($"IIS Express exited with code {server.ExitCode}");
                try
                {
                    return await client.GetAsync("default.aspx?user=allowed");
                }
                catch (HttpRequestException) when (elapsed.Elapsed < TimeSpan.FromSeconds(30))
                {
                    await Task.Delay(200);
                }
            }
        }
    }
}
