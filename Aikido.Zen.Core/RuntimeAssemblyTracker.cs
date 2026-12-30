using System;
using System.Collections.Concurrent;
using System.Reflection;
using Aikido.Zen.Core.Helpers;
using Aikido.Zen.Core.Models;

namespace Aikido.Zen.Core
{
    internal sealed class RuntimeAssemblyTracker : IDisposable
    {
        private readonly IAgent _agent;
        private readonly ConcurrentQueue<Assembly> _pending = new ConcurrentQueue<Assembly>();
        private Func<Assembly, Package> _resolve;
        private bool _disposed;

        internal RuntimeAssemblyTracker(IAgent agent)
        {
            _agent = agent;
        }

        internal void Start(Func<Assembly, Package> resolve)
        {
            try
            {
                lock (_pending)
                {
                    if (_disposed || _resolve != null || resolve == null) return;
                    _resolve = resolve;

                    // Subscribe first so a load during the initial scan cannot go missing.
                    AppDomain.CurrentDomain.AssemblyLoad += OnAssemblyLoad;
                }

                foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
                {
                    _pending.Enqueue(assembly);
                }
            }
            catch (Exception ex)
            {
                LogHelper.DebugLog(Agent.Logger, ex, "Failed to start package tracking");
            }
        }

        // The resolver can read files, so leave that work to the agent's background loop.
        private void OnAssemblyLoad(object sender, AssemblyLoadEventArgs args) => _pending.Enqueue(args.LoadedAssembly);

        internal void ProcessPending()
        {
            while (_pending.TryDequeue(out var assembly))
            {
                AddAssembly(assembly);
            }
        }

        internal void AddAssembly(Assembly assembly)
        {
            try
            {
                if (assembly == null || assembly.IsDynamic) return;

                var package = _resolve?.Invoke(assembly);
                if (package != null)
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
            lock (_pending)
            {
                _disposed = true;
                AppDomain.CurrentDomain.AssemblyLoad -= OnAssemblyLoad;
            }
        }
    }
}
