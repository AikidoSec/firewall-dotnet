using System.Text.Json;
using Aikido.Zen.Core.Api;
using Aikido.Zen.Core.Models;
using Aikido.Zen.Core.Models.Events;

namespace Aikido.Zen.Test
{
    public class StartedTests
    {
        [Test]
        public void Create_ReportsSupportedFeaturesOnlyOnTheStartedEvent()
        {
            var started = JsonSerializer.SerializeToElement(Started.Create(), ZenApi.JsonSerializerOptions);
            var heartbeat = JsonSerializer.SerializeToElement(Heartbeat.Create(new AgentContext()), ZenApi.JsonSerializerOptions);

            Assert.That(started.GetProperty("supportedFeatures").Deserialize<string[]>(), Is.EquivalentTo(new[]
            {
                "sidequest",
                "request_count_exclusions",
                "rate_limit_user_exclusions",
                "packages",
                "wildcard_outbound_domains"
            }));
            Assert.That(started.GetProperty("agent").TryGetProperty("supportedFeatures", out _), Is.False);
            Assert.That(heartbeat.TryGetProperty("supportedFeatures", out _), Is.False);
        }
    }
}
