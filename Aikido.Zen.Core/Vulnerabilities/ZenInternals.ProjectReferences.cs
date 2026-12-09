#if NET6_0_OR_GREATER
using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.Loader;

namespace Aikido.Zen.Core.Vulnerabilities
{
    internal static partial class ZenInternals
    {
        static ZenInternals()
        {
            var assembly = typeof(ZenInternals).Assembly;
            // NuGet puts native assets in the application's deps.json. Project references carry a component manifest instead.
            if (File.Exists(Path.ChangeExtension(assembly.Location, ".deps.json")))
            {
                var resolver = new AssemblyDependencyResolver(assembly.Location);
                AssemblyLoadContext.GetLoadContext(assembly).ResolvingUnmanagedDll += (requester, name) =>
                {
                    if (requester != assembly || name != "zen_internals")
                    {
                        return IntPtr.Zero;
                    }

                    var path = resolver.ResolveUnmanagedDllToPath(name);
                    return path == null ? IntPtr.Zero : NativeLibrary.Load(path);
                };
            }
        }
    }
}
#endif
