using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using Aikido.Zen.Core.Api;

namespace Aikido.Zen.Core.Sidequest
{
    internal sealed class SidequestSettings
    {
        public int ResponseTimeoutMs { get; }
        public int MaxBodySizeBytes { get; }
        public int MaxInflightRequests { get; }

        internal SidequestSettings(SidequestConfigResponse config)
        {
            ResponseTimeoutMs = Math.Min(config.ResponseTimeoutMs, 1000);
            MaxBodySizeBytes = Math.Min(config.MaxBodySizeBytes, 32 * 1024);
            MaxInflightRequests = config.MaxInflightRequests;
        }
    }

    internal sealed class SidequestState
    {
        private readonly object _lock = new object();
        private long _updatedAt;
        private HashSet<IPAddress> _ips = new HashSet<IPAddress>();
        private SidequestSettings _settings;

        internal SidequestSettings GetSettingsForIp(string ip)
        {
            lock (_lock)
            {
                return _settings != null && _ips.Count > 0 &&
                    TryParseAddress(ip, out var address) && _ips.Contains(address)
                    ? _settings : null;
            }
        }

        internal void ApplyConfig(SidequestConfigResponse config)
        {
            if (config == null || !config.Enabled.HasValue || config.UpdatedAt <= 0 ||
                config.ResponseTimeoutMs <= 0 || config.MaxBodySizeBytes <= 0 || config.MaxInflightRequests <= 0 ||
                !TryParseAddresses(config.SidequestIPs, out var ips))
            {
                return;
            }

            lock (_lock)
            {
                if (config.UpdatedAt > _updatedAt)
                {
                    _ips = ips;
                    _settings = config.Enabled.Value ? new SidequestSettings(config) : null;
                    _updatedAt = config.UpdatedAt;
                }
            }
        }

        internal void ApplyIpChanges(SidequestIpChanges changes)
        {
            if (changes == null || !TryParseAddresses(changes.Added, out var added) ||
                !TryParseAddresses(changes.Removed, out var removed) || added.Overlaps(removed))
            {
                return;
            }

            lock (_lock)
            {
                if (_updatedAt == 0 || changes.UpdatedAt <= _updatedAt)
                {
                    return;
                }

                _ips.ExceptWith(removed);
                _ips.UnionWith(added);
                _updatedAt = changes.UpdatedAt;
            }
        }

        private static bool TryParseAddresses(string[] values, out HashSet<IPAddress> addresses)
        {
            addresses = new HashSet<IPAddress>();
            if (values == null)
            {
                return false;
            }

            foreach (var value in values)
            {
                if (!TryParseAddress(value, out var address))
                {
                    return false;
                }
                addresses.Add(address);
            }
            return true;
        }

        private static bool TryParseAddress(string value, out IPAddress address)
        {
            address = null;
            if (string.IsNullOrEmpty(value) || value[0] == '[' || value.IndexOf('%') >= 0 ||
                !IPAddress.TryParse(value, out address))
            {
                return false;
            }

            if (address.AddressFamily == AddressFamily.InterNetwork)
            {
                // IPAddress.TryParse also accepts legacy IPv4 forms such as 127.1.
                return address.ToString() == value;
            }

            if (address.IsIPv4MappedToIPv6)
            {
                address = address.MapToIPv4();
            }
            return true;
        }
    }
}
