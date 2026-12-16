using System;
using System.Reflection;
using System.Runtime.Loader;

namespace ITVComponents.Scripting.CScript.Core.Native.Collectible
{
    /// <summary>
    /// Collectible load-context holding exactly one compiled script. Unloading it frees the code of the script again,
    /// which the <see cref="Microsoft.CodeAnalysis.Scripting.Hosting.InteractiveAssemblyLoader"/> never does.
    /// </summary>
    /// <remarks>
    /// SPIKE: proof of concept for the rebuild of the <see cref="NativeScriptHelper"/>; not wired into it yet.
    /// <para>
    /// References of the script are resolved against the assemblies that are already loaded - in whichever context,
    /// the module- and plugin-contexts included. Loading a second copy would give the script its own types, and a
    /// cast to a type of a module would fail although the names match.
    /// </para>
    /// </remarks>
    public sealed class CollectibleScriptLoadContext : AssemblyLoadContext
    {
        /// <summary>
        /// Initializes a new instance of the CollectibleScriptLoadContext class
        /// </summary>
        /// <param name="name">the name of the context, shown in diagnostics</param>
        public CollectibleScriptLoadContext(string name) : base(name, isCollectible: true)
        {
        }

        /// <summary>
        /// Gets a value indicating whether the script of this context is no longer used and its code is being freed
        /// </summary>
        public bool IsRetired { get; private set; }

        /// <summary>
        /// Marks the context as retired and starts unloading it. The code is freed once nothing references a type
        /// of it any more
        /// </summary>
        internal void Retire()
        {
            IsRetired = true;
            Unload();
        }

        /// <summary>
        /// Resolves a reference of the script to an assembly that is already loaded
        /// </summary>
        /// <param name="assemblyName">the requested assembly</param>
        /// <returns>the loaded assembly, or null to let the default context resolve it</returns>
        protected override Assembly Load(AssemblyName assemblyName)
        {
            Assembly sameName = null;
            foreach (var candidate in AppDomain.CurrentDomain.GetAssemblies())
            {
                if (candidate.IsDynamic || GetLoadContext(candidate) is CollectibleScriptLoadContext)
                {
                    continue;
                }

                var candidateName = candidate.GetName();
                if (!string.Equals(candidateName.Name, assemblyName.Name, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (assemblyName.Version == null || candidateName.Version == assemblyName.Version)
                {
                    return candidate;
                }

                sameName ??= candidate;
            }

            return sameName;
        }
    }
}
