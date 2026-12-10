using Aikido.Zen.Core.Models;
using System;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
[assembly: InternalsVisibleTo("Aikido.Zen.Tests")]
[assembly: InternalsVisibleTo("Aikido.Zen.DotNetCore")]
[assembly: InternalsVisibleTo("Aikido.Zen.DotNetFramework")]
namespace Aikido.Zen.Core.Helpers
{
    /// <summary>
    /// Helper class for retrieving agent information about the current runtime environment.
    /// </summary>
    internal static class AgentInfoHelper
    {
        public static string ZenVersion { get; } = GetZenVersion();

        private static readonly AgentInfo _cachedAgentInfo = new AgentInfo
        {
            Hostname = Environment.MachineName,
            Os = new Os
            {
                Version = Environment.OSVersion.VersionString,
                Name = Environment.OSVersion.Platform.ToString()
            },
            Platform = new Platform
            {
                Version = Environment.Version.ToString(),
                Arch = RuntimeInformation.ProcessArchitecture.ToString()
            },
            IpAddress = IPHelper.Server
        };

        /// <summary>
        /// Gets information about the current runtime environment including OS, platform, and configuration details.
        /// </summary>
        /// <returns>An AgentInfo object containing the environment information.</returns>
        public static AgentInfo GetInfo()
        {
            _cachedAgentInfo.DryMode = EnvironmentHelper.DryMode;
            _cachedAgentInfo.Serverless = Environment.GetEnvironmentVariable("AWS_LAMBDA_FUNCTION_NAME") != null || Environment.GetEnvironmentVariable("WEBSITE_INSTANCE_ID") != null;
            _cachedAgentInfo.Version = ZenVersion;
            return _cachedAgentInfo;
        }

        private static string GetZenVersion()
        {
            var assembly = typeof(AgentInfoHelper).Assembly;
            var version = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
            return version?.Split('+')[0] ?? assembly.GetName().Version.ToString(3);
        }

        internal static void SetTargetFramework(Assembly assembly)
        {
            if (assembly == null)
            {
                _cachedAgentInfo.Platform.Version = string.Empty;
                return;
            }

            var targetFramework = assembly
                .GetCustomAttribute<TargetFrameworkAttribute>()
                ?.FrameworkName;
            _cachedAgentInfo.Platform.Version = string.IsNullOrEmpty(targetFramework)
                ? Environment.Version.ToString()
                : $"{Environment.Version} ({targetFramework})";
        }
    }
}
