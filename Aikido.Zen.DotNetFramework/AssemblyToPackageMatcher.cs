using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using Aikido.Zen.Core;
using Aikido.Zen.Core.Helpers;
using Aikido.Zen.Core.Models;

namespace Aikido.Zen.DotNetFramework
{
    internal static class AssemblyToPackageMatcher
    {
        internal static Func<Assembly, Package> Create(Type applicationType)
        {
            try
            {
                // ASP.NET can generate a Global.asax subclass in a different assembly from the application.
                for (var type = applicationType; type != null; type = type.BaseType)
                {
                    using (var stream = type.Assembly.GetManifestResourceStream("Aikido.Zen.Packages"))
                    {
                        if (stream == null) continue;

                        var packages = ReadPackageMap(stream);
                        return assembly => packages.TryGetValue(assembly.FullName, out var package) ? package : null;
                    }
                }
            }
            catch (Exception ex)
            {
                LogHelper.DebugLog(Agent.Logger, ex, "Failed to read the NuGet package map");
            }
            return null;
        }

        private static Dictionary<string, Package> ReadPackageMap(Stream stream)
        {
            var packages = new Dictionary<string, Package>(StringComparer.OrdinalIgnoreCase);
            using (var reader = new StreamReader(stream))
            {
                string line;
                while ((line = reader.ReadLine()) != null)
                {
                    var fields = line.Split('|');
                    if (fields.Length != 3 || Array.Exists(fields, string.IsNullOrEmpty)) continue;
                    packages[fields[0]] = new Package { Name = fields[1], Version = fields[2] };
                }
            }
            return packages;
        }
    }
}
