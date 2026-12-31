using System;
using System.Reflection;
using Aikido.Zen.Core.Models;

namespace Aikido.Zen.DotNetFramework
{
    internal class AssemblyToPackageMatcher
    {
        private readonly Type _applicationType;

        internal AssemblyToPackageMatcher(Type applicationType)
        {
            _applicationType = applicationType;
        }

        internal Package Resolve(Assembly assembly)
        {
            if (assembly.GlobalAssemblyCache || string.IsNullOrEmpty(assembly.Location) ||
                assembly == typeof(Package).Assembly)
            {
                return null;
            }

            // ASP.NET can generate a Global.asax subclass in a different assembly from the application.
            for (var type = _applicationType; type != null; type = type.BaseType)
            {
                if (assembly == type.Assembly) return null;
            }

            var name = assembly.GetName();
            var version = name.Version;
            if (version == new Version(0, 0, 0, 0) || name.Name.EndsWith(".resources", StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            // The assembly version can stay fixed across releases, e.g. Newtonsoft.Json 13.0.3 uses 13.0.0.0.
            var release = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
            if (Version.TryParse(release?.Split('+')[0], out var parsed) && parsed.Build >= 0 && parsed.Revision < 0)
            {
                version = parsed;
            }

            return new Package { Name = name.Name, Version = version.Revision > 0 ? version.ToString() : version.ToString(3) };
        }
    }
}
