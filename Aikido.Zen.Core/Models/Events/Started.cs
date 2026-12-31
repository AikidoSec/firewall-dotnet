using Aikido.Zen.Core.Helpers;

namespace Aikido.Zen.Core.Models.Events
{
    public class Started : IEvent
    {
        internal const string EventType = "started";

        public string Type => EventType;
        public AgentInfo Agent { get; set; }
        public long Time => DateTimeHelper.UTCNowUnixMilliseconds();

        public string[] SupportedFeatures => new[]
        {
            "sidequest",
            "request_count_exclusions",
            "rate_limit_user_exclusions",
            "packages",
            "wildcard_outbound_domains"
        };

        public static Started Create() {
            return new Started
            {
                Agent = AgentInfoHelper.GetInfo()
            };
        }
    }
}
