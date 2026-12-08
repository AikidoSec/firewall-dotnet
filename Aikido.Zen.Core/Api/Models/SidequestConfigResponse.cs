namespace Aikido.Zen.Core.Api
{
    internal sealed class SidequestConfigResponse
    {
        public long UpdatedAt { get; set; }
        public bool? Enabled { get; set; }
        public string[] SidequestIPs { get; set; }
        public int ResponseTimeoutMs { get; set; }
        public int MaxBodySizeBytes { get; set; }
        public int MaxInflightRequests { get; set; }
    }

    internal sealed class SidequestIpChanges
    {
        public long UpdatedAt { get; set; }
        public string[] Added { get; set; }
        public string[] Removed { get; set; }
    }
}
