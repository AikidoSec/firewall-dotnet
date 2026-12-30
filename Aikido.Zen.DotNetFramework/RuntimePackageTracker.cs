using System;
using System.Collections.Concurrent;
using System.IO;
using System.Reflection;
using System.Threading;
using Aikido.Zen.Core;
using Aikido.Zen.Core.Helpers;
using Aikido.Zen.Core.Models;

namespace Aikido.Zen.DotNetFramework
{
    internal sealed class RuntimePackageTracker : IDisposable
    {
        private readonly ConcurrentDictionary<string, Package> _packages =
            new ConcurrentDictionary<string, Package>(StringComparer.OrdinalIgnoreCase);
        private IAgent _agent;

        internal void Start(IAgent agent, Type applicationType)
        {
            if (Interlocked.CompareExchange(ref _agent, agent, null) != null) return;

            try
            {
                ReadPackageMap(applicationType);
                if (_packages.IsEmpty) return;

                // Subscribe first so a load during the initial scan cannot go missing.
                AppDomain.CurrentDomain.AssemblyLoad += OnAssemblyLoad;
                foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
                {
                    Track(assembly);
                }
            }
            catch (Exception ex)
            {
                LogHelper.DebugLog(Agent.Logger, ex, "Failed to start package tracking");
            }
        }

        private void ReadPackageMap(Type applicationType)
        {
            // ASP.NET can generate a Global.asax subclass in a different assembly from the application.
            for (var type = applicationType; type != null; type = type.BaseType)
            {
                var stream = type.Assembly.GetManifestResourceStream("Aikido.Zen.Packages");
                if (stream == null) continue;

                using (var reader = new StreamReader(stream))
                {
                    string line;
                    while ((line = reader.ReadLine()) != null)
                    {
                        var fields = line.Split('|');
                        if (fields.Length != 3 || Array.Exists(fields, string.IsNullOrEmpty)) continue;
                        _packages.TryAdd(fields[0], new Package { Name = fields[1], Version = fields[2] });
                    }
                }
                return;
            }
        }

        private void OnAssemblyLoad(object sender, AssemblyLoadEventArgs args) => Track(args.LoadedAssembly);

        private void Track(Assembly assembly)
        {
            try
            {
                if (!assembly.IsDynamic && _packages.TryRemove(assembly.FullName, out var package))
                {
                    _agent.AddRuntimePackage(package.Name, package.Version);
                }
            }
            catch (Exception ex)
            {
                LogHelper.DebugLog(Agent.Logger, ex, "Failed to track loaded assembly");
            }
        }

        public void Dispose()
        {
            AppDomain.CurrentDomain.AssemblyLoad -= OnAssemblyLoad;
        }
    }
}
